using Rendition.Gpu;
using Rendition.Vulkan;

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
/// irradiance is at 15. On a device with no material table, a capture with a soft light also reads the loaded bake's
/// probe atlases from this group, by name, so the group is made again whenever the loaded bake changes.
/// </summary>
internal sealed class LitCaptureGroup : IDisposable
{
    private readonly GpuDevice _gpu;
    private readonly (SamplerId Linear, SamplerId Shadow) _samplers;
    private readonly (string SunShadow, bool Environment) _names;
    private readonly BakeBinds? _baked;
    private readonly ImageGroup _group;
    private LitCaptureTextures _textures;
    private (BindGroupId Group, int Version) _made;

    /// <summary>
    /// Lays the group out with the sun shadow map named <paramref name="sunShadow"/> as the shader names it, and with
    /// the environment's irradiance when <paramref name="environment"/> is true. The atlases and the irradiance are read
    /// through <paramref name="samplers"/>' linear one, the sun shadow map through its compare one. With
    /// <paramref name="baked"/>, the group binds the loaded bake's probe atlases too; see <see cref="ResourceTable.Baked"/>.
    /// </summary>
    public LitCaptureGroup(
        GpuDevice gpu, (SamplerId Linear, SamplerId Shadow) samplers, string sunShadow, bool environment, BakeBinds? baked = null)
    {
        _gpu = gpu;
        _samplers = samplers;
        _names = (sunShadow, environment);
        _baked = baked;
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

    /// <summary>The group to bind, or 0 before the first <see cref="Write"/>.</summary>
    public BindGroupId Id
    {
        get
        {
            if (_baked is null)
            {
                return _group.Id;
            }

            if (_textures.SunShadow.Value != 0 && _baked.Outdated(ref _made))
            {
                _made.Group = _gpu.CreateBindGroup(Layout, [.. _group.Binds(Images()), .. _baked.Atlases(_samplers.Linear)]);
            }

            return _made.Group;
        }
    }

    /// <summary>
    /// Makes the group again over <paramref name="textures"/>, while the GPU is idle. The atlases rest in
    /// General, as the probes' compute passes leave them.
    /// </summary>
    public void Write(in LitCaptureTextures textures)
    {
        _textures = textures;
        if (_baked is not null)
        {
            // Made on the next Id, with the bake's atlases.
            if (_made.Group.Value != 0)
            {
                _gpu.Destroy(_made.Group);
            }

            _made = default;
            return;
        }

        _group.Make(Layout, Images());
    }

    private GroupImage[] Images()
    {
        GroupImage[] images =
        [
            new("probeIrradianceAtlas", _textures.Irradiance, Use: GroupImageUse.Stored),
            new("probeDepthAtlas", _textures.Depth, Use: GroupImageUse.Stored),
            new(_names.SunShadow, _textures.SunShadow, _samplers.Shadow),
        ];
        return _names.Environment ? [.. images, new("irradianceTexture", _textures.Environment)] : images;
    }

    public void Dispose()
    {
        if (_made.Group.Value != 0)
        {
            _gpu.Destroy(_made.Group);
        }

        _group.Dispose();
        _gpu.Destroy(Layout);
    }
}
