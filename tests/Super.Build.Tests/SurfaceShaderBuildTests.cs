using System.Text;

namespace Super.Build.Tests;

/// <summary>
/// What Shaders.targets makes of a game's surface shaders for Direct3D 12, with the real targets, includes and tools
/// over a small game in a temp folder.
/// </summary>
[Trait("Speed", "Slow")]
public sealed class SurfaceShaderBuildTests : IDisposable
{
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("super-surface-shaders-");

    public SurfaceShaderBuildTests()
    {
        string source = Path.Combine(ProjectGraphTests.RepositoryRoot(), "src");
        Directory.CreateDirectory(Game("Shaders"));
        File.WriteAllText(Game("Game.proj"), $"""
            <Project>
              <PropertyGroup>
                <SuperWebShaders>false</SuperWebShaders>
              </PropertyGroup>
              <Import Project="{Path.Combine(source, "Shaders.targets")}" />
              <ItemGroup>
                <SurfaceMirror Include="Shaders\post.frag" />
                <SurfaceShadow Include="Shaders\post.frag" />
              </ItemGroup>
            </Project>
            """);
        foreach (string vertex in (string[])["gbuffer.vert", "gbuffer_channels.vert"])
        {
            File.Copy(Path.Combine(source, "Rendition", "Shaders", vertex), Game("Shaders", vertex));
        }

        Write("post.frag", "surface.glsl", "void main() { writeSurface(materialSurface()); }");
        Write("post.surface.vert", "surface_vertex.glsl", "vec3 vertexOffset(SurfaceVertex vertex) { return vec3(0.0); }");
        Write("water.transparent.frag", "transparent_surface.glsl", "void main() { writeTransparent(vec3(inUv, inUv2.x), 1.0, false); }");
        Write("waves.transparent.frag", "transparent_surface.glsl",
            "#include \"channels.glsl\"\nvoid main() { writeTransparent(inChannel3.rgb, 1.0, true); }");
    }

    public void Dispose()
    {
        folder.Delete(recursive: true);
    }

    /// <summary>Direct3D 12 names a shader's bindings from its layout, so a build without one can't be drawn with.</summary>
    [Fact]
    public void Every_build_of_a_surface_shader_has_a_layout()
    {
        Build("CompileSurfaceVertexShaders;CompileSurfaceMirrorShaders;CompileSurfaceShadowShaders");

        string[] names = ["post.surface.channels.vert", "post.surface.shadow.vert", "post.mirror.frag", "post.shadow.frag"];
        Assert.All(names, name => Assert.True(File.Exists(Output(name + ".spv")), name));
        Assert.All(names, name => Assert.True(File.Exists(Output(name + ".layout.spv")), name));

        File.Delete(Output("post.mirror.frag.layout.spv"));
        Build("CompileSurfaceMirrorShaders");
        Assert.True(File.Exists(Output("post.mirror.frag.layout.spv")), "A deleted layout wasn't built again.");
    }

    /// <summary>Direct3D 12 links the two by register, and fails the pipeline when an input is in another than its output.</summary>
    [WindowsFact]
    public void A_transparent_shaders_inputs_are_in_the_registers_the_vertex_shader_writes()
    {
        Build("CompileD3D12Shaders");

        AssertLinks("gbuffer.vert", "water.transparent.frag");
        AssertLinks("gbuffer_channels.vert", "waves.transparent.frag");
    }

    private void AssertLinks(string vertex, string fragment)
    {
        var writes = Registers(vertex, "OSG1");
        var reads = Registers(fragment, "ISG1");
        Assert.NotEmpty(reads);
        Assert.All(reads, read => Assert.Equal(writes[read.Key], read.Value));
    }

    // The register and first component of each varying in a signature of a DXIL container, by its location.
    private Dictionary<int, (int Register, int Component)> Registers(string shader, string signature)
    {
        byte[] code = File.ReadAllBytes(Output(shader + ".dxil"));
        uint wanted = BitConverter.ToUInt32(Encoding.ASCII.GetBytes(signature));
        int at = Enumerable.Range(0, BitConverter.ToInt32(code, 28))
            .Select(part => BitConverter.ToInt32(code, 32 + part * 4))
            .Single(part => BitConverter.ToUInt32(code, part) == wanted) + 8;
        int first = at + BitConverter.ToInt32(code, at + 4);
        return Enumerable.Range(0, BitConverter.ToInt32(code, at))
            .Select(element => first + element * 32)
            .Where(element => BitConverter.ToInt32(code, element + 12) == 0)
            .ToDictionary(element => BitConverter.ToInt32(code, element + 8),
                element => (BitConverter.ToInt32(code, element + 20), int.TrailingZeroCount(code[element + 24])));
    }

    private void Build(string targets)
    {
        var (exitCode, output) = CookSkipTests.Dotnet(folder.FullName, ["msbuild", "Game.proj", "-t:" + targets, "-nologo", "-v:n"]);
        Assert.True(exitCode == 0, output);
    }

    private void Write(string name, string include, string body)
    {
        File.WriteAllText(Game("Shaders", name),
            $"#version 460\n#extension GL_GOOGLE_include_directive : require\n#include \"{include}\"\n{body}\n");
    }

    private string Output(string file) => Game("obj", "shaders", file);

    private string Game(params string[] parts) => Path.Combine([folder.FullName, .. parts]);
}
