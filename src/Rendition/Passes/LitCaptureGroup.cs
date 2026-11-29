using Silk.NET.Vulkan;
using Rendition.Gpu;
using Rendition.Gpu.Vulkan;

namespace Rendition.Passes;

/// <summary>
/// The textures a capture that lights what it draws reads in its group 2: the light probes' atlases, a sun shadow map
/// read through a compare sampler, and, when the capture has a soft light, the environment's irradiance.
/// </summary>
internal readonly record struct LitCaptureTextures(ViewId Irradiance, ViewId Depth, ViewId SunShadow, ViewId Environment = default);

/// <summary>
/// The group 2 of a capture that lights what it draws, as <see cref="ProbeCapturePass"/>,
/// <see cref="ReflectionCapturePass"/> and the planar reflection do, made through the GPU layer. probes.glsl reads the
/// light probes' atlases at bindings 11 and 12, each shader names its own sun shadow map at 14, and the environment's
/// irradiance is at 15.
/// </summary>
internal sealed class LitCaptureGroup : IDisposable
{
    private readonly VulkanGpu _gpu;
    private readonly (SamplerId Linear, SamplerId Shadow) _samplers;
    private readonly (string SunShadow, bool Environment) _names;
    private readonly ImageGroup _group;

    /// <summary>
    /// Lays the group out with the sun shadow map named <paramref name="sunShadow"/> as the shader names it, and with
    /// the environment's irradiance when <paramref name="environment"/> is true. The atlases and the irradiance are read
    /// through <paramref name="samplers"/>' linear one, the sun shadow map through its compare one.
    /// </summary>
    public LitCaptureGroup(VulkanGpu gpu, (SamplerId Linear, SamplerId Shadow) samplers, string sunShadow, bool environment)
    {
        _gpu = gpu;
        _samplers = samplers;
        _names = (sunShadow, environment);
        GroupEntry[] entries =
        [
            new("probeIrradianceAtlas", 11, ResourceKind.ImageWithSampler, ShaderStages.Fragment),
            new("probeDepthAtlas", 12, ResourceKind.ImageWithSampler, ShaderStages.Fragment),
            new(sunShadow, 14, ResourceKind.ImageWithSampler, ShaderStages.Fragment),
        ];
        Layout = gpu.CreateGroupLayout(environment
            ? [.. entries, new("irradianceTexture", 15, ResourceKind.ImageWithSampler, ShaderStages.Fragment)]
            : entries);
        _group = new ImageGroup(gpu, samplers.Linear);
    }

    /// <summary>How the group is laid out.</summary>
    public GroupLayoutId Layout { get; }

    /// <summary>The layout's set layout, for the capture's raw pipeline layout.</summary>
    public DescriptorSetLayout SetLayout => _gpu.Bridge.SetLayoutOf(Layout);

    /// <summary>The group to bind, or 0 before the first <see cref="Write"/>.</summary>
    public BindGroupId Id => _group.Id;

    /// <summary>
    /// Makes the group again over <paramref name="textures"/>, while the GPU is idle. The atlases rest in
    /// <see cref="ImageLayout.General"/>, as the probes' compute passes leave them.
    /// </summary>
    public void Write(in LitCaptureTextures textures)
    {
        GroupImage[] images =
        [
            new("probeIrradianceAtlas", textures.Irradiance, Use: GroupImageUse.Stored),
            new("probeDepthAtlas", textures.Depth, Use: GroupImageUse.Stored),
            new(_names.SunShadow, textures.SunShadow, _samplers.Shadow),
        ];
        _group.Make(Layout, _names.Environment ? [.. images, new("irradianceTexture", textures.Environment)] : images);
    }

    public void Dispose()
    {
        _group.Dispose();
        _gpu.Destroy(Layout);
    }
}
