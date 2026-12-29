using Rendition.Gpu;
using Rendition.Passes;
using Rendition.Vulkan;

namespace Rendition;

/// <summary>
/// Blurs what is out of focus and what moves fast, adds bloom and the lens flare, paints the picture, meters the exposure
/// and tonemaps it into Ldr.
/// </summary>
internal sealed class PostStage
{
    private readonly GpuTimer _timer;
    private readonly DepthOfFieldPass _depthOfField;
    private readonly MotionBlurPass _motionBlur;
    private readonly BloomPass _bloom;
    private readonly TonemapPass _tonemap;
    private (DepthOfFieldConstants? Lens, TonemapParts Tonemap, (GpuTexture Texture, int Slot) Dirt) _taken;

    public PostStage(GpuDevice device, DescriptorKit kit, GpuTimer timer, GBuffer targets, (ViewId Source, Func<int> ShaderReloads) inputs)
    {
        var source = inputs.Source;
        _timer = timer;
        _bloom = new BloomPass(device, targets.Picture.Resolved.Id, targets.Picture.SizeFor(TargetUses.Bloom));
        Flare = new LensFlarePass(device, kit.Nearest, targets.Picture.SizeFor(TargetUses.LensFlare));
        Flare.SetDepth(targets.Depth.Id);
        Meter = new ExposureMeter(device, kit.Nearest);
        _depthOfField = new DepthOfFieldPass(device, kit.FrameGroup);
        _motionBlur = new MotionBlurPass(device, kit.FrameGroup);
        _depthOfField.SetTargets(source, targets.Depth.Id, targets.Extent);
        _motionBlur.SetTargets(MotionBlurReads.Of(source, targets), targets.Extent, targets.Picture.Display);
        Grade = new GradeLut(device, kit, inputs.ShaderReloads);
        _tonemap = new TonemapPass(device, kit, Meter.Layout);
        Paint = new PaintPass(device, kit.FrameGroup, Meter.Layout);
        Paint.SetTargets(source, targets.Depth.Id, targets.Picture.Display);
    }

    /// <summary>What meters the frame's brightness for auto exposure, which FSR and tonemapping read.</summary>
    public ExposureMeter Meter { get; }

    /// <summary>The grade baked into a table, which tonemapping reads, and the artists' colour tables.</summary>
    public GradeLut Grade { get; }

    /// <summary>The lens flare, which takes the frame's lights before the frame is recorded and draws after bloom.</summary>
    public LensFlarePass Flare { get; }

    /// <summary>The oil-paint look, which takes the frame's paint before the frame is recorded and draws after bloom.</summary>
    public PaintPass Paint { get; }

    /// <summary>
    /// Takes the lens the view asks for, or none when depth of field is left out or the lens is a pinhole, and the parts
    /// of the tonemap its finish uses. One is the soft blur, which needs bloom's blur whether or not the glow shows. Another
    /// is the dirt on the lens, whose texture <paramref name="frame"/>'s slot draws with. Dirt whose texture is gone, or
    /// never was, is a clean lens.
    /// </summary>
    public void TakeLens(in FrameView view, RenderEffects off, GpuExtent scene, (BindlessSlots Textures, int Slot) frame)
    {
        var post = PostGrade.Without(view.Picture.Post, off);
        if (post.Lens.Dirt.Texture is { } dirt && !frame.Textures.IsLive(dirt.Index))
        {
            post.Lens.Dirt = default;
        }

        _taken = (
            DepthOfFieldConstants.For(view.Picture.Post, off, (int)scene.Width, (int)scene.Height),
            TonemapCuts.Kept(post),
            (frame.Textures.TextureAt(post.Lens.Dirt.Texture?.Index ?? frame.Textures.Fallback), frame.Slot));
        _motionBlur.Take(view.Picture.Post, off, scene);
    }

    /// <summary>The exposure's clock, whose step says how the last frame was metered.</summary>
    public ExposureClock Clock { get; } = new();

    /// <summary>
    /// Moves the exposure's clock on to the frame's time. Done just before the frame is recorded, so a frame that is
    /// never drawn doesn't move the clock.
    /// </summary>
    public void StepExposure(in FrameView view, RenderEffects off) =>
        Clock.Next(!off.HasFlag(RenderEffects.AutoExposure), view.Time, Exposure.Aim(view.Picture.Post));

    /// <summary>
    /// Starts this stage's exposure from <paramref name="from"/>'s, so its next metered frame carries on from there and
    /// doesn't snap to its own target. False, leaving it to snap, when the frame isn't metered or <paramref name="from"/>
    /// hasn't metered a frame yet. The caller copies the meter's state with <see cref="ExposureMeter.CopyExposureFrom"/>.
    /// </summary>
    public bool SeedExposure(PostStage from, in FrameView view, RenderEffects off)
    {
        if (off.HasFlag(RenderEffects.AutoExposure) || !from.Clock.Running)
        {
            return false;
        }

        Clock.Seed(view.Time);
        return true;
    }

    /// <summary>
    /// Blurs what is out of focus, adds bloom, paints, meters the exposure and tonemaps the picture into Ldr, and into
    /// <paramref name="window"/> as well when it is given; see <see cref="FinishStage.WindowToFill"/>.
    /// </summary>
    public void Record(
        CommandList list, BindGroupId frameSet, GBuffer targets, (bool ReadsAntiAliased, RenderEffects Off) display, WindowImage? window = null)
    {
        var source = display.ReadsAntiAliased ? targets.Picture.Resolved : targets.Hdr;

        // After the history is kept, so anti-aliasing and reflections next frame see the scene sharp. Bloom
        // and the meter read the blurred picture. Probe captures never come here, so they stay sharp.
        if (_taken.Lens is { } lens)
        {
            _depthOfField.Record(list, frameSet, source, lens);
        }

        _timer.Mark(list);
        // After depth of field, as a camera's shutter takes in the lens's picture.
        _motionBlur.Record(list, frameSet, source);

        _timer.Mark(list);
        // Timed together: bloom and the flare are both light added onto the picture, which the tonemap reads.
        // The soft blur reads bloom's blur, so bloom runs for it even with the glow off.
        _bloom.Record(list, _taken.Tonemap.HasFlag(TonemapParts.Soften) ? display.Off & ~RenderEffects.Bloom : display.Off);
        Flare.Record(list);
        _timer.Mark(list);

        // Painted after bloom, which keeps the unpainted picture's glow, and before the meter and the tonemap.
        if (Paint.Painting)
        {
            Paint.Record(list, (frameSet, Meter.Group), source);
        }

        _timer.Mark(list);

        // Metered from the lit frame before bloom. Its time counts towards the tonemap's.
        if (Clock.Step is { } exposureStep)
        {
            Meter.Record(list, exposureStep);
        }

        Grade.Record(list, frameSet);
        _tonemap.Record(list, (targets.Picture.Ldr, window), _taken.Tonemap, _taken.Dirt, (frameSet, Meter.Group, Grade.ReadGroup));
        _timer.Mark(list);
    }

    /// <summary>
    /// Points tonemapping and the meter at <paramref name="source"/>, the anti-aliased image or the lit one, and at bloom.
    /// The source is the picture's own size, so reading it smoothly changes nothing at a pixel's centre, and lets the
    /// colour fringes and the speed blur read between pixels.
    /// </summary>
    public void WriteSets(ViewId source, GBuffer targets)
    {
        _tonemap.SetSources(source, _bloom.Result, Flare.Result);
        Meter.SetSource(source, targets.Picture.Display);
    }

    /// <summary>Points bloom, tonemapping, the meter and depth of field at <paramref name="source"/>.</summary>
    public void SetSource(ViewId source, GBuffer targets)
    {
        _bloom.SetSource(source);
        WriteSets(source, targets);
        _depthOfField.SetSource(source, targets.Depth.Id);
        _motionBlur.SetSource(MotionBlurReads.Of(source, targets));
        Paint.SetSource(source, targets.Depth.Id);
        Flare.SetDepth(targets.Depth.Id);
    }

    /// <summary>Makes bloom's chain, the flare's target and depth of field's targets for new targets.</summary>
    public void Resize(ViewId source, GBuffer targets)
    {
        _bloom.Resize(source, targets.Picture.SizeFor(TargetUses.Bloom));
        Flare.Resize(targets.Picture.SizeFor(TargetUses.LensFlare));
        Flare.SetDepth(targets.Depth.Id);
        _depthOfField.SetTargets(source, targets.Depth.Id, targets.Extent);
        _motionBlur.SetTargets(MotionBlurReads.Of(source, targets), targets.Extent, targets.Picture.Display);
        Paint.SetTargets(source, targets.Depth.Id, targets.Picture.Display);
    }

    public void Dispose()
    {
        _tonemap.Dispose();
        Paint.Dispose();
        Grade.Dispose();
        Meter.Dispose();
        _motionBlur.Dispose();
        _depthOfField.Dispose();
        Flare.Dispose();
        _bloom.Dispose();
    }
}
