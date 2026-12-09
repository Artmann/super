using Rendition.Vulkan;

namespace Rendition;

/// <summary>
/// Which materials move their vertices in a frame: the ones whose surface shader has a vertex part, less the shaders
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
            return facts.Moves && !IsHeld(facts.Shader);
        };
    }

    /// <summary>Whether a material's shader moves its vertices this frame, as a lookup made once.</summary>
    public Func<MaterialHandle, bool> Moves { get; }

    /// <summary>Starts a frame with the shaders it holds still, in place of the last frame's.</summary>
    public void Hold(ReadOnlySpan<SurfaceShaderHandle> still)
    {
        if (_still.Length < still.Length)
        {
            Array.Resize(ref _still, Math.Max(_still.Length * 2, still.Length));
        }

        for (int i = 0; i < still.Length; i++)
        {
            _still[i] = still[i].Index;
        }

        _count = still.Length;
    }

    private bool IsHeld(int shader) => Array.IndexOf(_still, shader, 0, _count) >= 0;
}
