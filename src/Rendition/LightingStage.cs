using Rendition.Gpu;
using Rendition.Passes;
using Rendition.Vulkan;

namespace Rendition;

/// <summary>
/// Lights the G-buffer: the screen-space reflections and the local lights' shared sums the lighting reads, the
/// lighting pass itself, and the spread of skin and wax across the screen and down it, drawn through the GPU layer.
/// </summary>
internal sealed unsafe class LightingStage : IDisposable
{
    private readonly GpuDevice _gpu;
    private readonly DescriptorKit _kit;
    private readonly Sources _sources;
    private readonly FullscreenPass _reflectionPass;
    private readonly FullscreenPass _scatterAcrossPass;
    private readonly FullscreenPass _scatterDownPass;
    private readonly SharedLightPass _sharedLight;

    // The reflections' images, and the spread's: across from the lit scatter, then down from the blurred one.
    private readonly (ImageGroup Reflection, ImageGroup Across, ImageGroup Down, SamplerId Linear) _inputs;

    // The lighting pass's textures, which the probe debug view's spheres read too.
    private readonly ImageGroup _lighting;

    /// <summary>
    /// The lighting pass is lent the lighting set's layout, which the probe debug view's spheres read too, and the
    /// material table's. The reflections and the spread lay out their own images from their shaders.
    /// </summary>
    public LightingStage(GpuDevice gpu, DescriptorKit kit, Sources sources)
    {
        _gpu = gpu;
        _kit = kit;
        _sources = sources;
        LightingPasses = new(MakeLightingPass, pass => pass.Dispose());
        var nearest = gpu.CreateSampler(new SamplerDescription(SamplerFilter.Nearest));
        _sharedLight = new SharedLightPass(gpu, kit, nearest);
        _lighting = new ImageGroup(gpu, kit.Nearest);
        _inputs = (new ImageGroup(gpu, nearest), new ImageGroup(gpu, nearest), new ImageGroup(gpu, nearest),
            gpu.CreateSampler(new SamplerDescription(SamplerFilter.Linear)));

        var hdr = GBuffer.HdrFormat;
        var materials = sources.Resources.Group.Layout;
        _reflectionPass = new FullscreenPass(gpu, "reflections.frag", [hdr], layouts: [kit.FrameGroup, default]);
        _scatterAcrossPass = new FullscreenPass(gpu, "sss_blur.frag", [hdr], layouts: [kit.FrameGroup, default, materials]);
        _scatterDownPass = new FullscreenPass(gpu, "sss_blur.frag", [hdr], blend: true, layouts: [kit.FrameGroup, default, materials]);
    }

    /// <summary>The lighting pass, made for each mix of parts the first time a frame needs it. Tests count the mixes.</summary>
    public PartPipelines<LightingParts, FullscreenPass> LightingPasses { get; }

    /// <summary>The lighting pass's group, which the probe debug view's spheres read too. 0 before the first <see cref="WriteSets"/>.</summary>
    public BindGroupId LightingGroup => _lighting.Id;

    /// <summary>
    /// Traces the screen-space reflections from the G-buffer just drawn and last frame's picture, for the lighting to
    /// read: one ray a pixel, or one for each block of four at <see cref="ReflectionResolution.Half"/>. Left out when
    /// nothing would be traced: with reflections or specular off, or with no last frame. The lighting reads no
    /// reflection then, but it still binds the target.
    /// </summary>
    public void RecordReflections(CommandList list, GBuffer targets, BindGroupId frameSet, RenderEffects off)
    {
        if (!targets.Picture.HistoryReady || (off & (RenderEffects.Reflections | RenderEffects.Specular)) != 0)
        {
            return;
        }

        int scale = targets.Lighting.Reflections == ReflectionResolution.Full ? 1 : 2;
        _reflectionPass.Record(list, [new ColorTarget(targets.Lighting.Traced.Id, LoadOp.DontCare, default)],
            [frameSet, _inputs.Reflection.Id], new ReadOnlySpan<byte>(&scale, sizeof(int)));
    }

    /// <summary>
    /// Lights the G-buffer into Hdr, and spreads the diffuse light of skin and wax across the screen, then down it and
    /// onto the lit image. Nothing to spread when no material scatters, or while subsurface is off. Leaves Hdr ready to
    /// sample, as the layer leaves every target. The lighting runs without the parts that
    /// <paramref name="asked"/>, the effects the view leaves out and what its lights use, and the
    /// materials leave nothing to do (<see cref="LightingCuts"/>); the first frame that needs a new mix of them waits
    /// while its pipeline is built. A mix with local lights is built beside the one without, whichever the frame
    /// draws, so no later frame waits when the first light comes into view or the last one leaves it. Where the targets hold the local lights' shared sums
    /// (<see cref="LightingTargets.SharesLight"/>) and local lights reach the view and the frame has no specular light, the sums are drawn
    /// first, at half the size, and the lighting shares them between pixels; the timer counts both as the lighting.
    /// </summary>
    public void RecordLighting(CommandList list, GBuffer targets, BindGroupId frameSet, (RenderEffects Off, LightUses Lights) asked, GpuTimer timer)
    {
        var resources = _sources.Resources;
        var frame = frameSet;
        var looks = resources.Materials.Looks;
        var kept = LightingCuts.Kept(asked.Off, looks, asked.Lights);
        bool lit = asked.Lights.HasFlag(LightUses.Local);
        if (!_sharedLight.Record(list, targets, frame, kept, lit))
        {
            kept &= ~LightingParts.SharedLocalLights;
        }

        var (all, unlit) = (LightingPasses.For(kept), LightingPasses.For(LightingCuts.WithoutLocalLights(kept)));
        var lighting = lit ? all : unlit;
        bool scatters = kept.HasFlag(LightingParts.Subsurface);
        lighting.Record(list, [new ColorTarget(targets.Hdr.Id, LoadOp.DontCare, default), new ColorTarget(targets.Scatter, LoadOp.DontCare, default)],
            [frame, _lighting.Id, resources.GroupFor(lighting.Pipeline, 2)], []);
        timer.Mark(list);

        if (scatters)
        {
            var blurred = targets.ScatterBlurred ?? MakeScatterBlurred(targets);
            var across = BlurConstants.Across;
            var down = BlurConstants.Down;
            _scatterAcrossPass.Record(list, [new ColorTarget(blurred.Id, LoadOp.DontCare, default)], [frame, _inputs.Across.Id, resources.GroupFor(_scatterAcrossPass.Pipeline, 2)],
                new ReadOnlySpan<byte>(&across, (int)BlurConstants.Size));
            _scatterDownPass.Record(list, [new ColorTarget(targets.Hdr.Id, LoadOp.Load, default)], [frame, _inputs.Down.Id, resources.GroupFor(_scatterDownPass.Pipeline, 2)],
                new ReadOnlySpan<byte>(&down, (int)BlurConstants.Size));
        }

        timer.Mark(list);
    }

    /// <summary>
    /// Makes the lighting pass with only the <paramref name="kept"/> parts built in. Only one with subsurface writes the
    /// scattered light, whose target is as big as the picture.
    /// </summary>
    private FullscreenPass MakeLightingPass(LightingParts kept)
    {
        var hdr = GBuffer.HdrFormat;
        return new FullscreenPass(_gpu, "lighting.frag", [hdr, hdr],
            layouts: [_kit.FrameGroup, _kit.LightingGroup, _sources.Resources.Group.Layout],
            overrides: LightingCuts.Constants(kept),
            written: kept.HasFlag(LightingParts.Subsurface) ? 2 : 1);
    }

    /// <summary>
    /// Points the lighting pass, the screen reflections, the local lights' sums and the spread of skin and wax at the
    /// targets. Makes the bind groups again, so it must only be called while the GPU is idle.
    /// </summary>
    public void WriteSets(GBuffer targets, ViewId shadowDepth)
    {
        WriteLightingGroup(targets, shadowDepth);
        _sharedLight.Write(targets);
        _inputs.Reflection.Make(_reflectionPass.Pipeline, 1,
        [
            ("depthTexture", targets.Depth.Id),
            ("normalRoughnessAoTexture", targets.Normal.Id),
            ("emissiveClearcoatTexture", targets.Emissive.Id),
            new GroupImage("historyTexture", targets.Picture.History.Id, _inputs.Linear),
        ]);
        _inputs.Across.Make(_scatterAcrossPass.Pipeline, 1, [("scatterTexture", targets.Scatter), ("depthTexture", targets.Depth.Id)]);
        if (targets.ScatterBlurred is { } blurred)
        {
            WriteDownGroup(targets, blurred);
        }
    }

    // The targets were made while the GPU was idle and no frame has spread light in them yet, so no frame in flight
    // reads the group replaced here.
    private RenderTarget MakeScatterBlurred(GBuffer targets)
    {
        var blurred = new RenderTarget(_gpu, GBuffer.HdrFormat, targets.Extent, TextureUsage.RenderTarget);
        targets.ScatterBlurred = blurred;
        WriteDownGroup(targets, blurred);
        return blurred;
    }

    private void WriteDownGroup(GBuffer targets, RenderTarget blurred) =>
        _inputs.Down.Make(_scatterDownPass.Pipeline, 1, [("scatterTexture", blurred.Id), ("depthTexture", targets.Depth.Id)]);

    // Every texture but the shadow comparison, the probe atlases and the planar picture reads its nearest
    // texel; the environment and the reflection probes blend texels and mips. The names are KitEntries.LightingTextures.
    private void WriteLightingGroup(GBuffer targets, ViewId shadowDepth)
    {
        var (environment, volume, mip) = (_sources.Environment, _sources.ProbeVolume, _kit.Mip);
        _lighting.Make(_kit.LightingGroup,
        [
            ("baseColorMetallicTexture", targets.BaseColor.Id),
            ("normalRoughnessAoTexture", targets.Normal.Id),
            ("depthTexture", targets.Depth.Id),
            ("shadowDepthTexture", shadowDepth),
            new GroupImage("shadowCompareTexture", _sources.Shadows.Target.Id, _kit.Shadow),
            new GroupImage("reflectionTexture", environment.Reflections, mip),
            new GroupImage("irradianceTexture", environment.Irradiance, mip),
            ("emissiveClearcoatTexture", targets.Emissive.Id),
            ("ambientOcclusionTexture", targets.Occlusion.AoBlurred.Id),
            ("sharedLightTexture", targets.Lighting.SharedLight.Id),
            new GroupImage("probeTexture", _sources.ReflectionProbes.Cubes.View, mip),
            new GroupImage("probeIrradianceAtlas", volume.Atlases.IrradianceView, _kit.Linear, GroupImageUse.Stored),
            new GroupImage("probeDepthAtlas", volume.Atlases.DepthView, _kit.Linear, GroupImageUse.Stored),
            ("bakedTexture", targets.Baked.Id),
            ("shadowMaskTexture", targets.Mask.Id),
            ("tracedTexture", targets.Lighting.Traced.Id),
            ("bounceTexture", targets.Occlusion.BounceBlurred.Id),
            new GroupImage("backgroundTexture", environment.Background, mip),
            new GroupImage("planarTexture", _sources.Planar.Picture.Layers, mip),
        ]);
    }

    public void Dispose()
    {
        _lighting.Dispose();
        _sharedLight.Dispose();
        _inputs.Reflection.Dispose();
        _inputs.Across.Dispose();
        _inputs.Down.Dispose();
        LightingPasses.Dispose();
        _reflectionPass.Dispose();
        _scatterAcrossPass.Dispose();
        _scatterDownPass.Dispose();
    }

    /// <summary>
    /// What the lighting reads besides the targets: the material table, the environment, the reflection probes, the
    /// light probes' atlases, the sun's shadow maps and the planar reflection's picture.
    /// </summary>
    public sealed record Sources(
        ResourceTable Resources, EnvironmentMap Environment, ReflectionProbes ReflectionProbes, ProbeVolume ProbeVolume,
        ShadowPass Shadows, PlanarStage Planar);
}
