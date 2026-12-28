namespace Super.Build.Tests;

/// <summary>
/// The SuperSettingsUsings target of Super.targets, which gives a game the renderer's settings by their plain names.
/// Each test compiles a small game in a temp folder with the real target.
/// </summary>
[Trait("Speed", "Slow")]
public sealed class SettingsUsingsTests : IDisposable
{
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("super-usings-");

    public void Dispose()
    {
        folder.Delete(recursive: true);
    }

    /// <summary>
    /// dotnet watch loads a game by asking for its Compile target alone. The references are then found before the
    /// global usings are written, the other way round from a build, and a target that ties the two together stops it.
    /// </summary>
    [Theory]
    [InlineData("enable")]
    [InlineData("disable")]
    public void A_game_compiles_with_the_settings_by_their_plain_names_when_only_Compile_is_asked_for(string implicitUsings)
    {
        var (exitCode, output) = Compile(implicitUsings, "typeof(PostSettings)", $"""<Reference Include="{Renderer()}" />""");

        Assert.True(exitCode == 0, output);
        Assert.True(File.Exists(Path.Combine(folder.FullName, "obj", "Debug", "net10.0", "Game.dll")), output);
    }

    [Fact]
    public void A_project_without_the_engine_still_compiles()
    {
        var (exitCode, output) = Compile("enable", "typeof(string)", "");

        Assert.True(exitCode == 0, output);
    }

    /// <summary>The renderer, from beside the cook tool, which is built before these tests and carries it.</summary>
    private static string Renderer()
    {
        var renderer = Path.Combine(Path.GetDirectoryName(CookSkipTests.CookTool())!, "Rendition.dll");

        Assert.True(File.Exists(renderer), $"{renderer} isn't built.");

        return renderer;
    }

    private (int ExitCode, string Output) Compile(string implicitUsings, string expression, string reference)
    {
        var targets = Path.Combine(ProjectGraphTests.RepositoryRoot(), "src", "Super.Build", "Super.targets");

        File.WriteAllText(Path.Combine(folder.FullName, "Game.csproj"), $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net10.0</TargetFramework>
                <ImplicitUsings>{implicitUsings}</ImplicitUsings>
                <SuperSettingsUsings>true</SuperSettingsUsings>
                <SuperCookPrebuilt>{CookSkipTests.CookTool()}</SuperCookPrebuilt>
              </PropertyGroup>
              <ItemGroup>
                {reference}
              </ItemGroup>
              <Import Project="{targets}" />
            </Project>
            """);
        File.WriteAllText(Path.Combine(folder.FullName, "Game.cs"), $$"""
            public static class Game
            {
                public static readonly System.Type Used = {{expression}};
            }
            """);

        return CookSkipTests.Dotnet(folder.FullName, "msbuild", "Game.csproj", "-restore", "-t:Compile", "-nologo", "-v:m");
    }
}
