using System.Numerics;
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
/// faces are drawn in one pass; elsewhere, as in the browser, in six, each told its face through the probe constants.
/// </summary>
internal sealed unsafe class CubeCapture(ResourceTable resources, List<PipelineVariants> pipelines)
{
    private readonly List<DrawBatch> _batches = [];

    // Where each batch's copies went in the instance buffer, so every face draws the ones the first wrote.
    private readonly List<int> _written = [];

    /// <summary>
    /// Adds the index of each draw a capture from <paramref name="position"/> sees to <paramref name="kept"/>: those that
    /// <see cref="ProbeCapturePass.Captures"/> and come within <paramref name="reach"/> of it. Returns how many triangles
    /// they hold.
    /// </summary>
    public long Keep(ReadOnlySpan<DrawItem> draws, List<PartDetail> details, Vector3 position, float reach, List<int> kept)
    {
        long triangles = 0;
        for (int i = 0; i < draws.Length; i++)
        {
            ref readonly var draw = ref draws[i];
            if (!ProbeCapturePass.Captures(draw, resources.Materials[draw.Material].Flags))
            {
                continue;
            }

            if (DrawSelection.TryBounds(draw, details, out var center, out float radius)
                && Vector3.Distance(center, position) - radius > reach)
            {
                continue;
            }

            kept.Add(i);
            triangles += draw.IndexCount / 3;
        }

        return triangles;
    }

    /// <summary>
    /// Records the passes that draw <paramref name="scene"/>'s draws at the indices in <paramref name="kept"/>, which it reorders,
    /// into <paramref name="views"/> from <paramref name="shot"/>, clearing the depth to the far plane. Each is drawn at
    /// rest, in batches, with whichever pipeline its material needs.
    /// </summary>
    public void Record(in SceneTarget target, in CubeViews views, in CubeShot shot, in SceneGeometry scene, Span<int> kept)
    {
        SceneDraws.Batch(scene.Draws, kept, keepOrder: false, _batches);
        _written.Clear();
        var shaded = new ScenePipelines(pipelines, resources);
        var commands = target.Commands;
        for (int face = 0; face < views.Colors.Length; face++)
        {
            commands.BeginRenderPass(
                [new ColorTarget(views.Colors[face], LoadOp.Clear, shot.Clear)],
                new DepthTarget(views.Depths[face], LoadOp.Clear, 0f, ReadOnly: false)); // Reversed-Z far plane.

            // A pass starts with nothing set, as in WebGPU, and the probe constants need a pipeline to go to.
            var bound = new SceneDraws.Bound { Pipeline = pipelines[0].Culled };
            commands.SetPipeline(bound.Pipeline);
            commands.SetBindGroup(0, shot.Frame);
            commands.SetBindGroup(2, shot.Lights);
            var probe = new ProbeCapturePass.ProbeConstants { Probe = new Vector4(shot.Position, face) };
            commands.SetConstants(sizeof(SceneDraws.DrawConstants), new ReadOnlySpan<byte>(&probe, sizeof(ProbeCapturePass.ProbeConstants)));
            for (int i = 0; i < _batches.Count; i++)
            {
                // No wind: a probe sees things at rest.
                var batch = _batches[i];
                var constants = SceneDraws.Constants(scene.Draws[kept[batch.First]], 0);
                var copies = new SceneCopies(scene.Draws, kept.Slice(batch.First, batch.Count), scene.Meshes, scene.Instances);
                // The first face writes each batch's copies, and the faces after it draw the same ones.
                int writtenAt = SceneDraws.Draw(target, shaded, copies, constants, ref bound, face == 0 ? -1 : _written[i]);
                if (face == 0)
                {
                    _written.Add(writtenAt);
                }
            }

            commands.EndPass();
        }
    }
}
