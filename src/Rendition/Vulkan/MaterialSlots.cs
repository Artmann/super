namespace Rendition.Vulkan;

/// <summary>
/// The texture and texture array slots each material of a <see cref="MaterialTable"/> names, how many times each
/// material has been written, so what was made from a material can tell when to make it again, and what it was last
/// written with, so another can be made like it.
/// </summary>
internal sealed class MaterialSlots
{
    /// <summary>
    /// Texture slots a material can name: base colour, normal, surface, emissive, height,
    /// detail colour, detail normal, mask, occlusion and toon ramp, then the four shader textures.
    /// </summary>
    public const int TexturesPerMaterial = OwnTextures + ShaderTextures.Length;

    /// <summary>How many of a material's texture slots come before its shader textures.</summary>
    private const int OwnTextures = 10;

    private readonly int[] _textures = new int[MaterialTable.MaxMaterials * TexturesPerMaterial];
    private readonly int[] _arrays = new int[MaterialTable.MaxMaterials * ShaderArrays.Length];
    private readonly int[] _writes = new int[MaterialTable.MaxMaterials];
    private readonly Material[] _materials = new Material[MaterialTable.MaxMaterials];

    /// <summary>The texture slots a material names, or -1 where it uses a built-in one.</summary>
    public ReadOnlySpan<int> TexturesOf(MaterialHandle material) =>
        _textures.AsSpan(material.Index * TexturesPerMaterial, TexturesPerMaterial);

    /// <summary>The texture array slots a material's shader reads, or -1 where it uses the white array.</summary>
    public ReadOnlySpan<int> ArraysOf(MaterialHandle material) =>
        _arrays.AsSpan(material.Index * ShaderArrays.Length, ShaderArrays.Length);

    /// <summary>How many times a material's slot has been written, by adding or changing it.</summary>
    public int WritesOf(MaterialHandle material) => _writes[material.Index];

    /// <summary>What a material's slot was last written with.</summary>
    public Material MaterialOf(MaterialHandle material) => _materials[material.Index];

    /// <summary>Keeps the slots <paramref name="material"/> names, written into slot <paramref name="index"/>.</summary>
    public void Write(int index, in Material material)
    {
        var owned = _textures.AsSpan(index * TexturesPerMaterial, TexturesPerMaterial);
        owned[0] = material.Textures.BaseColor?.Index ?? -1;
        owned[1] = material.Textures.Normal?.Index ?? -1;
        owned[2] = material.Textures.Surface?.Index ?? -1;
        owned[3] = material.Textures.Emissive?.Index ?? -1;
        owned[4] = material.Height.Texture?.Index ?? -1;
        owned[5] = material.Detail.Color?.Index ?? -1;
        owned[6] = material.Detail.Normal?.Index ?? -1;
        owned[7] = material.Weathering.Mask?.Index ?? -1;
        owned[8] = material.Textures.Occlusion?.Index ?? -1;
        owned[9] = material.Toon?.Ramp?.Index ?? -1;
        for (int i = 0; i < ShaderTextures.Length; i++)
        {
            owned[OwnTextures + i] = material.Custom.Textures[i]?.Index ?? -1;
        }

        for (int i = 0; i < ShaderArrays.Length; i++)
        {
            _arrays[index * ShaderArrays.Length + i] = material.Custom.Arrays[i]?.Index ?? -1;
        }

        _materials[index] = material;
        _writes[index]++;
    }
}
