using Rendition.Gpu;
using Rendition.Gpu.Vulkan;

namespace Rendition.Vulkan;

/// <summary>What the volumetric fog reads besides its own volumes: the sun's shadow, the sky and the probes' atlases.</summary>
internal readonly record struct FogSources(ViewId SunShadow, ViewId Sky, ViewId ProbeIrradiance, ViewId ProbeDepth);

/// <summary>
/// The volumetric fog passes' two bind groups, one for each of the volumes the inject pass writes in turn: the sun's
/// shadow, the sky, the light probes' atlases, the history it reads, the volume it writes, the sum and the fog volumes'
/// buffer. Both are made again whole once the sources and the volumes are known, and whenever either changes, which
/// must only happen while the GPU is idle.
/// </summary>
internal sealed class FogGroups : IDisposable
{
    private readonly VulkanGpu _gpu;
    private readonly DescriptorKit _kit;
    private readonly ImageGroup[] _groups;
    private readonly BufferId[] _buffers;
    private FogSources? _sources;
    private (ViewId First, ViewId Second, ViewId Sum)? _volumes;

    /// <summary>Makes the layout, with the fog volumes' buffers, one for each group, which the caller keeps.</summary>
    public FogGroups(VulkanGpu gpu, DescriptorKit kit, BufferId[] buffers)
    {
        (_gpu, _kit, _buffers) = (gpu, kit, buffers);
        _groups = [new ImageGroup(gpu, kit.Linear), new ImageGroup(gpu, kit.Linear)];

        // As volumetric_inject.comp, volumetric_integrate.comp, fog_volumes.glsl and probes.glsl number them.
        const ShaderStages compute = ShaderStages.Compute;
        Layout = gpu.CreateGroupLayout(
        [
            new("sunShadow", 0, ResourceKind.ImageWithSampler, compute),
            new("skyTexture", 1, ResourceKind.ImageWithSampler, compute),
            new("history", 2, ResourceKind.ImageWithSampler, compute),
            new("injected", 3, ResourceKind.StorageImage, compute),
            new("integrated", 4, ResourceKind.StorageImage, compute),
            new("FogVolumeBuffer", 5, ResourceKind.StorageBuffer, compute),
            new("probeIrradianceAtlas", 11, ResourceKind.ImageWithSampler, compute),
            new("probeDepthAtlas", 12, ResourceKind.ImageWithSampler, compute),
        ]);
    }

    /// <summary>The layout both groups are made from, which the passes take as their group 1.</summary>
    public GroupLayoutId Layout { get; }

    /// <summary>The group that writes injected volume <paramref name="index"/>, or 0 until both halves are known.</summary>
    public BindGroupId this[int index] => _groups[index].Id;

    /// <summary>Points both groups at the sun's shadow cascades, the sky and the live light probes' two atlases.</summary>
    public void SetSources(FogSources sources)
    {
        _sources = sources;
        Make();
    }

    /// <summary>
    /// Points the groups at the fog's volumes: group i writes injected volume i and reads the other as history, and
    /// both write the sum.
    /// </summary>
    public void PointAt(ViewId first, ViewId second, ViewId sum)
    {
        _volumes = (first, second, sum);
        Make();
    }

    /// <summary>Lets go of the groups and the volumes they named, which are gone, until <see cref="PointAt"/> names new ones.</summary>
    public void Forget()
    {
        _volumes = null;
        _groups[0].Dispose();
        _groups[1].Dispose();
    }

    private void Make()
    {
        if (_sources is not { } sources || _volumes is not { } volumes)
        {
            return;
        }

        ViewId[] injected = [volumes.First, volumes.Second];
        for (int i = 0; i < 2; i++)
        {
            _groups[i].Make(Layout,
            [
                new GroupImage("sunShadow", sources.SunShadow, _kit.Shadow),
                new GroupImage("skyTexture", sources.Sky, _kit.Mip),
                new GroupImage("history", injected[1 - i], Use: GroupImageUse.Stored),
                new GroupImage("injected", injected[i], Use: GroupImageUse.Written),
                new GroupImage("integrated", volumes.Sum, Use: GroupImageUse.Written),
                new GroupImage("probeIrradianceAtlas", sources.ProbeIrradiance, Use: GroupImageUse.Stored),
                new GroupImage("probeDepthAtlas", sources.ProbeDepth, Use: GroupImageUse.Stored),
            ], [("FogVolumeBuffer", _buffers[i])]);
        }
    }

    public void Dispose()
    {
        _groups[0].Dispose();
        _groups[1].Dispose();
        _gpu.Destroy(Layout);
    }
}
