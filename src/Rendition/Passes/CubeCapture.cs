using System.Numerics;
using System.Runtime.InteropServices;
using Rendition.Gpu;
using Rendition.Vulkan;

namespace Rendition.Passes;

/// <summary>
/// The views one cube is drawn into: a colour and a depth view of all six faces, drawn at once through multiview, or
/// six of each, a face each, drawn a pass each where the device has no multiview.
/// </summary>
internal readonly record struct CubeViews(ViewId[] Colors, ViewId[] Depths)
{
    /// <summary>
    /// Makes the views of the six layers from <paramref name="firstLayer"/> of <paramref name="textures"/>: one of each
    /// covering all six where <paramref name="gpu"/> has multiview, or one of each a layer.
    /// </summary>
    public static CubeViews Of(GpuDevice gpu, (TextureId Color, TextureId Depth) textures, int firstLayer)
    {
        int count = gpu.Abilities.Multiview ? 1 : 6;
        var views = new CubeViews(new ViewId[count], new ViewId[count]);
        for (int i = 0; i < count; i++)
        {
            var layers = new ViewDescription(Mips: 1, BaseLayer: firstLayer + i, Layers: 6 / count);
            views.Colors[i] = gpu.CreateView(textures.Color, layers);
            views.Depths[i] = gpu.CreateView(textures.Depth, layers);
        }

        return views;
    }
}

/// <summary>Where a cube is drawn from, what its colour starts as, and the bind groups 0 and 2 its pipelines read.</summary>
internal readonly record struct CubeShot(Vector3 Position, Vector4 Clear, BindGroupId Frame, BindGroupId Lights);

/// <summary>
/// What drawing the scene round one spot into the six faces of a cube takes, shared by the light probes'
/// <see cref="ProbeCapturePass"/> and <see cref="ReflectionCapturePass"/>: picking the draws a spot sees, and drawing
/// them at rest in batches with the pass's own pipelines, through the GPU layer. Where the device has multiview the six
/// faces are drawn in one pass. Elsewhere, as in the browser, each face is told its face through the probe constants,
/// and drawn either in a pass of its own (<see cref="Record"/>) or side by side with others in one pass, a viewport each
/// (<see cref="RecordFaces"/>), as the light probes do. Draws without holes use <paramref name="solids"/> when it's
/// given, which never discard, so the GPU skips hidden pixels before shading them.
/// </summary>
internal sealed unsafe class CubeCapture(
    ResourceTable resources, List<PipelineVariants> pipelines, uint faceSize, List<PipelineVariants>? solids = null)
{
    /// <summary>How many pixels of a face a simpler model may stray by, as the camera allows.</summary>
    public const float DetailError = 1f;

    // A draw nearer than this is taken to be this far, so one round the capture's spot still picks a level.
    private const float NearestDistance = 0.1f;

    private readonly List<DrawBatch> _batches = [];

    // Where each batch's copies went in the instance buffer, so every face draws the ones the first wrote.
    private readonly List<int> _written = [];

    // What the pass has bound so far, from the last Start.
    private SceneDraws.Bound _bound;

    // The draws any capture could see, from the last Gather.
    private readonly List<Capturable> _capturable = [];

    // The draws the captures draw: each capturable draw whole, then at each of its simpler versions.
    private readonly List<DrawItem> _draws = [];

    /// <summary>
    /// Finds the draws that <see cref="ProbeCapturePass.Captures"/>, and their bounds, for the captures planned after it
    /// with <see cref="Keep"/>. A frame plans many probes round the same draws, and most draws, such as swimming fish,
    /// are never captured, so this is done once a frame rather than once a probe. With an <paramref name="error"/> above
    /// 0, the pixels a face lets a simpler model stray by, a capture draws each model as simply as that allows from
    /// where it's taken; with 0, every model whole.
    /// </summary>
    public void Gather(ReadOnlySpan<DrawItem> draws, List<PartDetail> details, float error = 0f)
    {
        _capturable.Clear();
        _draws.Clear();
        for (int i = 0; i < draws.Length; i++)
        {
            ref readonly var draw = ref draws[i];
            if (!ProbeCapturePass.Captures(draw, resources.Materials[draw.Material].Flags))
            {
                continue;
            }

            // A draw without bounds is seen from everywhere.
            DetailLevel[] levels = [];
            if (DrawSelection.TryBounds(draw, details, out var center, out float radius))
            {
                levels = error > 0f ? details[draw.Detail.Index].Levels : [];
            }
            else
            {
                radius = float.PositiveInfinity;
            }

            float reach = levels.Length > 0 ? DrawBalls.Scale(draw.Transform) * faceSize / 2f / error : 0f;
            _capturable.Add(new Capturable(_draws.Count, center, radius, new LevelPick(levels, reach)));
            _draws.Add(draw);
            foreach (var level in levels)
            {
                var simpler = draw;
                simpler.FirstIndex = level.FirstIndex;
                simpler.IndexCount = level.IndexCount;
                _draws.Add(simpler);
            }
        }
    }

    /// <summary>
    /// Adds the index of each draw a capture from <paramref name="position"/> sees to <paramref name="kept"/>: those
    /// <see cref="Gather"/> found that come within <paramref name="reach"/> of it, each as simple as its distance allows.
    /// The indices are into the capture's own draws, which <see cref="Record"/> draws from. Returns how many triangles
    /// they hold.
    /// </summary>
    public long Keep(Vector3 position, float reach, List<int> kept)
    {
        long triangles = 0;
        foreach (ref readonly var draw in CollectionsMarshal.AsSpan(_capturable))
        {
            float distance = Vector3.Distance(draw.Center, position) - draw.Radius;
            if (distance > reach)
            {
                continue;
            }

            int index = draw.First + draw.Levels.At(MathF.Max(distance, NearestDistance));
            kept.Add(index);
            triangles += _draws[index].IndexCount / 3;
        }

        return triangles;
    }

    /// <summary>
    /// How many instanced draws a face makes of the draws at the indices <see cref="Keep"/> gave in
    /// <paramref name="kept"/>, which it reorders, as <see cref="Record"/> and <see cref="RecordFaces"/> batch them.
    /// </summary>
    public int Batches(Span<int> kept)
    {
        SceneDraws.Batch(CollectionsMarshal.AsSpan(_draws), kept, keepOrder: false, _batches);
        return _batches.Count;
    }

    /// <summary>
    /// Records the passes that draw the capture's own draws at the indices <see cref="Keep"/> gave in
    /// <paramref name="kept"/>, which it reorders, into <paramref name="views"/> from <paramref name="shot"/>, clearing
    /// the depth to the far plane, with <paramref name="geometry"/>'s meshes and instances. Each is drawn at rest, in
    /// batches, with whichever pipeline its material needs.
    /// </summary>
    public void Record(in SceneTarget target, in CubeViews views, in CubeShot shot, in SceneGeometry geometry, Span<int> kept)
    {
        var scene = Batched(geometry, kept);
        var commands = target.Commands;
        for (int face = 0; face < views.Colors.Length; face++)
        {
            commands.BeginRenderPass(
                [new ColorTarget(views.Colors[face], LoadOp.Clear, shot.Clear)],
                new DepthTarget(views.Depths[face], LoadOp.Clear, 0f, ReadOnly: false)); // Reversed-Z far plane.
            Start(commands, shot);
            DrawFace(target, scene, kept, shot.Position, face);
            commands.EndPass();
        }
    }

    /// <summary>
    /// Sets what the faces' draws read at the start of a pass, as <see cref="RecordFaces"/> needs: a pipeline for the
    /// probe constants to go to, since a pass starts with nothing set, as in WebGPU, and bind groups 0 and 2.
    /// </summary>
    public void Start(CommandList commands, in CubeShot shot)
    {
        _bound = new SceneDraws.Bound { Pipeline = pipelines[0].Culled };
        commands.SetPipeline(_bound.Pipeline);
        commands.SetBindGroup(0, shot.Frame);
        commands.SetBindGroup(2, shot.Lights);
    }

    /// <summary>
    /// Records the six faces of a cube one at a time, without multiview, into a pass <see cref="Start"/> began, side by
    /// side along <paramref name="row"/> of an atlas, each <c>faceSize</c> across. The draws are the capture's own at the
    /// indices <see cref="Keep"/> gave in <paramref name="kept"/>, which it reorders.
    /// </summary>
    public void RecordFaces(in SceneTarget target, in CubeShot shot, in SceneGeometry geometry, Span<int> kept, int row)
    {
        var scene = Batched(geometry, kept);
        float size = faceSize;
        for (int face = 0; face < 6; face++)
        {
            target.Commands.SetViewport(face * size, row * size, size, size);
            DrawFace(target, scene, kept, shot.Position, face);
        }
    }

    /// <summary>
    /// Records all six faces of a cube at once, with multiview, into a pass <see cref="Start"/> began over six layers, in
    /// <paramref name="column"/> of them, each column <c>faceSize</c> across, so one pass can hold several cubes. The
    /// draws are the capture's own at the indices <see cref="Keep"/> gave in <paramref name="kept"/>, which it reorders.
    /// </summary>
    public void RecordColumn(in SceneTarget target, in CubeShot shot, in SceneGeometry geometry, Span<int> kept, int column)
    {
        var scene = Batched(geometry, kept);
        float size = faceSize;
        target.Commands.SetViewport(column * size, 0f, size, size);
        DrawFace(target, scene, kept, shot.Position, 0);
    }

    // The capture's own draws with the meshes and instances of the pass, with the kept ones put in batches.
    private SceneGeometry Batched(in SceneGeometry geometry, Span<int> kept)
    {
        var scene = new SceneGeometry(CollectionsMarshal.AsSpan(_draws), geometry.Meshes, geometry.Details, geometry.Instances);
        SceneDraws.Batch(scene.Draws, kept, keepOrder: false, _batches);
        _written.Clear();
        return scene;
    }

    // Draws the batches into one face, each with whichever pipeline its material needs.
    private void DrawFace(in SceneTarget target, in SceneGeometry scene, Span<int> kept, Vector3 position, int face)
    {
        var shaded = new ScenePipelines(pipelines, resources) { Solids = solids };
        var probe = new ProbeCapturePass.ProbeConstants { Probe = new Vector4(position, face) };
        target.Commands.SetConstants(sizeof(SceneDraws.DrawConstants), new ReadOnlySpan<byte>(&probe, sizeof(ProbeCapturePass.ProbeConstants)));
        for (int i = 0; i < _batches.Count; i++)
        {
            // No wind: a probe sees things at rest.
            var batch = _batches[i];
            var constants = SceneDraws.Constants(scene.Draws[kept[batch.First]], 0);
            var copies = new SceneCopies(scene.Draws, kept.Slice(batch.First, batch.Count), scene.Meshes, scene.Instances);
            // The first face writes each batch's copies, and the faces after it draw the same ones.
            int writtenAt = SceneDraws.Draw(target, shaded, copies, constants, ref _bound, face == 0 ? -1 : _written[i]);
            if (face == 0)
            {
                _written.Add(writtenAt);
            }
        }
    }

    // A capturable draw: where its versions start in _draws, its ball, and which version suits a distance.
    private readonly record struct Capturable(int First, Vector3 Center, float Radius, LevelPick Levels);
}

/// <summary>
/// Picks which of a draw's versions a cube capture draws at a distance: 0 for the whole model, or 1 plus the index of
/// the simplest of <see cref="Levels"/> whose error, in the model's units, covers at most one unit of allowed
/// error there. <see cref="Reach"/> is how many of those units one unit of the model's error covers at one unit
/// away: its scale times the face's pixels at one unit, over the pixels the face allows.
/// </summary>
internal readonly record struct LevelPick(DetailLevel[] Levels, float Reach)
{
    /// <summary>The version to draw <paramref name="distance"/> away, which must be above 0.</summary>
    public int At(float distance)
    {
        for (int i = Levels.Length - 1; i >= 0; i--)
        {
            if (Levels[i].Error * Reach <= distance)
            {
                return i + 1;
            }
        }

        return 0;
    }
}
