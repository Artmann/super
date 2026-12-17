namespace Super.Build.Tests;

/// <summary>
/// Shaders.targets builds a shader again only when its own text, an include it reaches or the way it's built changed.
/// Each test runs the real targets and the real glslc over a few small shaders in a temp folder.
/// </summary>
[Trait("Speed", "Slow")]
public sealed class ShaderTrackingTests : IDisposable
{
    private const string Broken = "#version 460\nvoid main() { nonsense }\n";

    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("super-shader-tracking-");

    public ShaderTrackingTests()
    {
        // The includes are looked for beside the targets, so a copy of those has includes of its own.
        Directory.CreateDirectory(Game("Shaders"));
        Directory.CreateDirectory(Game("Rendition", "Shaders"));
        File.Copy(Path.Combine(ProjectGraphTests.RepositoryRoot(), "src", "Shaders.targets"), Game("Shaders.targets"));
        File.WriteAllText(Game("Game.proj"), """
            <Project DefaultTargets="Shaders">
              <PropertyGroup>
                <SuperWebShaders>false</SuperWebShaders>
                <SuperD3D12Shaders Condition="'$(SuperD3D12Shaders)' == ''">false</SuperD3D12Shaders>
              </PropertyGroup>
              <Import Project="Shaders.targets" />
              <Target Name="Shaders" DependsOnTargets="CompileShaders;CompileShaderLayouts" />
            </Project>
            """);

        File.WriteAllText(Include("inner.glsl"), "float inner() { return 0.25; }\n");
        File.WriteAllText(Include("outer.glsl"), "#include \"inner.glsl\"\nfloat outer() { return inner(); }\n");
        File.WriteAllText(Include("other.glsl"), "float other() { return 0.5; }\n");
        File.WriteAllText(Shader("uses_outer.frag"), Frag("outer"));
        File.WriteAllText(Shader("uses_other.frag"), Frag("other"));
        MakeOld();
    }

    public void Dispose()
    {
        folder.Delete(recursive: true);
    }

    [Fact]
    public void A_changed_include_builds_only_the_shaders_that_reach_it()
    {
        Builds();

        File.WriteAllText(Include("inner.glsl"), "float inner() { return 0.75; }\n");

        Assert.Equal(["uses_outer.frag"], Builds());
        Assert.Empty(Builds());
    }

    [Fact]
    public void A_file_written_again_with_the_same_text_builds_nothing_but_makes_its_shaders_newer()
    {
        Builds();
        var before = File.ReadAllBytes(Output("uses_outer.frag"));
        MakeOld();
        File.SetLastWriteTimeUtc(Include("inner.glsl"), DateTime.UtcNow);

        Assert.Empty(Builds());

        // Live reload may have left a newer shader beside the program, and only a newer file is copied over it.
        Assert.Equal(before, File.ReadAllBytes(Output("uses_outer.frag")));
        Assert.True(File.GetLastWriteTimeUtc(Output("uses_outer.frag")) > DateTime.UtcNow.AddMinutes(-10));
        Assert.True(File.GetLastWriteTimeUtc(Output("uses_other.frag")) < DateTime.UtcNow.AddDays(-1));
    }

    [Fact]
    public void A_broken_shader_fails_every_build_until_its_fixed()
    {
        var good = File.ReadAllText(Shader("uses_outer.frag"));
        Builds();

        File.WriteAllText(Shader("uses_outer.frag"), Broken);
        var first = Build();
        var second = Build();

        Assert.NotEqual(0, first.ExitCode);
        Assert.Contains("uses_outer.frag(2", first.Output);
        Assert.NotEqual(0, second.ExitCode);
        Assert.Contains("uses_outer.frag(2", second.Output);

        File.WriteAllText(Shader("uses_outer.frag"), good);

        Assert.Equal(["uses_outer.frag"], Builds());
        Assert.Empty(Builds());
    }

    /// <summary>When a Direct3D 12 build fails, the .dxil of the last good one is still there, so nothing is missing.</summary>
    [WindowsFact]
    public void A_shader_broken_only_on_Direct3D_12_fails_every_build()
    {
        Assert.Equal(0, Build("CompileD3D12Shaders", "-p:SuperD3D12Shaders=true").ExitCode);

        File.WriteAllText(Shader("uses_outer.frag"), Frag("outer") + "\n#ifdef SUPER_D3D12\nnonsense\n#endif\n");
        var first = Build("CompileD3D12Shaders", "-p:SuperD3D12Shaders=true");
        var second = Build("CompileD3D12Shaders", "-p:SuperD3D12Shaders=true");

        Assert.NotEqual(0, first.ExitCode);
        Assert.Contains("uses_outer.frag(", first.Output);
        Assert.NotEqual(0, second.ExitCode);
        Assert.Contains("uses_outer.frag(", second.Output);
    }

    [Fact]
    public void A_deleted_output_is_built_again()
    {
        Builds();

        File.Delete(Output("uses_other.frag"));

        Assert.Equal(["uses_other.frag"], Builds());
        Assert.True(File.Exists(Output("uses_other.frag")));
    }

    [Fact]
    public void A_change_to_the_targets_builds_every_shader()
    {
        Builds();

        File.AppendAllText(Game("Shaders.targets"), "<!-- Changed. -->\n");

        Assert.Equal(["uses_other.frag", "uses_outer.frag"], Builds());
    }

    /// <summary>Runs the build, which must succeed, and gives the names of the shaders whose compiled file is another one now.</summary>
    private string[] Builds()
    {
        string[] shaders = ["uses_other.frag", "uses_outer.frag"];

        // A marker at the end of each file is gone once glslc has written it, whatever the time and the new text are.
        foreach (var shader in shaders.Where(shader => File.Exists(Output(shader))))
        {
            var written = File.GetLastWriteTimeUtc(Output(shader));
            File.AppendAllText(Output(shader), "marker");
            File.SetLastWriteTimeUtc(Output(shader), written);
        }

        var (exitCode, output) = Build();
        Assert.True(exitCode == 0, output);

        var built = new List<string>();
        foreach (var shader in shaders)
        {
            var bytes = File.ReadAllBytes(Output(shader));
            if (!bytes.AsSpan().EndsWith("marker"u8))
            {
                built.Add(shader);
                continue;
            }

            var written = File.GetLastWriteTimeUtc(Output(shader));
            File.WriteAllBytes(Output(shader), bytes[..^"marker".Length]);
            File.SetLastWriteTimeUtc(Output(shader), written);
        }

        return [.. built];
    }

    private (int ExitCode, string Output) Build(string target = "Shaders", params string[] options)
    {
        return CookSkipTests.Dotnet(folder.FullName, ["msbuild", "Game.proj", "-t:" + target, "-nologo", "-v:n", .. options]);
    }

    /// <summary>Makes every file two days old, so a test can tell which ones a build wrote or touched.</summary>
    private void MakeOld()
    {
        var old = DateTime.UtcNow.AddDays(-2);
        foreach (var file in folder.EnumerateFiles("*", SearchOption.AllDirectories))
        {
            file.LastWriteTimeUtc = old;
        }
    }

    private static string Frag(string include)
    {
        return $$"""
            #version 460
            #extension GL_GOOGLE_include_directive : require
            #include "{{include}}.glsl"
            layout(location = 0) out vec4 color;
            void main() { color = vec4({{include}}()); }
            """;
    }

    private string Include(string name) => Game("Rendition", "Shaders", name);

    private string Shader(string name) => Game("Shaders", name);

    private string Output(string shader) => Game("obj", "shaders", shader + ".spv");

    private string Game(params string[] parts)
    {
        return Path.Combine([folder.FullName, .. parts]);
    }
}
