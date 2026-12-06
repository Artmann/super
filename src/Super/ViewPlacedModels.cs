using System.Numerics;
using System.Runtime.InteropServices;
using Rendition;

namespace Super;

/// <summary>The models a frame draws where its compute shaders placed them, as <see cref="ViewShaderInputs.Placed"/> adds them.</summary>
internal sealed class ViewPlacedModels
{
    private readonly List<(ModelRef Model, ShaderBuffer Placings, int Count, Vector4 Bounds, Vector3? Color)> _placed = [];

    public ReadOnlySpan<(ModelRef Model, ShaderBuffer Placings, int Count, Vector4 Bounds, Vector3? Color)> Items =>
        CollectionsMarshal.AsSpan(_placed);

    /// <summary>Adds a placed model, after checking its count and bounds, its middle in x, y and z and its radius in w.</summary>
    public void Add(ModelRef model, ShaderBuffer placings, int count, Vector4 bounds, Vector3? color)
    {
        ArgumentNullException.ThrowIfNull(placings);
        if (count < 1 || count > placings.Size / PlacedDraw.PlacingSize)
        {
            throw new ArgumentOutOfRangeException(nameof(count),
                $"A buffer of {placings.Size} bytes holds from 1 to {placings.Size / PlacedDraw.PlacingSize} placings of {PlacedDraw.PlacingSize} bytes, not {count}.");
        }

        if (!(float.IsFinite(bounds.X + bounds.Y + bounds.Z + bounds.W) && bounds.W >= 0f))
        {
            throw new ArgumentOutOfRangeException(nameof(bounds), "The bounds need a finite middle and a radius of 0 or more.");
        }

        if (_placed.Count == PlacedDraw.MaxPerFrame)
        {
            throw new InvalidOperationException($"At most {PlacedDraw.MaxPerFrame} placed models fit in a frame.");
        }

        _placed.Add((model, placings, count, bounds, color));
    }

    public void Clear() => _placed.Clear();
}
