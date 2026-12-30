namespace Rendition.Vulkan;

/// <summary>
/// One binding of the <see cref="ResourceTable"/>: an array of textures that shaders index directly. A texture takes a
/// free slot, a destroyed one waits as dying for the frames that still read it, and a freed slot points at
/// <see cref="Fallback"/> so a stale material draws something harmless. Each slot change is written into the backend's
/// <see cref="Rendition.Gpu.IMaterialTable"/> through the writer; a backend without one has no array to write.
/// </summary>
internal sealed class BindlessSlots : IDisposable
{
    private readonly Action<int, GpuTexture, bool>? _write;
    private readonly string _what;
    private readonly List<GpuTexture?> _textures = [];
    private readonly Stack<int> _free = [];
    private readonly bool[] _dying;

    /// <summary>
    /// Slots for <paramref name="capacity"/> textures. <paramref name="what"/> names them in the error a full binding
    /// throws, such as "textures". <paramref name="write"/> points a slot at a texture, clamped or repeating, or is
    /// null where no array of descriptors backs the slots.
    /// </summary>
    public BindlessSlots(int capacity, string what, Action<int, GpuTexture, bool>? write)
    {
        _write = write;
        _what = what;
        Capacity = capacity;
        _dying = new bool[capacity];
    }

    /// <summary>How many textures the binding holds.</summary>
    public int Capacity { get; }

    /// <summary>
    /// Counts each time a slot is taken or freed, so a bind group made from the slots can tell whether it may still
    /// be right.
    /// </summary>
    public int Changes { get; private set; }

    /// <summary>The slot whose texture a freed slot shows until it's taken again.</summary>
    public int Fallback { get; set; }

    /// <summary>
    /// Whether <see cref="Add"/> has a slot to give now. Ask before handing over a texture that must not be freed at
    /// once, since a full binding frees the texture it refuses.
    /// </summary>
    public bool HasRoom => _free.Count > 0 || _textures.Count < Capacity;

    /// <summary>
    /// Takes a slot for a texture and points it at the image, sampled with clamped edges or repeating. The slot is
    /// free in every frame in flight, which is what lets the set be written while bound.
    /// </summary>
    public int Add(GpuTexture texture, bool clampEdges = false)
    {
        int slot;
        if (_free.Count > 0)
        {
            slot = _free.Pop();
            _textures[slot] = texture;
        }
        else
        {
            if (_textures.Count == Capacity)
            {
                texture.Dispose();
                throw new InvalidOperationException($"The renderer holds at most {Capacity} {_what}.");
            }

            slot = _textures.Count;
            _textures.Add(texture);
        }

        // The slot's descriptor is written once, so its sampler is the texture's for life. A
        // material can't change it, which would change it for every other material using it.
        _write?.Invoke(slot, texture, clampEdges);
        Changes++;
        return slot;
    }

    /// <summary>
    /// Puts another texture in a slot that holds one, for whatever names the slot, and frees the one it held. The
    /// caller has waited until no frame in flight reads the slot.
    /// </summary>
    public void Replace(int slot, GpuTexture texture, bool clampEdges)
    {
        var old = TextureAt(slot);
        _textures[slot] = texture;
        _write?.Invoke(slot, texture, clampEdges);
        old.Dispose();
        Changes++;
    }

    /// <summary>The texture in a slot that holds one, dying or not. Throws for an empty slot.</summary>
    public GpuTexture TextureAt(int slot) =>
        Holds(slot) ? _textures[slot]! : throw new ArgumentOutOfRangeException(nameof(slot), slot, $"No texture is in slot {slot} of the {_what}.");

    /// <summary>Whether a slot holds a texture that hasn't been destroyed.</summary>
    public bool IsLive(int slot) => Holds(slot) && !_dying[slot];

    /// <summary>Whether a slot holds a texture that has been destroyed but still waits for the frames reading it.</summary>
    public bool IsDying(int slot) => Holds(slot) && _dying[slot];

    /// <summary>
    /// Marks a live texture as destroyed, so destroying it again fails, and hands back the
    /// image for the time until <see cref="Release"/> frees it.
    /// </summary>
    public GpuTexture MarkDying(int slot)
    {
        _dying[slot] = true;
        return _textures[slot]!;
    }

    /// <summary>Frees a texture's slot once no frame can read it, pointing the slot at <see cref="Fallback"/>.</summary>
    public void Release(int slot)
    {
        var texture = _textures[slot];
        if (texture is null)
        {
            return;
        }

        texture.Dispose();
        _textures[slot] = null;
        _dying[slot] = false;
        _write?.Invoke(slot, _textures[Fallback]!, false);
        _free.Push(slot);
        Changes++;
    }


    public void Dispose()
    {
        foreach (var texture in _textures)
        {
            texture?.Dispose();
        }
    }

    private bool Holds(int slot) => slot >= 0 && slot < _textures.Count && _textures[slot] is not null;
}
