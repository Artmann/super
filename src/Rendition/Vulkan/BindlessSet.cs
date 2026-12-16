using Rendition.Gpu;
using Rendition.Gpu.Vulkan;
using Silk.NET.Vulkan;

namespace Rendition.Vulkan;

/// <summary>
/// The Vulkan descriptor set behind the <see cref="ResourceTable"/>, which shaders index directly: binding 0 holds the
/// textures, binding 1 the materials' buffer and binding 2 the texture arrays. The table writes a slot here each time
/// one is taken or freed.
/// </summary>
internal sealed unsafe class BindlessSet : IMaterialTable
{
    /// <summary>
    /// Fragment shaders draw with the set, a surface shader's vertex part reads its material, and compute shaders that
    /// trace rays read it for what they hit.
    /// </summary>
    private const ShaderStageFlags Stages =
        ShaderStageFlags.VertexBit | ShaderStageFlags.FragmentBit | ShaderStageFlags.ComputeBit;

    private readonly (VulkanContext Context, VulkanGpu Gpu) _device;

    // Trilinear, anisotropic samplers: one that repeats past the edges, and one that clamps to them for masks, which
    // are atlases of islands: at the texture's edge an island must not pick up the far side.
    private readonly (Sampler Repeat, Sampler Clamp) _samplers;
    private readonly (Sampler Repeat, Sampler Clamp) _nearest;
    private readonly DescriptorPool _pool;

    public readonly DescriptorSetLayout Layout;
    public readonly DescriptorSet Set;

    public BindlessSet(VulkanGpu gpu)
    {
        var context = gpu.Bridge.Context;
        _device = (context, gpu);
        var properties11 = new PhysicalDeviceVulkan11Properties { SType = StructureType.PhysicalDeviceVulkan11Properties };
        var properties2 = new PhysicalDeviceProperties2 { SType = StructureType.PhysicalDeviceProperties2, PNext = &properties11 };
        context.Api.GetPhysicalDeviceProperties2(context.PhysicalDevice, &properties2);
        MaxTextures = ResourceTable.TexturesFor(properties11.MaxPerSetDescriptors);
        _samplers = CreateSamplers(context, properties2.Properties.Limits.MaxSamplerAnisotropy);
        _nearest = CreateSamplers(context, 0f);
        Layout = CreateLayout(context, MaxTextures);
        _pool = context.CreateDescriptorPool(
            DescriptorPoolCreateFlags.UpdateAfterBindBit,
            1,
            new DescriptorPoolSize(DescriptorType.CombinedImageSampler, MaxTextures + ResourceTable.MaxTextureArrays),
            new DescriptorPoolSize(DescriptorType.StorageBuffer, 1));
        Set = context.AllocateSet(_pool, Layout);
        Group = (gpu.Bridge.Adopt(Layout), gpu.Bridge.Adopt(Set));
    }

    /// <summary>How many textures binding 0 holds on this GPU. See <see cref="ResourceTable.TexturesFor"/>.</summary>
    public uint MaxTextures { get; }

    /// <summary>The set's layout and the set as the GPU layer's ids.</summary>
    public (GroupLayoutId Layout, BindGroupId Group) Group { get; }

    /// <summary>
    /// Points slot <paramref name="slot"/> of a texture binding at a texture's image, with the sampler its kind picks. A
    /// texture made to be read nearest stays nearest when clamped, through a nearest sampler that clamps.
    /// </summary>
    public void WriteTexture(uint binding, int slot, GpuTexture texture, SamplerKind sampler)
    {
        bool nearest = sampler == SamplerKind.Nearest || texture.Filter == TextureFilter.Nearest;
        var samplers = nearest ? _nearest : _samplers;
        var imageInfo = new DescriptorImageInfo(
            sampler == SamplerKind.Clamp ? samplers.Clamp : samplers.Repeat, _device.Gpu.Bridge.HandleOf(texture.WholeView),
            ImageLayout.ShaderReadOnlyOptimal);
        var write = Descriptors.ImageWrite(Set, binding, DescriptorType.CombinedImageSampler, &imageInfo);
        write.DstArrayElement = (uint)slot;
        _device.Context.Api.UpdateDescriptorSets(_device.Context.Device, 1, &write, 0, null);
    }

    /// <summary>Points binding 1 at the materials' buffer.</summary>
    public void WriteMaterials(BufferId buffer)
    {
        var bufferInfo = new DescriptorBufferInfo(_device.Gpu.Bridge.BufferOf(buffer).Handle, 0, MaterialTable.BufferSize);
        var write = Descriptors.BufferWrite(Set, 1, &bufferInfo);
        _device.Context.Api.UpdateDescriptorSets(_device.Context.Device, 1, &write, 0, null);
    }

    public void Dispose()
    {
        var (context, _) = _device;
        context.Api.DestroyDescriptorPool(context.Device, _pool, null);
        context.Api.DestroyDescriptorSetLayout(context.Device, Layout, null);
        context.Api.DestroySampler(context.Device, _samplers.Repeat, null);
        context.Api.DestroySampler(context.Device, _samplers.Clamp, null);
        context.Api.DestroySampler(context.Device, _nearest.Repeat, null);
        context.Api.DestroySampler(context.Device, _nearest.Clamp, null);
    }

    // Trilinear, anisotropic samplers: one that repeats past the edges, and one that clamps to them.
    private static (Sampler Repeat, Sampler Clamp) CreateSamplers(VulkanContext context, float maxAnisotropy)
    {
        bool nearest = maxAnisotropy == 0f;
        var samplerInfo = new SamplerCreateInfo
        {
            SType = StructureType.SamplerCreateInfo,
            MagFilter = nearest ? Filter.Nearest : Filter.Linear,
            MinFilter = nearest ? Filter.Nearest : Filter.Linear,
            MipmapMode = nearest ? SamplerMipmapMode.Nearest : SamplerMipmapMode.Linear,
            AddressModeU = SamplerAddressMode.Repeat,
            AddressModeV = SamplerAddressMode.Repeat,
            AddressModeW = SamplerAddressMode.Repeat,
            AnisotropyEnable = !nearest,
            MaxAnisotropy = nearest ? 1f : Math.Min(16f, maxAnisotropy),
            MaxLod = nearest ? 0f : Vk.LodClampNone,
        };
        context.Api.CreateSampler(context.Device, &samplerInfo, null, out var repeat).Check();
        samplerInfo.AddressModeU = SamplerAddressMode.ClampToEdge;
        samplerInfo.AddressModeV = SamplerAddressMode.ClampToEdge;
        samplerInfo.AddressModeW = SamplerAddressMode.ClampToEdge;
        context.Api.CreateSampler(context.Device, &samplerInfo, null, out var clamp).Check();
        return (repeat, clamp);
    }

    // The set's layout: the textures, the materials' buffer and the texture arrays.
    private static DescriptorSetLayout CreateLayout(VulkanContext context, uint maxTextures)
    {
        var bindings = stackalloc DescriptorSetLayoutBinding[]
        {
            new(0, DescriptorType.CombinedImageSampler, maxTextures, Stages),
            new(1, DescriptorType.StorageBuffer, 1, Stages),
            new(2, DescriptorType.CombinedImageSampler, ResourceTable.MaxTextureArrays, Stages),
        };

        // Most of the texture arrays stay empty, which Vulkan only allows when told so, and
        // slots no frame in flight uses may be written while the set is bound. Update-after-bind
        // lets the table count against the limits for such sets, which every GPU sets far higher:
        // MoltenVK allows 16 samplers in an ordinary set, and half a million in one of these.
        const DescriptorBindingFlags sparse =
            DescriptorBindingFlags.PartiallyBoundBit | DescriptorBindingFlags.UpdateUnusedWhilePendingBit
            | DescriptorBindingFlags.UpdateAfterBindBit;
        var bindingFlags = stackalloc DescriptorBindingFlags[] { sparse, 0, sparse };
        var flagsInfo = new DescriptorSetLayoutBindingFlagsCreateInfo
        {
            SType = StructureType.DescriptorSetLayoutBindingFlagsCreateInfo,
            BindingCount = 3,
            PBindingFlags = bindingFlags,
        };
        var layoutInfo = new DescriptorSetLayoutCreateInfo
        {
            SType = StructureType.DescriptorSetLayoutCreateInfo,
            PNext = &flagsInfo,
            Flags = DescriptorSetLayoutCreateFlags.UpdateAfterBindPoolBit,
            BindingCount = 3,
            PBindings = bindings,
        };
        context.Api.CreateDescriptorSetLayout(context.Device, &layoutInfo, null, out var layout).Check();
        return layout;
    }
}
