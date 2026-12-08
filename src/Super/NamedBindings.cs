using System.Runtime.InteropServices;

namespace Super;

/// <summary>What a frame's compute shaders bind by the names their GLSL gives: at most <paramref name="most"/> of them.</summary>
internal sealed class NamedBindings<T>(int most, string what)
{
    private readonly List<(string Name, T Value)> _items = [];

    public ReadOnlySpan<(string Name, T Value)> Items => CollectionsMarshal.AsSpan(_items);

    /// <summary>Binds the name, in place of what it was bound to.</summary>
    public void Bind(string name, T value)
    {
        // A loop, since a search with a lambda allocates on every call.
        for (int i = 0; i < _items.Count; i++)
        {
            if (_items[i].Name == name)
            {
                _items[i] = (name, value);
                return;
            }
        }

        if (_items.Count == most)
        {
            throw new InvalidOperationException($"At most {most} {what} fit in a frame.");
        }

        _items.Add((name, value));
    }

    public void Clear() => _items.Clear();
}
