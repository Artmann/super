using System.Runtime.InteropServices;

namespace Super;

/// <summary>The shaders whose vertex parts a frame holds still, as <see cref="ViewShaderInputs.Still"/> names them.</summary>
internal sealed class ViewStillShaders
{
    private readonly List<ShaderRef> _held = [];

    public ReadOnlySpan<ShaderRef> Items => CollectionsMarshal.AsSpan(_held);

    /// <summary>Holds a shader. Naming one again in the same frame changes nothing.</summary>
    public void Add(ShaderRef shader)
    {
        if (!_held.Contains(shader))
        {
            _held.Add(shader);
        }
    }

    public void Clear() => _held.Clear();
}
