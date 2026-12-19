using System.Runtime.InteropServices;
using Rendition.Gpu;
using Rendition.Vulkan;

namespace Rendition.Passes;

/// <summary>
/// What the depth of field shaders are told for a frame. Must match Lens in Shaders/dof_coc.frag,
/// dof_blur.frag and dof_combine.frag.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal struct DepthOfFieldConstants
{
    /// <summary>The largest circle drawn, as a radius in the scene's pixels. A wider one is drawn this wide.</summary>
    public const float MaxRadius = 16f;

    /// <summary>Where the lens is focused, in metres in front of the camera.</summary>
    public float FocusDistance;

    /// <summary>
    /// How many of the scene's pixels across the circle is for a point at the horizon. A point at depth d
    /// gets this times (d − focus) / d, which is negative in front of the focus.
    /// </summary>
    public float PixelsAtInfinity;

    /// <summary>The largest radius, in the scene's pixels.</summary>
    public float MaxRadiusPixels;

    /// <summary>The middle of the tilt-shift's sharp band, as a share of the picture's height from its top.</summary>
    public float TiltCenter;

    /// <summary>Half the tilt-shift band's height, as a share of the picture's height.</summary>
    public float TiltHalfWidth;

    /// <summary>
    /// How fast the tilt-shift's circle grows beyond the band, in the scene's pixels of radius for each picture height
    /// away from its edge. 0 when there's no tilt-shift, and the circle goes by depth.
    /// </summary>
    public float TiltPixels;

    public float Unused0;

    public float Unused1;

    public static unsafe uint Size => (uint)sizeof(DepthOfFieldConstants);

    /// <summary>
    /// The constants for a frame whose scene is <paramref name="sceneWidth"/> by <paramref name="sceneHeight"/>
    /// pixels, or null when no depth of field is drawn: the switch is off, neither the aperture nor a tilt-shift is
    /// open, or the lens settings are ones a view would refuse, which Rendition used alone takes as no depth of field
    /// rather than throwing. A tilt-shift takes the place of the focus.
    /// </summary>
    public static DepthOfFieldConstants? For(in PostSettings post, RenderEffects off, int sceneWidth, int sceneHeight)
    {
        if (off.HasFlag(RenderEffects.DepthOfField) || sceneWidth <= 0 || sceneHeight <= 0)
        {
            return null;
        }

        var tilt = post.Lens.TiltShift;
        if (tilt.IsOn)
        {
            return tilt.IsValid ? Tilted(tilt, sceneHeight) : null;
        }

        float focalLength = ThinLens.FocalLength(post.Lens.FocalLength);
        if (post.Lens.Aperture == 0f || !ThinLens.IsValid(post.Lens.FocusDistance, post.Lens.Aperture, focalLength))
        {
            return null;
        }

        float circle = ThinLens.CircleOfConfusion(float.PositiveInfinity, post.Lens.FocusDistance, post.Lens.Aperture, focalLength);
        return new DepthOfFieldConstants
        {
            FocusDistance = post.Lens.FocusDistance,
            PixelsAtInfinity = ThinLens.InPixels(circle, sceneWidth),
            MaxRadiusPixels = MaxRadius,
        };
    }

    // The blur reaches tilt.Blur of the height at the top and bottom of a band in the middle, so it grows by that over
    // half the height less half the band.
    private static DepthOfFieldConstants Tilted(in TiltShiftSettings tilt, int sceneHeight)
    {
        float halfWidth = SettingsMix.Or(tilt.Width, TiltShiftSettings.DefaultWidth) / 2f;
        return new DepthOfFieldConstants
        {
            TiltCenter = 0.5f - tilt.Center,
            TiltHalfWidth = halfWidth,
            TiltPixels = tilt.Blur * sceneHeight / (0.5f - halfWidth),
            MaxRadiusPixels = MaxRadius,
        };
    }
}

/// <summary>
/// Blurs what's in front of and behind the focus, as a camera lens does. At half size it works out each
/// pixel's circle from its depth, gathers a near layer and a far layer over a disc of 48 taps, and then
/// blends both over the full-size picture: the far layer where the pixel itself is out of focus, the
/// near layer wherever a blurred near thing spreads, even over sharp things behind it.
/// </summary>
internal sealed unsafe class DepthOfFieldPass : IDisposable
{
    private readonly GpuDevice _gpu;
    private readonly DepthOfFieldSets _sets;
    private readonly FullscreenPass _cocPass;
    private readonly FullscreenPass _blurPass;
    private readonly FullscreenPass _combinePass;

    // The half-size layers, made the first time a frame draws depth of field, so a game that never
    // opens a lens never spends the memory on them. Null until then, and again after a resize.
    private DepthOfFieldLayers? _layers;
    private GpuExtent _half;
    private (ViewId Source, ViewId Depth) _reads;

    public DepthOfFieldPass(GpuDevice device, GroupLayoutId frameSetLayout)
    {
        var gpu = device;
        _gpu = gpu;
        _sets = new DepthOfFieldSets(gpu);
        // Group 0 is the frame's set, lent by the pass that fills it; group 1 is laid out from each shader.
        ReadOnlySpan<GroupLayoutId> layouts = [frameSetLayout, default];
        ReadOnlySpan<GpuFormat> hdr = [GpuFormat.Rgba16Float];
        _cocPass = new FullscreenPass(gpu, "dof_coc.frag", hdr, layouts: layouts);
        _blurPass = new FullscreenPass(gpu, "dof_blur.frag", [GpuFormat.Rgba16Float, GpuFormat.Rgba16Float], layouts: layouts);
        _combinePass = new FullscreenPass(gpu, "dof_combine.frag", hdr, blend: true, layouts: layouts);
    }

    /// <summary>
    /// Sizes the half-size layers for scene targets <paramref name="extent"/> in size, and points the
    /// passes at <paramref name="source"/>, the picture blurred, and <paramref name="depth"/>, which glass
    /// leaves read-only. The layers are made by the first <see cref="Record"/> after, so frames still in
    /// flight must have finished.
    /// </summary>
    public void SetTargets(ViewId source, ViewId depth, GpuExtent extent)
    {
        DestroyLayers();
        _half = new GpuExtent(Math.Max((extent.Width + 1) / 2, 1), Math.Max((extent.Height + 1) / 2, 1));
        _reads = (source, depth);
    }

    /// <summary>Whether the half-size layers exist yet: only once a frame has drawn depth of field.</summary>
    public bool HasTargets => _layers is not null;

    /// <summary>Reads a different picture from the next frame on. Frames still in flight must have finished.</summary>
    public void SetSource(ViewId source, ViewId depth)
    {
        _reads = (source, depth);
        if (_layers is not null)
        {
            WriteSets(_layers);
        }
    }

    /// <summary>
    /// Blurs <paramref name="target"/>, the picture <see cref="SetSource"/> was given, in place. It must be
    /// ready to sample, and is left ready to sample again.
    /// </summary>
    public void Record(
        CommandList list, BindGroupId frameSet, RenderTarget target, in DepthOfFieldConstants constants)
    {
        if (_layers is null)
        {
            // The first frame to draw depth of field since start or a resize. Nothing has used the
            // groups yet, so they can be made while recording.
            _layers = new DepthOfFieldLayers(_gpu, _half);
            WriteSets(_layers);
        }

        var layers = _layers;
        var lens = constants;
        var bytes = new ReadOnlySpan<byte>(&lens, (int)DepthOfFieldConstants.Size);
        var frame = frameSet;

        _cocPass.Record(list, [Draw(layers.Coc, LoadOp.DontCare)], [frame, _sets.Coc.Id], bytes);
        _blurPass.Record(list, [Draw(layers.Near, LoadOp.DontCare), Draw(layers.Far, LoadOp.DontCare)],
            [frame, _sets.Blur.Id], bytes);
        // The combine blends over the picture, so it keeps what's there.
        _combinePass.Record(list, [Draw(target, LoadOp.Load)], [frame, _sets.Combine.Id], bytes);
    }

    public void Dispose()
    {
        DestroyLayers();
        _combinePass.Dispose();
        _blurPass.Dispose();
        _cocPass.Dispose();
        _sets.Dispose();
    }

    private static ColorTarget Draw(RenderTarget target, LoadOp load) => new(target.Id, load, default);

    private void WriteSets(DepthOfFieldLayers layers) =>
        _sets.Write(_reads.Source, _reads.Depth, layers, (_cocPass.Pipeline, _blurPass.Pipeline, _combinePass.Pipeline));

    private void DestroyLayers()
    {
        _layers?.Dispose();
        _layers = null;
    }
}
