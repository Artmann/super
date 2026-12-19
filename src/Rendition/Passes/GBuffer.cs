using Rendition.Gpu;
using Rendition.Vulkan;

namespace Rendition.Passes;

/// <summary>The screen-sized images the passes hand to each other. Layout is in "Frame structure" in docs/design/rendition.md.</summary>
internal sealed class GBuffer : IDisposable
{
    public const GpuFormat BaseColorFormat = GpuFormat.Rgba8UnormSrgb;
    public const GpuFormat NormalFormat = GpuFormat.Rgba16Float;
    public const GpuFormat EmissiveFormat = GpuFormat.Rgba16Float;
    public const GpuFormat DepthFormat = GpuFormat.Depth32Float;
    public const GpuFormat HdrFormat = PictureTargets.HdrFormat;
    public const GpuFormat AoFormat = OcclusionTargets.AoFormat;
    public const GpuFormat AoSteadyFormat = OcclusionTargets.AoSteadyFormat;
    public const GpuFormat LdrFormat = PictureTargets.LdrFormat;
    public const GpuFormat MotionFormat = GpuFormat.Rg16Float;
    public const GpuFormat BakedFormat = GpuFormat.Rgba16Float;
    public const GpuFormat MaskFormat = GpuFormat.Rgba8Unorm;
    public const GpuFormat ReflectionSourceFormat = GpuFormat.R8Unorm;

    /// <summary>Mip levels of <see cref="SceneColor"/>, each half the last, for frosted glass to blur by.</summary>
    public const uint SceneColorMips = 7;

    /// <summary>The scene's size: every target but the <see cref="Picture"/>'s display-sized ones.</summary>
    public readonly GpuExtent Extent;

    public readonly RenderTarget BaseColor;
    public readonly RenderTarget Normal;
    /// <summary>Normal as the opaque surfaces left it, for decals to read while they write Normal.</summary>
    public readonly RenderTarget NormalCopy;

    public readonly RenderTarget Emissive;

    /// <summary>
    /// How far each pixel's surface moved on screen since last frame, in pixels, from now back to then. Cleared to
    /// zero where nothing was drawn. See <see cref="Motion"/>.
    /// </summary>
    public readonly RenderTarget Motion;

    /// <summary>
    /// The soft diffuse light a lightmap gives each pixel, already turned by its normal, in the irradiance map's units,
    /// with alpha how much the lightmap counts: 1 where the pixel is lightmapped, less in a chunk's edge band, where the
    /// lighting blends it with the live light. Cleared to zero, which the lighting reads as not lightmapped.
    /// </summary>
    public readonly RenderTarget Baked;

    /// <summary>
    /// Each lightmapped pixel's baked shadow mask, one channel a Mixed light. On any other pixel, red is the share of the
    /// suns' and the sky's light its surface takes and green the share of the suns' shadows, as a surface shader's
    /// <c>takeDaylight</c> set them, and blue the share of the suns' light alone, as its <c>takeSunlight</c> set it.
    /// Cleared to 1: fully lit, and all of the daylight.
    /// </summary>
    public readonly RenderTarget Mask;

    /// <summary>1 where the visible opaque surface opts into custom screen-space reflections, 0 elsewhere.</summary>
    public readonly RenderTarget ReflectionSource;

    public readonly RenderTarget Depth;
    public readonly RenderTarget Hdr;

    /// <summary>
    /// The diffuse light of subsurface materials, which the lighting pass writes beside Hdr: the first mip of
    /// <see cref="SceneColor"/>, which nothing needs until glass copies the lit picture over it.
    /// </summary>
    public ViewId Scatter => SceneColor.LayerIds[0];

    /// <summary>
    /// <see cref="Scatter"/> after spreading across the screen, or null until a frame lights a subsurface material, as
    /// most scenes have none. <see cref="LightingStage"/> makes it, and it is freed with the rest.
    /// </summary>
    public RenderTarget? ScatterBlurred { get; set; }

    /// <summary>The ambient occlusion's and screen bounce's targets.</summary>
    public readonly OcclusionTargets Occlusion;

    /// <summary>
    /// The screen-space reflections, traced before the lighting reads them: the colour each ray found, with alpha how
    /// far to trust it, or -1 where the surface isn't traced.
    /// </summary>
    public readonly RenderTarget Traced;

    /// <summary>What <see cref="Traced"/> was sized for.</summary>
    public readonly ReflectionResolution Reflections;

    /// <summary>
    /// The picture after anti-aliasing, at the display's size: the scene's own size, unless FSR or TAA upscales it to the
    /// window's. Each set of targets keeps what its images hold, so drawing a reflection probe into its small targets
    /// leaves the screen's alone.
    /// </summary>
    public readonly PictureTargets Picture;

    /// <summary>A copy of Hdr behind the glass, with blurrier mips, for glass to see through and bend. Until then <see cref="Scatter"/> uses it.</summary>
    public readonly RenderTarget SceneColor;

    /// <param name="display">The picture's size after anti-aliasing, the scene's own unless an upscaler draws it larger.</param>
    /// <param name="history">The size of the history: the scene's own unless TAA blends at <paramref name="display"/>.</param>
    /// <param name="uses">Which of the targets that depend on the effects to make full size.</param>
    public GBuffer(
        GpuDevice device, GpuExtent extent, GpuExtent? display = null, ReflectionResolution reflections = ReflectionResolution.Half,
        OcclusionResolution occlusion = OcclusionResolution.Half, GpuExtent? history = null,
        TargetUses uses = TargetUses.All)
    {
        Extent = extent;
        Reflections = reflections;
        var tracedExtent = !uses.HasFlag(TargetUses.Reflections) ? new GpuExtent(1, 1)
            : reflections == ReflectionResolution.Full ? extent : OcclusionTargets.HalfSize(extent);
        RenderTarget Color(GpuFormat format, TextureUsage usage) => new(device, format, extent, usage);
        BaseColor = Color(BaseColorFormat, TextureUsage.RenderTarget);
        Normal = Color(NormalFormat, TextureUsage.RenderTarget | TextureUsage.CopySource);
        NormalCopy = Color(NormalFormat, TextureUsage.CopyDestination);
        Emissive = Color(EmissiveFormat, TextureUsage.RenderTarget);
        Motion = Color(MotionFormat, TextureUsage.RenderTarget);
        Baked = Color(BakedFormat, TextureUsage.RenderTarget);
        Mask = Color(MaskFormat, TextureUsage.RenderTarget);
        ReflectionSource = Color(ReflectionSourceFormat, TextureUsage.RenderTarget | TextureUsage.Sampled);
        Depth = new RenderTarget(device, DepthFormat, extent, TextureUsage.RenderTarget);
        // Where the device can trace, the trace debug view writes it from a compute shader instead of lighting it.
        Hdr = Color(HdrFormat, TextureUsage.RenderTarget | TextureUsage.CopySource | (device.Abilities.CanTrace ? TextureUsage.Storage : 0));
        Picture = new PictureTargets(device, display ?? extent, history ?? extent, uses);
        Occlusion = new OcclusionTargets(device, extent, occlusion);
        Traced = new RenderTarget(device, HdrFormat, tracedExtent, TextureUsage.RenderTarget);

        // Up to SceneColorMips levels, stopping before a level would be smaller than one pixel.
        uint mips = Math.Min(SceneColorMips, (uint)Math.Floor(Math.Log2(Math.Max(1u, Math.Min(extent.Width, extent.Height)))) + 1);
        SceneColor = new RenderTarget(
            device, HdrFormat, extent, TextureUsage.RenderTarget, mips: mips);
    }

    public void Dispose()
    {
        Traced.Dispose();
        BaseColor.Dispose();
        Normal.Dispose();
        NormalCopy.Dispose();
        Emissive.Dispose();
        Motion.Dispose();
        Baked.Dispose();
        Mask.Dispose();
        ReflectionSource.Dispose();
        Depth.Dispose();
        Hdr.Dispose();
        ScatterBlurred?.Dispose();
        Occlusion.Dispose();
        Picture.Dispose();
        SceneColor.Dispose();
    }
}
