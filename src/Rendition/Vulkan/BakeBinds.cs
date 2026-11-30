using Rendition.Gpu;

namespace Rendition.Vulkan;

/// <summary>
/// The loaded space bake's textures by the names the shaders give them, for a device with no material table, which can't
/// read them from the table's slots: its lightmap pages as layers of two arrays, one of the half-float pages and one of
/// the byte pages, and its light probes' irradiance and depth atlases. Each is the table's white default until a bake
/// shows its own. A group that holds them is made again once <see cref="Version"/> moves on.
/// </summary>
internal sealed class BakeBinds(GpuDevice gpu, ResourceTable resources)
{
    private (int Half, int Bytes) _pages = (-1, -1);
    private (int Irradiance, int Depth) _atlases = (-1, -1);

    /// <summary>Moves on every time what is shown changes.</summary>
    public int Version { get; private set; }

    /// <summary>
    /// Whether <paramref name="held"/>, a group that holds some of the bake's textures, was made before what is shown last
    /// changed, or not made yet. Then it is let go and marked made now, and the caller makes it again into its Group.
    /// </summary>
    public bool Outdated(ref (BindGroupId Group, int Version) held)
    {
        if (held.Group.Value != 0 && held.Version == Version)
        {
            return false;
        }

        if (held.Group.Value != 0)
        {
            gpu.Destroy(held.Group);
        }

        held = (default, Version);
        return true;
    }

    /// <summary>Shows a bake's lightmap pages, the arrays at those slots of the table's texture arrays.</summary>
    public void ShowPages(TextureArrayHandle half, TextureArrayHandle bytes)
    {
        _pages = (half.Index, bytes.Index);
        Version++;
    }

    /// <summary>Shows a bake's probe atlases, the textures at those slots of the table.</summary>
    public void ShowAtlases(int irradiance, int depth)
    {
        _atlases = (irradiance, depth);
        Version++;
    }

    /// <summary>Goes back to white for all four, as when no bake is loaded.</summary>
    public void Clear()
    {
        _pages = (-1, -1);
        _atlases = (-1, -1);
        Version++;
    }

    /// <summary>The two page arrays, as gbuffer.frag names them, read through the shader's own sampler.</summary>
    public Bind[] Pages() =>
    [
        Bind.Image("lightmapHalfPages", ArrayView(_pages.Half), default),
        Bind.Image("lightmapBytePages", ArrayView(_pages.Bytes), default),
    ];

    /// <summary>The two probe atlases, as soft_light.glsl names them, through <paramref name="sampler"/>.</summary>
    public Bind[] Atlases(SamplerId sampler) =>
    [
        Bind.Image("bakedIrradianceAtlas", TextureView(_atlases.Irradiance), sampler),
        Bind.Image("bakedDepthAtlas", TextureView(_atlases.Depth), sampler),
    ];

    private ViewId ArrayView(int slot) =>
        resources.TextureArrays.TextureAt(slot >= 0 ? slot : resources.Defaults.WhiteArray.Index).WholeView;

    private ViewId TextureView(int slot) =>
        resources.Textures.TextureAt(slot >= 0 ? slot : resources.Defaults.White.Index).WholeView;
}
