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

    [Fact]
    public void The_desktop_hashes_the_vulkan_shader()
    {
        // SHA-256 of the bytes 1, 2, 3, 4.
        Assert.Equal("9f64a747e1b97f131fabb6b447296c9b6f0201e79fb3c5356e6c77e89b6a806a", ItemReads.ShaderHash("glow", _folder, web: false));
    }

    [Fact]
    public void The_browser_reads_the_desktop_shaders_hash_from_beside_the_web_build()
    {
        File.WriteAllText(Path.Combine(_folder, "shaders", "web", "glow.frag.spv.sha256"), "9F64A747E1B97F131FABB6B447296C9B6F0201E79FB3C5356E6C77E89B6A806A\r\n");

        Assert.Equal(ItemReads.ShaderHash("glow", _folder, web: false), ItemReads.ShaderHash("glow", _folder, web: true));
    }

    [Fact]
    public void A_missing_web_shader_hash_names_the_file_it_looked_for()
    {
        var error = Assert.Throws<FileNotFoundException>(() => ItemReads.ShaderHash("glow", _folder, web: true));
        Assert.Contains(Path.Combine(_folder, "shaders", "web", "glow.frag.spv.sha256"), error.Message);
        Assert.Contains("Shaders/glow.frag", error.Message);
    }
}
