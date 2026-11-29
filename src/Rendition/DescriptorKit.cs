using Rendition.Gpu;
using Rendition.Gpu.Vulkan;
using Rendition.Vulkan;
using Silk.NET.Vulkan;

namespace Rendition;

/// <summary>
/// The samplers, group layouts and descriptor pools the renderer's own passes share: the frame's group, the lighting
/// pass's group, and the group of one texture the fullscreen passes read. The samplers and layouts are the GPU
/// layer's; the raw handles stay for the passes that still write their sets themselves.
/// </summary>
internal sealed class DescriptorKit : IDisposable
{
    private readonly VulkanContext _context;
    private readonly VulkanGpu _gpu;
    private readonly DescriptorPool _pool;
    private readonly DescriptorPool _lightingPool;

    public DescriptorKit(VulkanContext context, VulkanGpu gpu)
    {
        _context = context;
        _gpu = gpu;
        Nearest = gpu.CreateSampler(new SamplerDescription(SamplerFilter.Nearest));
        Linear = gpu.CreateSampler(new SamplerDescription(SamplerFilter.Linear));

        // Frosted glass reads the blurrier mips of the scene copy.
        Mip = gpu.CreateSampler(new SamplerDescription(SamplerFilter.Linear, Mipmapped: true));

        // Reversed-Z: a point is lit when it is at least as near the light as the map says.
        Shadow = gpu.CreateSampler(new SamplerDescription(SamplerFilter.Linear, Compare: true));

        FrameGroup = gpu.CreateGroupLayout(KitEntries.Frame);
        // With the frame group's five, the lighting pass samples 24 textures, so the layer makes this one to be
        // updated after binding.
        LightingGroup = gpu.CreateGroupLayout(KitEntries.Textures(KitEntries.LightingTextures));
        OneTextureGroup = gpu.CreateGroupLayout(KitEntries.Textures(["sourceTexture"]));

        _pool = context.CreateDescriptorPool(
            FrameRing.Count + 13,
            new DescriptorPoolSize(DescriptorType.UniformBuffer, FrameRing.Count),
            new DescriptorPoolSize(DescriptorType.StorageBuffer, 10 * FrameRing.Count),
            new DescriptorPoolSize(DescriptorType.CombinedImageSampler, 43 + 5 * FrameRing.Count));
        _lightingPool = context.CreateDescriptorPool(
            DescriptorPoolCreateFlags.UpdateAfterBindBit, 1, new DescriptorPoolSize(DescriptorType.CombinedImageSampler, (uint)KitEntries.LightingTextures.Length));
    }

    /// <summary>Reads the nearest texel, clamped at the edges.</summary>
    public SamplerId Nearest { get; }

    /// <summary>Blends the nearest four texels, clamped at the edges.</summary>
    public SamplerId Linear { get; }

    /// <summary>Blends texels and mips, for the blurrier mips of the scene copy.</summary>
    public SamplerId Mip { get; }

    /// <summary>Compares depth for the shadow maps, reversed-Z.</summary>
    public SamplerId Shadow { get; }

    /// <summary>The raw handle of a layer view, for the sets still written outside the layer.</summary>
    public ImageView Raw(ViewId view) => _gpu.Bridge.HandleOf(view);

    /// <summary>The raw handle of a layer sampler, for the sets still written outside the layer.</summary>
    public Sampler Raw(SamplerId sampler) => _gpu.Bridge.HandleOf(sampler);

    /// <summary>The frame's group, as <see cref="KitEntries.Frame"/> lays it out.</summary>
    public GroupLayoutId FrameGroup { get; }

    /// <summary>The lighting pass's 19 textures, which can be updated while bound.</summary>
    public GroupLayoutId LightingGroup { get; }

    /// <summary>One fragment texture, <c>sourceTexture</c>, at binding 0.</summary>
    public GroupLayoutId OneTextureGroup { get; }

    /// <summary>The frame group's set layout, for sets and pipelines made outside the layer.</summary>
    public DescriptorSetLayout FrameSetLayout => _gpu.Bridge.SetLayoutOf(FrameGroup);

    /// <summary>The lighting group's set layout.</summary>
    public DescriptorSetLayout LightingSetLayout => _gpu.Bridge.SetLayoutOf(LightingGroup);

    /// <summary>The one-texture group's set layout.</summary>
    public DescriptorSetLayout OneTextureLayout => _gpu.Bridge.SetLayoutOf(OneTextureGroup);

    /// <summary>A set from the shared pool.</summary>
    public DescriptorSet NewSet(DescriptorSetLayout layout) => _context.AllocateSet(_pool, layout);

    /// <summary>The lighting pass's set, from its own pool, which allows updates after binding.</summary>
    public DescriptorSet NewLightingSet() => _context.AllocateSet(_lightingPool, LightingSetLayout);

    /// <summary>Destroys the pools and the group layouts, before the device goes; the samplers are the device's.</summary>
    public unsafe void Dispose()
    {
        _context.Api.DestroyDescriptorPool(_context.Device, _pool, null);
        _context.Api.DestroyDescriptorPool(_context.Device, _lightingPool, null);
        _gpu.Destroy(OneTextureGroup);
        _gpu.Destroy(LightingGroup);
        _gpu.Destroy(FrameGroup);
    }
}

/// <summary>The entries of the groups <see cref="DescriptorKit"/> lays out, by name, binding and stage.</summary>
internal static class KitEntries
{
    private const ShaderStages EveryStage = ShaderStages.Vertex | ShaderStages.Fragment | ShaderStages.Compute;

    // The lighting pass's textures, one to a binding from 0, as lighting.frag and LightingStage.WriteLightingSet
    // have them. History and the probe irradiance and depth are bound but not read by name there.
    public static readonly string[] LightingTextures =
    [
        "baseColorMetallicTexture", "normalRoughnessAoTexture", "depthTexture", "shadowDepthTexture", "shadowCompareTexture",
        "reflectionTexture", "irradianceTexture", "emissiveClearcoatTexture", "ambientOcclusionTexture", "historyTexture",
        "probeTexture", "probeIrradianceTexture", "probeDepthTexture", "bakedTexture", "shadowMaskTexture", "tracedTexture",
        "bounceTexture", "backgroundTexture", "planarTexture",
    ];

    // Fragment-shader textures, one to a binding from 0.
    public static GroupEntry[] Textures(string[] names) =>
        [.. names.Select((name, binding) => new GroupEntry(name, binding, ResourceKind.ImageWithSampler, ShaderStages.Fragment))];

    /// <summary>
    /// The frame group. The frame uniforms are at binding 0, the skin matrices at binding 1 and each copy's model
    /// matrix at binding 2, as Shaders/common.glsl, skinning.glsl and instances.glsl read them. Bindings 3 to 5 hold
    /// the point and spot lights, their shadow tiles and the cluster lists, and 6 and 7 the shadow atlas, as
    /// Shaders/light_data.glsl and local_shadows.glsl read them, 8 the volumetric fog's summed volume, as
    /// volumetric.glsl reads it, 9 where each copy stood last frame, as instances.glsl reads it for motion vectors, and
    /// 10 where each copy reads its baked light. 11 holds the frame's suns and placed chunks and 12 the sky projected
    /// by SkySh, as chunks.glsl reads them, to relight every copy of a chunk's bake. 13 holds the reflection probes the
    /// view sees, as light_data.glsl reads them. 14 holds the clouds' shadow map, as cloud_shadow.glsl reads it, and 15
    /// their picture, which the lighting pass lays over the sky.
    /// </summary>
    public static readonly GroupEntry[] Frame =
    [
        new("frame", 0, ResourceKind.UniformBuffer, EveryStage),
        new("skin", 1, ResourceKind.StorageBuffer, ShaderStages.Vertex),
        new("instances", 2, ResourceKind.StorageBuffer, ShaderStages.Vertex),
        new("LocalLights", 3, ResourceKind.StorageBuffer, EveryStage),
        new("ShadowTiles", 4, ResourceKind.StorageBuffer, EveryStage),
        new("Clusters", 5, ResourceKind.StorageBuffer, EveryStage),
        new("shadowAtlasCompare", 6, ResourceKind.ImageWithSampler, ShaderStages.Fragment | ShaderStages.Compute),
        new("shadowAtlasDepth", 7, ResourceKind.ImageWithSampler, ShaderStages.Fragment),
        new("volumetricFogTexture", 8, ResourceKind.ImageWithSampler, ShaderStages.Fragment),
        new("previousInstances", 9, ResourceKind.StorageBuffer, ShaderStages.Vertex),
        new("lightmapRects", 10, ResourceKind.StorageBuffer, ShaderStages.Vertex),
        new("chunkData", 11, ResourceKind.StorageBuffer, ShaderStages.Vertex | ShaderStages.Fragment),
        new("skySh", 12, ResourceKind.StorageBuffer, ShaderStages.Vertex | ShaderStages.Fragment),
        new("ReflectionProbes", 13, ResourceKind.StorageBuffer, EveryStage),
        new("cloudShadowTexture", 14, ResourceKind.ImageWithSampler, ShaderStages.Fragment | ShaderStages.Compute),
        new("cloudPictureTexture", 15, ResourceKind.ImageWithSampler, ShaderStages.Fragment),
    ];
}
