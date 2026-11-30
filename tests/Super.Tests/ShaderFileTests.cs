namespace Super.Tests;

public sealed class ShaderFileTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"super-shader-files-{Guid.NewGuid():N}");

    public ShaderFileTests()
    {
        Directory.CreateDirectory(Path.Combine(_folder, "shaders", "web"));
        File.WriteAllBytes(Path.Combine(_folder, "shaders", "glow.frag.spv"), [1, 2, 3, 4]);
        File.WriteAllBytes(Path.Combine(_folder, "shaders", "web", "glow.frag.layout.spv"), [5, 6, 7, 8]);
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void The_desktop_reads_the_vulkan_shader()
    {
        Assert.Equal([1, 2, 3, 4], ItemReads.LoadShader("glow", _folder, web: false));
    }

    [Fact]
    public void The_browser_reads_the_web_build_of_the_shader()
    {
        Assert.Equal([5, 6, 7, 8], ItemReads.LoadShader("glow", _folder, web: true));
    }

    [Fact]
    public void A_missing_web_shader_names_the_file_it_looked_for()
    {
        var error = Assert.Throws<FileNotFoundException>(() => ItemReads.LoadShader("bands", _folder, web: true));
        Assert.Contains(Path.Combine(_folder, "shaders", "web", "bands.frag.layout.spv"), error.Message);
        Assert.Contains("Shaders/bands.frag", error.Message);
    }
}
