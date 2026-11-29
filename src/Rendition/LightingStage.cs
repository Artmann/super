using Rendition.Gpu;
using Rendition.Gpu.Vulkan;
using Rendition.Passes;
using Rendition.Vulkan;
using Silk.NET.Vulkan;
using static Rendition.PassStages;

namespace Rendition;

/// <summary>
/// Lights the G-buffer: the screen-space reflections the lighting reads, the lighting pass itself, and the spread of
/// skin and wax across the screen and down it, drawn through the GPU layer.
/// </summary>
internal sealed unsafe class LightingStage : IDisposable
{
    private readonly VulkanContext _context;
    private readonly VulkanGpu _gpu;
    private readonly DescriptorKit _kit;
    private readonly LightingStage.Sources _sources;
    private readonly FullscreenPass _reflectionPass;
    private readonly FullscreenPass _lightingPass;
    private readonly FullscreenPass _scatterAcrossPass;
    private readonly FullscreenPass _scatterDownPass;
    private readonly CommandList _commands = new();

    // The reflections' images, and the spread's: across from the lit scatter, then down from the blurred one.
    private readonly (ImageGroup Reflection, ImageGroup Across, ImageGroup Down, SamplerId Linear) _inputs;

    // The lighting pass's textures, which the probe debug view's spheres read too.
    private readonly ImageGroup _lighting;

    /// <summary>
    /// The lighting pass is lent the lighting set's layout, which the probe debug view's spheres read too, and the
    /// material table's. The reflections and the spread lay out their own images from their shaders.
    /// </summary>
    public LightingStage((VulkanContext Context, VulkanGpu Gpu) device, DescriptorKit kit, Sources sources)
    {
        var (context, gpu) = device;
        _context = context;
        _gpu = gpu;
        _kit = kit;
        _sources = sources;
        var nearest = gpu.CreateSampler(new SamplerDescription(SamplerFilter.Nearest));
        _lighting = new ImageGroup(gpu, kit.Nearest);
        _inputs = (new ImageGroup(gpu, nearest), new ImageGroup(gpu, nearest), new ImageGroup(gpu, nearest),
            gpu.CreateSampler(new SamplerDescription(SamplerFilter.Linear)));

        var hdr = VulkanFormats.ToGpu(GBuffer.HdrFormat);
        var materials = gpu.Bridge.Adopt(sources.Resources.Layout);
        _reflectionPass = new FullscreenPass(gpu, "reflections.frag", [hdr], layouts: [kit.FrameGroup, default]);
        _lightingPass = new FullscreenPass(gpu, "lighting.frag", [hdr, hdr], layouts: [kit.FrameGroup, kit.LightingGroup, materials]);
        _scatterAcrossPass = new FullscreenPass(gpu, "sss_blur.frag", [hdr], layouts: [kit.FrameGroup, default, materials]);
        _scatterDownPass = new FullscreenPass(gpu, "sss_blur.frag", [hdr], blend: true, layouts: [kit.FrameGroup, default, materials]);
    }

    /// <summary>The lighting pass's group, which the probe debug view's spheres read too. 0 before the first <see cref="WriteSets"/>.</summary>
    public BindGroupId LightingGroup => _lighting.Id;

    /// <summary>
    /// Traces the screen-space reflections from the G-buffer just drawn and last frame's picture, for the lighting to
    /// read: one ray a pixel, or one for each block of four at <see cref="ReflectionResolution.Half"/>. Left out when
    /// nothing would be traced: with reflections or specular off, or with no last frame. The lighting reads no
    /// reflection then, but it still binds the target.
    /// </summary>
    public void RecordReflections(CommandBuffer cmd, GBuffer targets, DescriptorSet frameSet, RenderEffects off, GpuTimer timer)
    {
        if (!targets.Picture.HistoryReady || (off & (RenderEffects.Reflections | RenderEffects.Specular)) != 0)
        {
            _context.Api.Transition(cmd, new ImageTransition(targets.Traced.Image, ImageAspectFlags.ColorBit,
                ImageLayout.Undefined, ImageLayout.ShaderReadOnlyOptimal), (SampledStage, SampledAccess), (SampledStage, SampledAccess));
            timer.Mark(cmd);
            return;
        }

        int scale = targets.Reflections == ReflectionResolution.Full ? 1 : 2;
        _commands.Reset();
        _reflectionPass.Record(_commands, [new ColorTarget(targets.Traced.Id, LoadOp.DontCare, default)],
            [_gpu.Bridge.Adopt(frameSet), _inputs.Reflection.Id], new ReadOnlySpan<byte>(&scale, sizeof(int)));
        _gpu.Bridge.Play(_commands, cmd);
        timer.Mark(cmd);
    }

    /// <summary>
    /// Lights the G-buffer into Hdr, and spreads the diffuse light of skin and wax across the screen, then down it and
    /// onto the lit image. Nothing to spread when no material scatters, or while subsurface is off. Leaves Hdr ready to
    /// sample, as the layer leaves every target.
    /// </summary>
    public void RecordLighting(CommandBuffer cmd, GBuffer targets, DescriptorSet frameSet, RenderEffects off, GpuTimer timer)
    {
        var resources = _sources.Resources;
        var frame = _gpu.Bridge.Adopt(frameSet);
        var materials = _gpu.Bridge.Adopt(resources.Set);
        _commands.Reset();
        _lightingPass.Record(_commands, [new ColorTarget(targets.Hdr.Id, LoadOp.DontCare, default), new ColorTarget(targets.Scatter.Id, LoadOp.DontCare, default)],
            [frame, _lighting.Id, materials], []);
        _gpu.Bridge.Play(_commands, cmd);
        timer.Mark(cmd);

        if (resources.Materials.AnySubsurface && !off.HasFlag(RenderEffects.Subsurface))
        {
            var across = BlurConstants.Across;
            var down = BlurConstants.Down;
            _commands.Reset();
            _scatterAcrossPass.Record(_commands, [new ColorTarget(targets.ScatterBlurred.Id, LoadOp.DontCare, default)], [frame, _inputs.Across.Id, materials],
                new ReadOnlySpan<byte>(&across, (int)BlurConstants.Size));
            _scatterDownPass.Record(_commands, [new ColorTarget(targets.Hdr.Id, LoadOp.Load, default)], [frame, _inputs.Down.Id, materials],
                new ReadOnlySpan<byte>(&down, (int)BlurConstants.Size));
            _gpu.Bridge.Play(_commands, cmd);
        }

        timer.Mark(cmd);
    }

    /// <summary>
    /// Points the lighting pass, the screen reflections and the spread of skin and wax at the targets. Makes the bind
    /// groups again, so it must only be called while the GPU is idle.
    /// </summary>
    public void WriteSets(GBuffer targets, ViewId shadowDepth)
    {
        WriteLightingGroup(targets, shadowDepth);
        _inputs.Reflection.Make(_reflectionPass.Pipeline, 1,
        [
            ("depthTexture", targets.Depth.Id),
            ("normalRoughnessAoTexture", targets.Normal.Id),
            ("emissiveClearcoatTexture", targets.Emissive.Id),
            new GroupImage("historyTexture", targets.Picture.History.Id, _inputs.Linear),
        ]);
        _inputs.Across.Make(_scatterAcrossPass.Pipeline, 1, [("scatterTexture", targets.Scatter.Id), ("depthTexture", targets.Depth.Id)]);
        _inputs.Down.Make(_scatterDownPass.Pipeline, 1, [("scatterTexture", targets.ScatterBlurred.Id), ("depthTexture", targets.Depth.Id)]);
    }

    // Every texture but the history, the shadow comparison, the probe atlases and the planar picture reads its nearest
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
            new GroupImage("historyTexture", targets.Picture.History.Id, _kit.Linear),
            new GroupImage("probeTexture", _sources.ReflectionProbes.Cubes.View, mip),
            new GroupImage("probeIrradianceTexture", volume.IrradianceView, _kit.Linear, GroupImageUse.Stored),
            new GroupImage("probeDepthTexture", volume.DepthView, _kit.Linear, GroupImageUse.Stored),
            ("bakedTexture", targets.Baked.Id),
            ("shadowMaskTexture", targets.Mask.Id),
            ("tracedTexture", targets.Traced.Id),
            ("bounceTexture", targets.Occlusion.BounceBlurred.Id),
            new GroupImage("backgroundTexture", environment.Background, mip),
            new GroupImage("planarTexture", _sources.Planar.Id, mip),
        ]);
    }

    public void Dispose()
    {
        _lighting.Dispose();
        _inputs.Reflection.Dispose();
        _inputs.Across.Dispose();
        _inputs.Down.Dispose();
        _lightingPass.Dispose();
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
