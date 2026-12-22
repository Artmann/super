namespace Super.Build.Tests;

/// <summary>
/// With SuperCookFromCopy, Super.targets runs the cook tool from a copy in obj\super-cook and deletes the copies
/// unused for a day. Each test runs the real target over a stand-in tool, since the target only copies it.
/// </summary>
[Trait("Speed", "Slow")]
public sealed class CookCopyTests : IDisposable
{
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("super-cook-copy-");

    public CookCopyTests()
    {
        var targets = Path.Combine(ProjectGraphTests.RepositoryRoot(), "src", "Super.Build", "Super.targets");

        File.WriteAllText(Game("Game.csproj"), $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <OutputType>Exe</OutputType>
                <TargetFramework>net10.0</TargetFramework>
                <SuperCookFromCopy>true</SuperCookFromCopy>
              </PropertyGroup>
              <ItemGroup>
                <_SuperCookTool Include="$(MSBuildProjectDirectory)\tool\super-cook.dll" />
              </ItemGroup>
              <Import Project="{targets}" />
            </Project>
            """);
        Directory.CreateDirectory(Game("content"));
        Directory.CreateDirectory(Game("tool"));
        File.WriteAllText(Game("tool", "super-cook.dll"), "tool");
    }

    public void Dispose()
    {
        folder.Delete(recursive: true);
    }

    [Fact]
    public void A_copy_unused_for_a_day_is_deleted_and_a_newer_one_is_kept()
    {
        AddCopy("old", hoursUnused: 25);
        AddCopy("recent", hoursUnused: 23);

        var output = CookSkipTests.Dotnet(folder.FullName, "msbuild", "Game.csproj", "-t:_SuperCookSetup", "-nologo", "-v:n").Output;

        Assert.Contains("0 Error(s)", output);
        Assert.False(Directory.Exists(Game("obj", "super-cook", "old")), output);
        Assert.True(File.Exists(Game("obj", "super-cook", "recent", "super-cook.dll")), output);
        // The recent one and the copy this build made.
        Assert.Equal(2, Directory.GetDirectories(Game("obj", "super-cook")).Length);
    }

    private void AddCopy(string name, int hoursUnused)
    {
        Directory.CreateDirectory(Game("obj", "super-cook", name));
        File.WriteAllText(Game("obj", "super-cook", name, "super-cook.dll"), "tool");
        File.WriteAllText(Game("obj", "super-cook", name, ".used"), "");
        File.SetLastWriteTime(Game("obj", "super-cook", name, ".used"), DateTime.Now.AddHours(-hoursUnused));
    }

    private string Game(params string[] parts)
    {
        return Path.Combine([folder.FullName, .. parts]);
    }
}
