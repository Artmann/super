using Rendition.Vulkan;

namespace Rendition.Gpu;

/// <summary>
/// The backend's table of every texture, which the scene's shaders index by slot, behind the renderer's
/// <see cref="Rendition.Vulkan.ResourceTable"/>. Its group holds the textures at binding 0, the materials' buffer at
/// binding 1 and the texture arrays at binding 2. A backend has one when <see cref="GpuAbilities.MaterialTable"/> is
/// true: Vulkan's is a <see cref="BindlessSet"/>, and a device made outside Vulkan gives its own through
/// <see cref="GpuStart.CreateMaterialTable"/>.
/// </summary>
internal interface IMaterialTable : IDisposable
{
    /// <summary>How many textures binding 0 holds on this GPU.</summary>
    uint MaxTextures { get; }

    /// <summary>
    /// The table's layout and group, for pipelines that lend the layout and draws that bind the group. Read it after
    /// <see cref="WriteMaterials"/>, since a backend may only make the group once it has the buffer.
    /// </summary>
    (GroupLayoutId Layout, BindGroupId Group) Group { get; }

    /// <summary>
    /// Points slot <paramref name="slot"/> of a texture binding, 0 for the textures or 2 for the arrays, at a texture,
    /// read the way <paramref name="sampler"/> says. Only write a slot no frame in flight reads.
    /// </summary>
    void WriteTexture(uint binding, int slot, GpuTexture texture, SamplerKind sampler);

    /// <summary>Points binding 1 at the materials' buffer, once, before the group is first used.</summary>
    void WriteMaterials(BufferId buffer);
}

/// <summary>How a table slot's texture is read: which of the table's few samplers it goes through.</summary>
internal enum SamplerKind
{
    /// <summary>Trilinear and anisotropic, repeating past the edges.</summary>
    Repeat,

    /// <summary>Trilinear and anisotropic, clamped to the edges, for atlases whose islands must not pick up the far side.</summary>
    Clamp,

    /// <summary>The nearest texel of the top mip, repeating, for pixel art.</summary>
    Nearest,
}

/// <summary>The sampler kind for a texture.</summary>
internal static class SamplerKinds
{
    /// <summary>
    /// Clamped when <paramref name="clampEdges"/> says so, else nearest for a texture made to be read that way, else
    /// repeating. Vulkan keeps a nearest texture nearest when it is clamped too.
    /// </summary>
    public static SamplerKind For(GpuTexture texture, bool clampEdges) =>
        clampEdges ? SamplerKind.Clamp : texture.Filter == TextureFilter.Nearest ? SamplerKind.Nearest : SamplerKind.Repeat;
}
