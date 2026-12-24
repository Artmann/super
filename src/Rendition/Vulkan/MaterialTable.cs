using Rendition.Gpu;

namespace Rendition.Vulkan;

/// <summary>What the CPU needs to know of a material to draw it, kept beside the copy the shaders read.</summary>
/// <param name="Flags">The material's flags.</param>
/// <param name="Shader">Its surface shader, 0 for the standard one.</param>
/// <param name="Cutouts">Whether its texture cuts holes in it.</param>
/// <param name="Wind">How far it sways in the wind, as a share of its strength: 0 for not at all.</param>
/// <param name="Fade">How it fades out with distance, null when it never does.</param>
/// <param name="Glows">Whether it gives light of its own: some channel of its emissive colour is above 0.</param>
/// <param name="Subsurface">Whether it scatters light under its surface.</param>
/// <param name="ShadowShape">
/// A hash of what in it shapes its shadow: its opacity, cut-off, the textures they come from and its flags, so a
/// material that only changes colour keeps the shadows it casts.
/// </param>
/// <param name="Moves">Whether its surface shader moves vertices.</param>
/// <param name="Toon">Whether it is cel shaded.</param>
/// <param name="CutsShadows">Whether its surface shader has a shadow part, which decides what of it casts a shadow.</param>
internal readonly record struct MaterialFacts(
    MaterialFlags Flags, int Shader, bool Cutouts, float Wind, DistanceFade? Fade, bool Glows, bool Subsurface, int ShadowShape,
    bool Moves, bool Toon, bool CutsShadows)
{
    /// <summary>How many times the material's place in the table has been written, so a change shows as a new number.</summary>
    public int Writes { get; init; }
}

/// <summary>The looks the lighting pass draws only for materials that have them.</summary>
[Flags]
internal enum MaterialLooks
{
    None = 0,
    Subsurface = 1,
    Toon = 2,
    Outline = 4,
}

/// <summary>
/// Every material, in a buffer the shaders index by <see cref="MaterialHandle"/>, binding 1 of the
/// <see cref="ResourceTable"/>'s set, with what the CPU needs to know of each beside it.
/// </summary>
internal sealed unsafe class MaterialTable
{
    /// <summary>
    /// How many materials there can be. A subsurface pixel keeps its material's number plus 2 in a half float, which
    /// holds whole numbers exactly up to 2048, so this stays under 2046.
    /// </summary>
    public const int MaxMaterials = 2040;

    private readonly (GpuDevice Gpu, BufferId Buffer) _target;
    private readonly MaterialDefaults _defaults;
    private readonly MaterialFacts[] _facts = new MaterialFacts[MaxMaterials];
    private readonly Stack<int> _free = [];
    private readonly bool[] _live = new bool[MaxMaterials];
    private int _count;

    /// <summary>
    /// Writes materials into <paramref name="target"/>'s buffer, of <see cref="BufferSize"/> bytes and made with
    /// <see cref="BufferUsage.CopyDestination"/>, which the caller owns, through <see cref="GpuDevice.WriteBuffer"/>,
    /// with <paramref name="defaults"/> where a material has no texture of its own.
    /// </summary>
    public MaterialTable((GpuDevice Gpu, BufferId Buffer) target, in MaterialDefaults defaults)
    {
        _target = target;
        _defaults = defaults;
        SwayOf = material => _facts[material.Index].Wind;
        FadeOf = material => _facts[material.Index].Fade;
    }

    /// <summary>The bytes every material takes on the GPU.</summary>
    public static ulong BufferSize => (ulong)(MaxMaterials * sizeof(GpuMaterial));

    /// <summary>What the CPU knows of a material.</summary>
    public MaterialFacts this[MaterialHandle material] => _facts[material.Index];

    /// <summary>How far each material sways in the wind, as a lookup that passes and culling hold on to, made once.</summary>
    public Func<MaterialHandle, float> SwayOf { get; }

    /// <summary>How each material fades out with distance, null when it never does, as a lookup made once.</summary>
    public Func<MaterialHandle, DistanceFade?> FadeOf { get; }

    /// <summary>
    /// The looks some live material has: subsurface, which the frame needs the subsurface blur for, toon shading and an
    /// outline. The lighting pass leaves out those no material has.
    /// </summary>
    public MaterialLooks Looks
    {
        get
        {
            const MaterialLooks every = MaterialLooks.Subsurface | MaterialLooks.Toon | MaterialLooks.Outline;
            var looks = MaterialLooks.None;
            for (int i = 0; i < _count && looks != every; i++)
            {
                if (_live[i])
                {
                    looks |= LooksOf(_facts[i]);
                }
            }

            return looks;
        }
    }

    private static MaterialLooks LooksOf(in MaterialFacts facts) =>
        (facts.Subsurface ? MaterialLooks.Subsurface : MaterialLooks.None)
        | (facts.Toon ? MaterialLooks.Toon : MaterialLooks.None)
        | (facts.Flags.HasFlag(MaterialFlags.Outline) ? MaterialLooks.Outline : MaterialLooks.None);

    /// <summary>Whether a handle names a material that hasn't been destroyed.</summary>
    public bool IsLive(MaterialHandle material) => material.Index >= 0 && material.Index < _count && _live[material.Index];

    /// <summary>Marks a live material as destroyed, so destroying it again fails.</summary>
    public void MarkDying(int slot) => _live[slot] = false;

    public MaterialHandle Add(in Material material)
    {
        if (_free.Count > 0)
        {
            int slot = _free.Pop();
            Write(slot, material);
            _live[slot] = true;
            return new MaterialHandle(slot);
        }

        if (_count == MaxMaterials)
        {
            throw new InvalidOperationException($"The renderer holds at most {MaxMaterials} materials.");
        }

        Write(_count, material);
        _live[_count] = true;
        return new MaterialHandle(_count++);
    }

    /// <summary>Lets a material slot be reused. Call once no frame in flight reads it.</summary>
    public void Release(int slot) => _free.Push(slot);

    /// <summary>The texture slots each material names.</summary>
    public MaterialSlots Slots { get; } = new();

    /// <summary>
    /// Changes a material in place. The new values land before the next frame runs; a frame already on the GPU keeps
    /// the old ones.
    /// </summary>
    public void Update(MaterialHandle handle, in Material material)
    {
        if (handle.Index < 0 || handle.Index >= _count)
        {
            throw new ArgumentException("The material does not exist.", nameof(handle));
        }

        Write(handle.Index, material);
    }

    private void Write(int index, in Material material)
    {
        var gpu = GpuMaterials.ToGpu(material, _defaults);
        _target.Gpu.WriteBuffer(_target.Buffer, (long)index * sizeof(GpuMaterial),
            System.Runtime.InteropServices.MemoryMarshal.AsBytes(new ReadOnlySpan<GpuMaterial>(in gpu)));
        _facts[index] = new MaterialFacts(
            material.Flags,
            material.Custom.Shader?.Index ?? 0,
            material.AlphaCutoff > 0f,
            GpuMaterials.Sway(material),
            material.Fade,
            material.Emissive.X > 0f || material.Emissive.Y > 0f || material.Emissive.Z > 0f,
            material.Subsurface.IsOn,
            HashCode.Combine(material.BaseColor.W, material.AlphaCutoff, material.Textures.BaseColor, material.Textures.Surface, material.Flags),
            material.Custom.Shader is { MovesVertices: true },
            material.Toon is not null,
            material.Custom.Shader is { CutsShadows: true }) { Writes = _facts[index].Writes + 1 };

        Slots.Write(index, material);
    }
}
