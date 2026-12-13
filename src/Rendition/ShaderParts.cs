using System.Runtime.CompilerServices;

namespace Rendition;

/// <summary>
/// Parts of a shader that a frame can leave out of the pipeline it draws with. Each part is a specialization constant,
/// declared in the shader's <c>*_cuts.glsl</c> with the id of its bit in the parts enum, so a part left out is compiled
/// away and the GPU keeps no registers for it. See "Shader parts" in docs/design/rendition.md.
/// </summary>
internal static class ShaderParts
{
    /// <summary>
    /// The specialization constants for <paramref name="kept"/>: 1 for a part kept and 0 for one left out, value i for the
    /// part at bit i, for the first <paramref name="count"/> bits.
    /// </summary>
    public static uint[] Constants(uint kept, int count)
    {
        var constants = new uint[count];
        for (int i = 0; i < count; i++)
        {
            constants[i] = (kept >> i) & 1u;
        }

        return constants;
    }

    /// <summary>
    /// Clears <paramref name="part"/> from <paramref name="kept"/> when <paramref name="cut"/> is true. Parts are a
    /// <see cref="uint"/> enum; this runs every frame, so it reads the bits without boxing.
    /// </summary>
    public static void Cut<TParts>(ref TParts kept, TParts part, bool cut)
        where TParts : unmanaged, Enum
    {
        if (Unsafe.SizeOf<TParts>() != sizeof(uint))
        {
            throw new ArgumentException($"{typeof(TParts).Name} must be a uint enum to hold shader parts.", nameof(part));
        }

        if (cut)
        {
            Unsafe.As<TParts, uint>(ref kept) &= ~Unsafe.As<TParts, uint>(ref part);
        }
    }
}

/// <summary>
/// Whatever a pass makes for one mix of a shader's parts, such as its pipelines, made the first time a frame asks for
/// that mix and kept until the pass goes: a game sees only a few mixes, so none is let go. The first frame with a new mix
/// waits while it is made.
/// </summary>
internal sealed class PartPipelines<TParts, TMade>(Func<TParts, TMade> make, Action<TMade> destroy) : IDisposable
    where TParts : struct, Enum
{
    private readonly Dictionary<TParts, TMade> _made = [];

    /// <summary>How many mixes have been made.</summary>
    public int Count => _made.Count;

    /// <summary>What has been made so far, one for each mix.</summary>
    public IEnumerable<TMade> Made => _made.Values;

    /// <summary>What was made for <paramref name="kept"/>, made now if it hasn't been yet.</summary>
    public TMade For(TParts kept)
    {
        if (!_made.TryGetValue(kept, out var made))
        {
            made = make(kept);
            _made.Add(kept, made);
        }

        return made;
    }

    public void Dispose()
    {
        foreach (var made in _made.Values)
        {
            destroy(made);
        }

        _made.Clear();
    }
}
