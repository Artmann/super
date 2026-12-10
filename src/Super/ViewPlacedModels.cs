using System.Numerics;
using System.Runtime.InteropServices;
using Rendition;

namespace Super;

/// <summary>The models a frame draws where its compute shaders placed them, as <see cref="ViewShaderInputs.Placed"/> adds them.</summary>
internal sealed class ViewPlacedModels
{
    private readonly List<(ModelRef Model, ShaderBuffer Placings, int First, int Count, Vector4 Bounds, (Vector3? Color, DistanceFade? Fade) Look)> _placed = [];

    public ReadOnlySpan<(ModelRef Model, ShaderBuffer Placings, int First, int Count, Vector4 Bounds, (Vector3? Color, DistanceFade? Fade) Look)> Items =>
        CollectionsMarshal.AsSpan(_placed);

    /// <summary>
    /// Adds a placed model, after checking its range of placings, its bounds, their middle in x, y and z and their
    /// radius in w, and its fade.
    /// </summary>
    public void Add(ModelRef model, ShaderBuffer placings, (int First, int Count) range, Vector4 bounds, (Vector3? Color, DistanceFade? Fade) look)
    {
        ArgumentNullException.ThrowIfNull(placings);
        var (first, count) = range;
        int holds = placings.Size / PlacedDraw.PlacingSize;
        if (count < 1 || first < 0 || first > holds - count)
        {
            throw new ArgumentOutOfRangeException(nameof(range),
                $"A buffer of {placings.Size} bytes holds {holds} placings of {PlacedDraw.PlacingSize} bytes, so {count} from placing {first} don't fit.");
        }

        if (!(float.IsFinite(bounds.X + bounds.Y + bounds.Z + bounds.W) && bounds.W >= 0f))
        {
            throw new ArgumentOutOfRangeException(nameof(bounds), "The bounds need a finite middle and a radius of 0 or more.");
        }

        if (look.Fade is { } fade && DistanceFade.Problem(fade) is { } problem)
        {
            throw new ArgumentOutOfRangeException(nameof(look), $"A placed model's {problem}");
        }

        if (_placed.Count == PlacedDraw.MaxPerFrame)
        {
            throw new InvalidOperationException($"At most {PlacedDraw.MaxPerFrame} placed models fit in a frame.");
        }

        _placed.Add((model, placings, first, count, bounds, look));
    }

    public void Clear() => _placed.Clear();
}
