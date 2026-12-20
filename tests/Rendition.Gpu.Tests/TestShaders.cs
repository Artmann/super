namespace Rendition.Gpu.Tests;

/// <summary>Compiles test shaders the way live shader reload compiles a saved one.</summary>
internal static class TestShaders
{
    /// <summary>
    /// Compiles <paramref name="text"/> as <paramref name="name"/> under <paramref name="root"/> and returns the compiled
    /// file. Its layout, which keeps the binding names, is beside it with <c>.layout.spv</c> in place of <c>.spv</c>.
    /// </summary>
    public static string Compile(string root, string name, string text) => Compile(root, name, text, part: null).Shader;

    /// <summary>
    /// Compiles a surface shader as <see cref="Compile(string, string, string)"/> does, and again for the mirror, as a
    /// game's SurfaceMirror is, and returns both compiled files.
    /// </summary>
    public static (string Shader, string Mirror) CompileMirrored(string root, string name, string text) =>
        Compile(root, name, text, "mirrors=");

    /// <summary>
    /// Compiles a surface shader as <see cref="Compile(string, string, string)"/> does, and again for the shadow maps, as
    /// a game's SurfaceShadow is, and returns both compiled files.
    /// </summary>
    public static (string Shader, string Shadow) CompileShadowed(string root, string name, string text) =>
        Compile(root, name, text, "shadows=");

    // The part is the line of the .sources file that lists the shader for another build, mirrors= or shadows=.
    private static (string Shader, string Part) Compile(string root, string name, string text, string? part)
    {
        string[] real = RealSources();
        string sources = Path.Combine(root, "src");
        string output = Path.Combine(root, "out");
        Directory.CreateDirectory(sources);
        Directory.CreateDirectory(output);
        string source = Path.Combine(sources, name);
        File.WriteAllText(source, text);
        string[] lines = [real[0], real[1], real[2], sources];
        File.WriteAllLines(Path.Combine(output, "Test.sources"), part is null ? lines : [.. lines, part + name]);

        var log = new List<string>();
        using var watch = ShaderWatch.Open(output, log.Add)!;
        watch.Compile([source]);
        var changed = watch.TakeChanged();
        Assert.True(changed.Contains(name), string.Join(Environment.NewLine, log));
        string built = (part == "shadows=" ? SurfaceShadowNames.For(name) : SurfaceMirrorNames.For(name))!;
        Assert.True(part is null || changed.Contains(built), string.Join(Environment.NewLine, log));
        return (Path.Combine(output, name + ".spv"), Path.Combine(output, built + ".spv"));
    }

    /// <summary>The text of a surface shader that draws the material, after running lines of its own.</summary>
    public static string SurfaceText(string lines) =>
        "#version 460\n#extension GL_GOOGLE_include_directive : require\n#include \"surface.glsl\"\n"
        + $"void main() {{\n    Surface surface = materialSurface();\n    {lines}\n    writeSurface(surface);\n}}\n";

    /// <summary>Where this build's shaders came from and how they were compiled.</summary>
    public static string[] RealSources() => File.ReadAllLines(Path.Combine(ShaderWatch.DefaultFolder, "Rendition.sources"));
}

/// <summary>
/// Game shaders compiled and put where the renderer reads them, with their layouts, as live shader reload does, and
/// taken away again when disposed.
/// </summary>
internal sealed class InstalledShaders : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rendition-test-shaders-" + Guid.NewGuid().ToString("N"));
    private readonly List<string> _installed = [];

    /// <summary>Compiles <paramref name="text"/> as <paramref name="name"/> and installs it, over any earlier one.</summary>
    public void Install(string name, string text)
    {
        string compiled = TestShaders.Compile(Path.Combine(_root, name, Guid.NewGuid().ToString("N")), name, text);
        foreach (string suffix in (string[])[".spv", ".layout.spv"])
        {
            string path = Path.Combine(ShaderWatch.DefaultFolder, name + suffix);
            File.Copy(Path.ChangeExtension(compiled, suffix), path, overwrite: true);
            if (!_installed.Contains(path))
            {
                _installed.Add(path);
            }
        }
    }

    public void Dispose()
    {
        foreach (string path in _installed)
        {
            File.Delete(path);
        }

        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }
}
