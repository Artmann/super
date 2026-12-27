using Rendition.Gpu;

namespace Rendition.Passes;

/// <summary>
/// The transparent shaders by their numbers, as materials name them, and which read the copy of the scene behind them,
/// so <see cref="TransparentPass"/> makes none for the rest. Plain glass, shader 0, reads it.
/// </summary>
internal sealed class GlassShaders
{
    /// <summary>Where <c>sceneColor</c>, the copy, is in group 2.</summary>
    public const int SceneBinding = 2;

    private readonly List<(string Name, bool ReadsScene)> _shaders = [("transparent.frag", true)];

    public int Count => _shaders.Count;

    /// <summary>
    /// Numbers the next shader. transparent_surface.glsl declares the copy for every shader, and the optimizer drops a
    /// declaration nothing reads; one that kept it counts as reading it.
    /// </summary>
    public void Add(string name, ShaderLayout layout) =>
        _shaders.Add((name, layout.Bindings.Any(bound => bound.Binding.Group == 2 && bound.Binding.Binding == SceneBinding)));

    /// <summary>Whether the shader numbered <paramref name="shader"/> reads the copy.</summary>
    public bool ReadsScene(int shader) => _shaders[shader].ReadsScene;

    /// <summary>
    /// Counts the shaders in <paramref name="names"/> as reading the copy from now on, since their code was built again
    /// and may do so now.
    /// </summary>
    public void Reloaded(IReadOnlySet<string> names)
    {
        for (int i = 0; i < _shaders.Count; i++)
        {
            var (name, reads) = _shaders[i];
            _shaders[i] = (name, reads || names.Contains(name));
        }
    }
}
