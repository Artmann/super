using System.Text.Json.Nodes;

namespace Super.Build.Tests;

/// <summary>
/// dotnet publish puts the cooked content beside the program: the manifest and the objects it names. Each test publishes
/// a small game in a temp folder with the real targets and the real tool.
/// </summary>
[Trait("Speed", "Slow")]
public sealed class PublishContentTests : IDisposable
{
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("super-publish-");

    public PublishContentTests()
    {
        var targets = Path.Combine(ProjectGraphTests.RepositoryRoot(), "src", "Super.Build", "Super.targets");

        File.WriteAllText(Game("Game.csproj"), $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <OutputType>Exe</OutputType>
                <TargetFramework>net10.0</TargetFramework>
                <SuperCookPrebuilt>{CookSkipTests.CookTool()}</SuperCookPrebuilt>
              </PropertyGroup>
              <Import Project="{targets}" />
            </Project>
            """);
        File.WriteAllText(Game("Program.cs"), "return;");
        Directory.CreateDirectory(Game("content"));
        File.WriteAllText(Game("content", "rock.json"), """{ "weight": 3 }""");
    }

    public void Dispose()
    {
        folder.Delete(recursive: true);
    }

    [Fact]
    public void Publishes_only_the_objects_the_manifest_names()
    {
        Publish("-p:SuperPackContent=false");
        File.WriteAllText(Game("content", "rock.json"), """{ "weight": 4 }""");
        Publish("-p:SuperPackContent=false");

        // The cook keeps the first rock for a game still running from bin, and the publish leaves it there.
        var cooked = Objects(Game("bin", "Release", "net10.0", "content"));
        var published = Objects(Game("publish", "content"));
        var named = Named(Game("publish", "content", "content.manifest"));

        Assert.Equal(2, cooked.Count);
        Assert.Equal(named, published);
        Assert.Single(published);
        Assert.False(File.Exists(Game("publish", "content", "packs.index")));
    }

    [Fact]
    public void Packs_the_objects_unless_the_project_says_not_to()
    {
        string output = Publish();
        string first = Assert.Single(Directory.GetFiles(Game("publish", "content", "packs")));
        File.WriteAllText(Game("content", "rock.json"), """{ "weight": 4 }""");
        Publish();

        // One pack holds the rock, named by its bytes, so the second publish's replaces the first's.
        string second = Assert.Single(Directory.GetFiles(Game("publish", "content", "packs")));

        Assert.Contains("Packed them into 1 file", output);
        Assert.NotEqual(Path.GetFileName(first), Path.GetFileName(second));
        Assert.True(File.Exists(Game("publish", "content", "packs.index")));
        Assert.False(Directory.Exists(Game("publish", "content", "objects")));
    }

    private static List<string> Objects(string content)
    {
        return [.. Directory.EnumerateFiles(Path.Combine(content, "objects"), "*", SearchOption.AllDirectories).Select(file => Path.GetFileName(file)).Order(StringComparer.Ordinal)];
    }

    private static List<string> Named(string manifest)
    {
        var assets = JsonNode.Parse(File.ReadAllText(manifest))!["assets"]!.AsObject();
        return [.. assets.Select(asset => asset.Value!["hash"]!.GetValue<string>()).Order(StringComparer.Ordinal)];
    }

    private string Publish(params string[] options)
    {
        var (exitCode, output) = CookSkipTests.Dotnet(folder.FullName, ["publish", "Game.csproj", "-o", "publish", "-nologo", .. options]);

        Assert.True(exitCode == 0, output);
        Assert.Contains("Published 1 object", output);

        return output;
    }

    private string Game(params string[] parts)
    {
        return Path.Combine([folder.FullName, .. parts]);
    }
}
