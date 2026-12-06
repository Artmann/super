namespace Rendition.Gpu.Tests;

/// <summary>Compiles test shaders the way live shader reload compiles a saved one.</summary>
internal static class TestShaders
{
    /// <summary>
    /// Compiles <paramref name="text"/> as <paramref name="name"/> under <paramref name="root"/> and returns the compiled
    /// file. Its layout, which keeps the binding names, is beside it with <c>.layout.spv</c> in place of <c>.spv</c>.
    /// </summary>
    public static string Compile(string root, string name, string text)
    {
        string[] real = RealSources();
        string sources = Path.Combine(root, "src");
        string output = Path.Combine(root, "out");
        Directory.CreateDirectory(sources);
        Directory.CreateDirectory(output);
        string source = Path.Combine(sources, name);
        File.WriteAllText(source, text);
        File.WriteAllLines(Path.Combine(output, "Test.sources"), [real[0], real[1], real[2], sources]);

        var log = new List<string>();
        using var watch = ShaderWatch.Open(output, log.Add)!;
        watch.Compile([source]);
        Assert.True(watch.TakeChanged().Contains(name), string.Join(Environment.NewLine, log));
        return Path.Combine(output, name + ".spv");
    }

    /// <summary>Where this build's shaders came from and how they were compiled.</summary>
    public static string[] RealSources() => File.ReadAllLines(Path.Combine(ShaderWatch.DefaultFolder, "Rendition.sources"));
}
