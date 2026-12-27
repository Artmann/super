using System.Numerics;
using Rendition.Gpu;
using Rendition.Passes;
using Rendition.Vulkan;

namespace Rendition;

/// <summary>
/// The point and spot lights a frame draws: those the view needs, their shadow tiles in the atlas and what each tile
/// draws, and the clusters the lights are sorted into on the GPU.
/// </summary>
internal sealed unsafe class LocalLightShadows
{
    private readonly GpuDevice _gpu;
    private readonly FrameSwitches _switches;
    private readonly LocalLights _lights = new();
    private readonly ComputePass _clusters;
    // What each frame's light buffer holds in its cookie slots, so a cookie is only copied when it changes.
    private readonly Dictionary<BufferId, LightCookie?[]> _cookies = [];
    // What the frame's lights ask of any view.
    private LightUses _uses;

    /// <summary>Bytes of the cookies at the front of a frame's light buffer, before the lights.</summary>
    public const int CookieBytes = LightCookie.MaxPerFrame * LightCookie.Side * LightCookie.Side;

    public LocalLightShadows(
        GpuDevice device, GroupLayoutId frameSetLayout, ShadowPass pass, FrameSwitches switches,
        (MeshStore Meshes, ShadowWorld World, MaterialTable Materials) casters)
    {
        _gpu = device;
        _switches = switches;
        Tiles = new LightShadowTiles(pass, switches, casters);
        _clusters = new ComputePass(device, "cluster.comp", [frameSetLayout]);
    }

    /// <summary>The lights' shadow tiles: what each draws, which a frame draws again, and how many it kept.</summary>
    public LightShadowTiles Tiles { get; }

    /// <summary>Whether this frame sorts anything into the clusters: a point or spot light, or a reflection probe.</summary>
    public bool ClustersNeeded { get; private set; }

    /// <summary>What the frame's lights ask of the window's lighting pass.</summary>
    public LightUses InView => _lights.LightCount > 0 ? _uses | LightUses.Local : _uses;

    /// <summary>What the frame's lights ask of a picture camera's lighting pass, whose clusters list every light of the frame.</summary>
    public LightUses InPictures => _lights.ProbeLightCount > 0 ? _uses | LightUses.Local : _uses;

    /// <summary>How many texels across the shadow atlas must be for the tiles the last <see cref="Write"/> placed.</summary>
    public int AtlasSize => _lights.AtlasSize;

    /// <summary>How many of the frame's lights light the probes' captures.</summary>
    public int ProbeLightCount => _lights.ProbeLightCount;

    /// <summary>
    /// Picks the point and spot lights the view needs and their shadow tiles, and writes them where the shaders read
    /// them. <paramref name="sorting"/> gives each light's shadow mask channel and the depths the reflection probes cover.
    /// </summary>
    public void Write(
        in FrameSlot frame, FrameUniforms* uniforms, in FrameView view, GpuExtent scene,
        (IReadOnlyDictionary<int, int> MaskChannels, ReflectionProbeOrder Probes) sorting)
    {
        if (view.LocalLights.Length > LocalLight.MaxPerFrame)
        {
            throw new ArgumentException(
                $"A frame can have at most {LocalLight.MaxPerFrame} point and spot lights, not {view.LocalLights.Length}.", nameof(view));
        }

        var probes = sorting.Probes;
        var drawn = _switches.DrawnLocalLights(view);
        _uses = LightingCuts.UsesOf(drawn, view.Picture.LightResponse);
        _lights.Prepare(
            drawn,
            (view.View, view.Projection, (int)scene.Height),
            frame.Lights.Items<GpuLocalLight>(CookieBytes, LocalLight.MaxPerFrame),
            frame.ShadowTiles.Items<GpuShadowTile>(0, LocalLights.MaxTiles),
            shadows: !_switches.Off.HasFlag(RenderEffects.LightShadows),
            maskChannels: sorting.MaskChannels,
            cover: probes.Count > 0 ? (probes.NearDepth, probes.FarDepth) : null);
        // The lights the view sees, then the ones only the probes see.
        frame.Lights.Mark(CookieBytes, (long)_lights.ProbeLightCount * sizeof(GpuLocalLight));
        WriteCookies(frame.Lights);
        frame.ShadowTiles.Mark(0, (long)_lights.Tiles.Length * sizeof(GpuShadowTile));
        ClustersNeeded = _lights.LightCount > 0 || probes.Count > 0;
        uniforms->CountBlock.LocalLightCount = _lights.LightCount;
        uniforms->ClusterBlock.Clusters = new Vector4(_lights.NearDepth, _lights.FarDepth, _lights.Parallel ? 1f : 0f, 0f);
        uniforms->ClusterBlock.Screen = new Vector4(scene.Width, scene.Height, 1f / scene.Width, 1f / scene.Height);
    }

    private void WriteCookies(in CpuBuffer buffer)
    {
        if (!_cookies.TryGetValue(buffer.Id, out var held))
        {
            held = _cookies[buffer.Id] = new LightCookie?[LightCookie.MaxPerFrame];
        }

        for (int slot = 0; slot < _lights.Cookies.Count; slot++)
        {
            var cookie = _lights.Cookies[slot];
            if (held[slot] != cookie)
            {
                buffer.Write((long)slot * cookie.Texels.Length, cookie.Texels);
                held[slot] = cookie;
            }
        }
    }

    /// <summary>
    /// Picks what each shadow tile of the atlas can see, one after another. A tile the atlas still holds as it would be
    /// drawn gets none.
    /// </summary>
    public void Select(ReadOnlySpan<DrawItem> draws, DrawBalls measured, float meshDetailScale) =>
        Tiles.Select(_lights.Tiles, draws, measured, meshDetailScale);

    /// <summary>How many tiles the frame has in the atlas.</summary>
    public int TileCount => _lights.Tiles.Length;

    /// <summary>Draws the shadow tiles of the point and spot lights that need it into the atlas.</summary>
    public void RecordTiles(CommandList list, BindGroupId frameSet, InstanceBuffer instances) =>
        Tiles.Record(list, frameSet, _lights.Tiles, instances);

    /// <summary>
    /// Sorts the point and spot lights into the view's clusters on the GPU, before anything
    /// that lights reads the lists. The last frame to use this slot's lists has finished,
    /// as its fence was waited on, and the layer's barrier after the dispatch makes the lists visible to this frame's
    /// readers.
    /// </summary>
    public void RecordClusters(CommandList list, BindGroupId frameSet) =>
        _clusters.Record(list, [frameSet], [], ((LocalLights.ClusterCount + 63) / 64, 1, 1));

    public void Dispose() => _clusters.Dispose();
}
