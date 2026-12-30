using Rendition.Gpu;
using Rendition.Vulkan;

namespace Rendition.Passes;

/// <summary>
/// The ambient occlusion's and screen bounce's targets, at <see cref="Extent"/>: as traced, blurred across and then
/// down as well, and averaged over the last frames, twice over, so one frame's average is the next one's history.
/// Without the occlusion they are all one pixel big.
/// </summary>
internal sealed class OcclusionTargets : IDisposable
{
    public const GpuFormat AoFormat = GpuFormat.Rgba8Unorm;
    public const GpuFormat AoSteadyFormat = GpuFormat.Rgba16Float;
    public const GpuFormat DepthFormat = GpuFormat.R32Float;
    public const GpuFormat NormalFormat = GpuFormat.Rg16Float;

    /// <param name="used">Whether a frame traces the occlusion, so the targets are made at their size.</param>
    public OcclusionTargets(GpuDevice gpu, GpuExtent sceneExtent, OcclusionResolution resolution, bool used)
    {
        Resolution = resolution;
        Scale = ScaleOf(resolution);
        Extent = used ? Smaller(sceneExtent, Scale) : new GpuExtent(1, 1);
        RenderTarget Color(GpuFormat format, TextureUsage usage) => new(gpu, format, Extent, usage);
        Ao = Color(AoFormat, TextureUsage.RenderTarget);
        AoAcross = Color(AoFormat, TextureUsage.RenderTarget);
        AoBlurred = Color(AoFormat, TextureUsage.RenderTarget);
        var bounce = gpu.Abilities.LightTargetFormat;
        Bounce = Color(bounce, TextureUsage.RenderTarget);
        BounceAcross = Color(bounce, TextureUsage.RenderTarget);
        BounceBlurred = Color(bounce, TextureUsage.RenderTarget);
        if (Scale > 1)
        {
            Surface = (Color(DepthFormat, TextureUsage.RenderTarget), Color(NormalFormat, TextureUsage.RenderTarget));
        }

        AoSteady = [Color(AoSteadyFormat, TextureUsage.RenderTarget), Color(AoSteadyFormat, TextureUsage.RenderTarget)];
        BounceSteady = [Color(AoSteadyFormat, TextureUsage.RenderTarget), Color(AoSteadyFormat, TextureUsage.RenderTarget)];
    }

    /// <summary>The size of the targets: the scene's, or a half or a quarter of it each way, rounded up, or one pixel.</summary>
    public GpuExtent Extent { get; }

    /// <summary>Screen pixels per pixel of the targets, along each axis: 1, 2 or 4.</summary>
    public int Scale { get; }

    /// <summary>What the targets were sized for.</summary>
    public OcclusionResolution Resolution { get; }

    /// <summary>Ambient occlusion as traced, then blurred across, then down as well, which is what the lighting reads.</summary>
    public RenderTarget Ao { get; }

    public RenderTarget AoAcross { get; }

    public RenderTarget AoBlurred { get; }

    /// <summary>
    /// The light bounced from the surfaces on screen, found with the ambient occlusion and blurred with it: rgb is the
    /// average light arriving from them, weighed by the cosine to the normal, in the lit picture's units.
    /// </summary>
    public RenderTarget Bounce { get; }

    public RenderTarget BounceAcross { get; }

    public RenderTarget BounceBlurred { get; }

    /// <summary>
    /// The scene's depth and octahedral normal at the pixel each pixel here was traced for, which the average and the
    /// blur read: from the full-size targets, neighbours <see cref="Scale"/> pixels apart rarely share a cache line. Null
    /// at full resolution, where the scene's own targets are just this.
    /// </summary>
    public (RenderTarget Depth, RenderTarget Normal)? Surface { get; }

    /// <summary>
    /// The occlusion and the bounce averaged over the last frames by ao_temporal.frag, which the blur then reads in
    /// place of <see cref="Ao"/> and <see cref="Bounce"/>. There are two of each: a frame writes the pair at
    /// <see cref="Steady"/> and reads the other, which the frame before wrote, as its history. The occlusion's alpha
    /// is how many frames it averages, and the bounce's the depth it was traced at, which is why neither fits the
    /// traced targets' formats.
    /// </summary>
    public RenderTarget[] AoSteady { get; }

    public RenderTarget[] BounceSteady { get; }

    /// <summary>Which pair of <see cref="AoSteady"/> and <see cref="BounceSteady"/> the last averaged frame wrote, 0 or 1.</summary>
    public int Steady { get; set; }

    /// <summary>
    /// Whether the pair at <see cref="Steady"/> holds last frame's occlusion, for this frame to read as its history.
    /// Until then the occlusion is one frame's, blurred wide.
    /// </summary>
    public bool HistoryReady { get; set; }

    /// <summary>
    /// The size of a half-resolution target for a scene this size. Half rounds up, so the last pixel of an odd row or
    /// column still has a pixel of its own there.
    /// </summary>
    public static GpuExtent HalfSize(GpuExtent extent) => Smaller(extent, 2);

    /// <summary>The size of a target <paramref name="scale"/> times smaller each way than a scene this size, rounded up.</summary>
    public static GpuExtent Smaller(GpuExtent extent, int scale) =>
        new((extent.Width + (uint)scale - 1) / (uint)scale, (extent.Height + (uint)scale - 1) / (uint)scale);

    /// <summary>Screen pixels per pixel of occlusion at <paramref name="resolution"/>, along each axis.</summary>
    public static int ScaleOf(OcclusionResolution resolution) => resolution switch
    {
        OcclusionResolution.Full => 1,
        OcclusionResolution.Half => 2,
        _ => 4,
    };

    public void Dispose()
    {
        Ao.Dispose();
        AoAcross.Dispose();
        AoBlurred.Dispose();
        Bounce.Dispose();
        BounceAcross.Dispose();
        BounceBlurred.Dispose();
        Surface?.Depth.Dispose();
        Surface?.Normal.Dispose();
        foreach (var target in AoSteady)
        {
            target.Dispose();
        }

        foreach (var target in BounceSteady)
        {
            target.Dispose();
        }
    }
}
