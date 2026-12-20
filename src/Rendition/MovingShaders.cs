using Rendition.Vulkan;

namespace Rendition;

/// <summary>
/// Which materials change their shadow by themselves in a frame: the ones whose surface shader has a vertex part, which
/// moves the vertices, or a shadow part, which cuts the shadow by whatever its code reads, less the shaders
/// the frame holds still with <see cref="FrameShaderInputs.Still"/>.
/// </summary>
internal sealed class MovingShaders
{
    private readonly Func<MaterialHandle, MaterialFacts> _factsOf;
    // The shaders held still, by index. A frame names a few, so a list to walk is enough.
    private int[] _still = new int[4];
    private int _count;

    /// <summary><paramref name="factsOf"/> gives what the CPU knows of a material.</summary>
    public MovingShaders(Func<MaterialHandle, MaterialFacts> factsOf)
    {
        _factsOf = factsOf;
        Moves = material =>
        {
            var facts = _factsOf(material);
            return (facts.Moves || facts.CutsShadows) && !IsHeld(facts.Shader);
        };
    }

    /// <summary>Whether a material's shader moves its vertices or cuts its shadow this frame, as a lookup made once.</summary>
    public Func<MaterialHandle, bool> Moves { get; }

    /// <summary>
    /// Starts a frame with the shaders it holds still, in place of the last frame's. Transparent ones are left out.
    /// </summary>
    public void Hold(ReadOnlySpan<SurfaceShaderHandle> still)
    {
        if (_still.Length < still.Length)
        {
            Array.Resize(ref _still, Math.Max(_still.Length * 2, still.Length));
        }

        _count = 0;
        foreach (var shader in still)
        {
            // Glass numbers its shaders in a table of its own, so its index names some other shader here, and its
            // shadow stays where the mesh is whatever its vertex part does.
            if (!shader.Transparent)
            {
                _still[_count++] = shader.Index;
            }
        }
    }

    private bool IsHeld(int shader) => Array.IndexOf(_still, shader, 0, _count) >= 0;
}
