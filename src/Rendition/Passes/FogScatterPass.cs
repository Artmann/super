using System.Runtime.InteropServices;
using Rendition.Gpu;
using Rendition.Vulkan;

namespace Rendition.Passes;

/// <summary>What the last fog scattering shader is told for a frame. Must match Scatter in Shaders/fog_scatter_combine.frag.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct FogScatterConstants
{
    /// <summary>The share of the light the fog turned aside that reaches the camera blurred, from 0 to 1.</summary>
    public float Strength;

    public float Unused0;

    public float Unused1;

    public float Unused2;

    public static unsafe int Size => sizeof(FogScatterConstants);

    /// <summary>
    /// The constants for a frame, or null when nothing scatters: the fog's scattering is 0 or isn't a number, or
    /// neither <paramref name="fog"/> nor <paramref name="volumetric"/>, as <see cref="Fog"/> and
    /// <see cref="VolumetricFog"/> pack them, holds any fog. More than 1 counts as 1.
    /// </summary>
    public static FogScatterConstants? For(in FogSettings settings, float fog, float volumetric) =>
        settings.Scattering > 0f && (fog > 0f || volumetric > 0f)
            ? new FogScatterConstants { Strength = MathF.Min(settings.Scattering, 1f) }
            : null;
}

/// <summary>
/// Light scattered more than once in the fog: what's seen through it goes soft, and lamps glow into it. The scene's
/// light is gathered at half size by how much fog lies in front of it, blurred wide by a <see cref="BlurChain"/>, and
/// blended back over each pixel by the fog in front of that pixel.
/// </summary>
internal sealed unsafe class FogScatterPass : IDisposable
{
    // The blur stops shrinking when it's about this many pixels high, so it reaches the same share of the picture at
    // any resolution.
    private const float SmallestHeight = 16f;

    private readonly GpuDevice _gpu;
    private readonly FullscreenPass _gatherPass;
    private readonly FullscreenPass _combinePass;
    private readonly BlurPasses _blurPasses;
    private readonly ImageGroup _gatherGroup;
    private readonly ImageGroup _combineGroup;
    private readonly SamplerId _nearest;

    // Made the first time a frame scatters, so a game without it never spends the memory. Null until then, and again
    // after a resize.
    private (RenderTarget Gathered, BlurChain Blur)? _layers;
    private (RenderTarget Scene, ViewId Depth, GpuExtent Extent) _targets;
    private FogScatterConstants? _taken;

    public FogScatterPass(GpuDevice gpu, DescriptorKit kit)
    {
        _gpu = gpu;
        _nearest = kit.Nearest;
        // Group 0 is the frame's set, which holds the volumetric fog; group 1 is laid out from each shader.
        ReadOnlySpan<GroupLayoutId> layouts = [kit.FrameGroup, default];
        _gatherPass = new FullscreenPass(gpu, "fog_scatter_gather.frag", [GBuffer.HdrFormat], layouts: layouts);
        _combinePass = new FullscreenPass(gpu, "fog_scatter_combine.frag", [GBuffer.HdrFormat], blend: true, layouts: layouts);
        _blurPasses = new BlurPasses(gpu);
        _gatherGroup = new ImageGroup(gpu, kit.Nearest);
        _combineGroup = new ImageGroup(gpu, _blurPasses.Sampler);
    }

    /// <summary>Whether the blur's targets exist: only once a frame has scattered.</summary>
    public bool HasTargets => _layers is not null;

    /// <summary>
    /// Points the pass at the lit scene and its depth in <paramref name="targets"/>. The blur's targets are made by the
    /// first <see cref="Record"/> after that scatters, so frames still in flight must have finished.
    /// </summary>
    public void SetTargets(GBuffer targets)
    {
        DestroyLayers();
        _targets = (targets.Hdr, targets.Depth.Id, targets.Extent);
    }

    /// <summary>Takes what the next recorded frame scatters, or null for nothing.</summary>
    public void Take(FogScatterConstants? constants) => _taken = constants;

    /// <summary>Scatters the lit scene in place, or does nothing when the frame has no scattering.</summary>
    public void Record(CommandList list, BindGroupId frameSet)
    {
        if (_taken is not { } constants)
        {
            return;
        }

        var (gathered, blur) = _layers ??= MakeLayers();
        _gatherPass.Record(list, [new ColorTarget(gathered.Id, LoadOp.DontCare, default)], [frameSet, _gatherGroup.Id], []);
        blur.Record(list);
        // The combine blends over the scene, so it keeps what's there.
        _combinePass.Record(list, [new ColorTarget(_targets.Scene.Id, LoadOp.Load, default)], [frameSet, _combineGroup.Id],
            new ReadOnlySpan<byte>(&constants, FogScatterConstants.Size));
    }

    public void Dispose()
    {
        DestroyLayers();
        _combineGroup.Dispose();
        _gatherGroup.Dispose();
        _blurPasses.Dispose();
        _combinePass.Dispose();
        _gatherPass.Dispose();
    }

    /// <summary>How many times the blur halves a gathered image <paramref name="height"/> pixels high.</summary>
    internal static int LevelsFor(int height) =>
        Math.Clamp((int)MathF.Round(MathF.Log2(height / SmallestHeight)), 2, 8);

    // Nothing has used the groups since the last targets were let go, so they can be made while recording.
    private (RenderTarget Gathered, BlurChain Blur) MakeLayers()
    {
        var (scene, depth, extent) = _targets;
        var half = new GpuExtent(Math.Max((extent.Width + 1) / 2, 1), Math.Max((extent.Height + 1) / 2, 1));
        var gathered = new RenderTarget(_gpu, GBuffer.HdrFormat, half, TextureUsage.RenderTarget);
        var blur = new BlurChain(_gpu, _blurPasses, gathered.Id, half, LevelsFor((int)half.Height));
        _gatherGroup.Make(_gatherPass.Pipeline, 1,
            [("sceneTexture", scene.Id), new GroupImage("depthTexture", depth, _nearest)]);
        _combineGroup.Make(_combinePass.Pipeline, 1,
            [("blurTexture", blur.Result), new GroupImage("depthTexture", depth, _nearest)]);
        return (gathered, blur);
    }

    private void DestroyLayers()
    {
        if (_layers is { } layers)
        {
            layers.Blur.Dispose();
            layers.Gathered.Dispose();
            _layers = null;
        }
    }
}
