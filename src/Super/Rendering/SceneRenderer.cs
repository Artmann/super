using System.Numerics;
using Rendition;
using Super.Profiling;

namespace Super;

/// <summary>
/// Turns what a <see cref="View"/> wrote down into Rendition draws. Each frame it brings the content's items up to
/// date on the GPU, then has its parts make the frame: <see cref="DressedDraws"/> the draws, <see cref="DecalMaterials"/>
/// the decals and <see cref="FrameMaker"/> the rest of the <see cref="FrameView"/>.
/// </summary>
internal sealed class SceneRenderer : IDisposable
{
    private const float DefaultRoughness = 0.4f;

    private readonly ItemUploads _uploads;
    private readonly DressedDraws _draws;
    private readonly DecalMaterials _decals;
    private readonly OverlayUpkeep _overlay;
    private readonly FrameMaker _frames;
    private readonly ReflectionProbeUpdater _probes;

    public SceneRenderer(RendererOptions options)
        : this(new Renderer(options))
    {
    }

    /// <summary>Draws with a renderer made already, such as an inner game's, and disposes it with the scene.</summary>
    public SceneRenderer(Renderer renderer)
    {
        Renderer = renderer;
        Baking = new SceneBakes(Renderer);

        // Shots, recordings and profiles show each bake whole from the first frame; play in a window fades them in.
        Renderer.Baking.FadeSeconds = 0f;
        // White, so a draw's color comes out exactly as asked. The built-in shapes are greyed where they're drawn.
        var white = Renderer.Assets.CreateMaterial(new Material { BaseColor = new Vector4(Vector3.One, 1f), Roughness = DefaultRoughness });
        Items = new UploadedItems(Renderer, white, (prepared, content) => _uploads!.Upload(prepared, content));
        _uploads = new ItemUploads(Renderer, Items);
        _draws = new DressedDraws(Renderer, Items);
        _decals = new DecalMaterials(Renderer, Items);
        _overlay = new OverlayUpkeep(Renderer, Items);
        _frames = new FrameMaker(Renderer, Items, _draws, _decals);
        _probes = new ReflectionProbeUpdater(Renderer);
    }

    /// <summary>The renderer the scene is drawn with, for its settings and what it reports.</summary>
    public Renderer Renderer { get; }

    /// <summary>The content's items on the GPU, which every frame is drawn from.</summary>
    internal UploadedItems Items { get; }

    /// <summary>Where the scene's light bakes are read from and saved to.</summary>
    internal SceneBakes Baking { get; }

    /// <summary>The effects left out of every frame from now on.</summary>
    public RenderEffects Off { get; set; }

    /// <summary>What every frame shows: the lit scene, or a look inside the renderer. See <see cref="Rendition.DebugView"/>.</summary>
    public DebugView DebugView { get; set; }

    /// <summary>The most cameras that draw into pictures in one frame. See <see cref="GraphicsDrawing.PictureCameras"/>.</summary>
    public int PictureCameras { get; set; } = GraphicsDrawing.DefaultPictureCameras;

    /// <summary>
    /// Draws the view. In a browser, a frame that needs content that hasn't arrived yet, other than a model, isn't drawn,
    /// and the page keeps showing the last one. Nothing has reached the GPU by then, as the frame is made ready first.
    /// </summary>
    public void Render(View view, Content content, int width, int height, float time)
    {
        FrameView frame;
        try
        {
            frame = Ready(view, content, new FrameRequest(width, height, time));
        }
        catch (ObjectNotHereException)
        {
            return;
        }

        _probes.Update(view, frame, Off);
        Renderer.Render(frame, _draws.Shown);
        Baking.SayWhyNotBaking(view, Off);
    }

    public byte[] Capture(View view, Content content, int width, int height, float time, out int capturedWidth, out int capturedHeight)
    {
        var frame = Ready(view, content, new FrameRequest(width, height, time));
        _probes.Update(view, frame, Off);
        return Renderer.Capture(frame, _draws.Shown, out capturedWidth, out capturedHeight);
    }

    /// <summary>
    /// Bakes the view's baked space, or only its chunk <paramref name="chunk"/> when given one, from the same frame
    /// <see cref="Render"/> would draw, and returns the <c>.lightbake</c> file's bytes. See
    /// <see cref="RendererBaking.Bake"/> and <see cref="RendererBaking.BakeChunk"/>.
    /// </summary>
    public byte[] Bake(View view, Content content, FrameRequest request, BakeSettings settings, int? chunk = null)
    {
        var frame = Ready(view, content, request);
        return chunk is { } one
            ? Renderer.Baking.BakeChunk(frame, _draws.Shown, one, settings)
            : Renderer.Baking.Bake(frame, _draws.Shown, settings);
    }

    /// <summary>
    /// Adds up what the view drew, model by model. Copies with different mesh masks are
    /// counted apart, since each one costs only the triangles it shows. A model with levels of its own counts as the
    /// level that holds most of it at its distance from the camera.
    /// </summary>
    internal List<ModelCost> CountModels(View view, Content content)
    {
        var copies = new Dictionary<(int Model, MeshMask? Meshes), int>();
        bool levelsOff = Off.HasFlag(RenderEffects.SimplerModels);
        foreach (ref readonly var draw in view.Drawn)
        {
            var key = (draw.Model.Index, draw.Meshes);
            if (draw.Levels is { } levels && !levelsOff
                && ModelLevels.Nearest(levels, Vector3.Distance(view.Shot.Eye, ModelLevels.SwapFrom(draw))) is > 0 and var level)
            {
                key = (levels[level - 1].Model.Index, null);
            }

            copies[key] = copies.GetValueOrDefault(key) + 1;
        }

        var costs = new List<ModelCost>();
        foreach (var ((model, mask), count) in copies)
        {
            string name = UploadedItems.NameOf(model, content, "generated mesh");
            costs.Add(new ModelCost(name, count, MeshMaskParts.ShownTriangles(Items.ModelFor(model, content).Parts, mask)));
        }

        return costs;
    }

    public void Dispose()
    {
        // They draw on this renderer's device, so they go first.
        _uploads.Inner.Dispose();
        Renderer.Dispose();

        // A bake still being written would leave a temp file in the sources if the process ended under it.
        Baking.WaitForSaver();
    }

    /// <summary>
    /// Brings the content up to date on the GPU without drawing, as the next frame would. In a browser that starts
    /// fetching whatever hasn't arrived, so a shot can wait for it before it renders.
    /// </summary>
    public void Load(Content content)
    {
        Baking.Follow(content);
        Items.Update(content);
    }

    /// <summary>Brings the content up to date on the GPU, then makes the frame the view asks for.</summary>
    private FrameView Ready(View view, Content content, FrameRequest request)
    {
        Load(content);

        // Decal materials and retextured copies point at the textures and materials being freed, so they go too, and
        // are made again when next used.
        if (content.Store.Slots.PendingUnloads.Length > 0)
        {
            _decals.DestroyAll();
            _draws.Retextured.DestroyAll();
        }

        _uploads.UnloadPending(content);
        _uploads.SendDynamicMeshes(content);
        _uploads.Inner.Draw(content, Items, request.Time);
        _frames.KeepEnvironment(view, Off);
        _overlay.Update(view, content);
        _draws.Fill(view, content, Off);
        _decals.Fill(view, content, Off);
        return _frames.Create(view, content, request, Off, (DebugView, PictureCameras));
    }
}
