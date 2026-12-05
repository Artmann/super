using System.Diagnostics;

namespace Super.Build.Tests;

/// <summary>
/// The SuperCook target of Super.targets skips the cook while the content and the tool are as the last cook saw
/// them. Each test runs the real target with the real tool over a small game in a temp folder.
/// </summary>
[Trait("Speed", "Slow")]
public sealed class CookSkipTests : IDisposable
{
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("super-cook-skip-");

    public CookSkipTests()
    {
        var targets = Path.Combine(ProjectGraphTests.RepositoryRoot(), "src", "Super.Build", "Super.targets");

        File.WriteAllText(Game("Game.csproj"), $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <OutputType>Exe</OutputType>
                <TargetFramework>net10.0</TargetFramework>
                <SuperCookPrebuilt>{CookTool()}</SuperCookPrebuilt>
              </PropertyGroup>
              <Import Project="{targets}" />
            </Project>
            """);
        Directory.CreateDirectory(Game("content"));
        File.WriteAllText(Game("content", "rock.json"), """{ "weight": 3 }""");
        File.WriteAllText(Game("content", "tree.json"), """{ "height": 9 }""");
    }

    public void Dispose()
    {
        folder.Delete(recursive: true);
    }

    [Fact]
    public void The_second_build_of_unchanged_content_doesnt_cook()
    {
        Assert.True(Cooks());
        Assert.False(Cooks());
    }

    [Fact]
    public void A_content_file_replaced_by_an_older_one_is_cooked()
    {
        Assert.True(Cooks());

        File.WriteAllText(Game("content", "rock.json"), """{ "weight": 4 }""");
        File.SetLastWriteTimeUtc(Game("content", "rock.json"), DateTime.UtcNow.AddDays(-30));

        Assert.True(Cooks());
        Assert.False(Cooks());
    }

    [Fact]
    public void A_deleted_content_file_is_cooked_away()
    {
        Assert.True(Cooks());

        File.Delete(Game("content", "tree.json"));

        Assert.True(Cooks());
        Assert.False(Cooks());
    }

    [Fact]
    public void Deleted_cooked_content_is_cooked_again()
    {
        Assert.True(Cooks());

        Directory.Delete(Game("bin", "Debug", "net10.0", "content"), recursive: true);

        Assert.True(Cooks());
        Assert.True(File.Exists(Game("bin", "Debug", "net10.0", "content", "content.manifest")));
    }

    /// <summary>A cook marks the cache files it uses, so a game that keeps being built keeps them from being trimmed.</summary>
    [Fact]
    public void Content_last_cooked_over_an_hour_ago_is_cooked_again()
    {
        Assert.True(Cooks());

        // Both of the build's own files are as an hour-old cook left them, the list of inputs before its mark.
        File.SetLastWriteTime(Game("obj", "Debug", "net10.0", "super-cook.inputs"), DateTime.Now.AddMinutes(-62));
        File.SetLastWriteTime(Game("obj", "Debug", "net10.0", "super-cook.done"), DateTime.Now.AddMinutes(-61));

        Assert.True(Cooks());
        Assert.False(Cooks());
    }

    [Fact]
    public void Content_with_an_error_is_cooked_in_every_build_and_says_so_each_time()
    {
        File.WriteAllText(Game("content", "rock.json"), "{ \"weight\": ");

        var first = Build();
        var second = Build();

        Assert.Contains("error SUPER001", first);
        Assert.Contains("error SUPER001", second);
    }

    /// <summary>Runs the target, and says whether it started the cook tool.</summary>
    private bool Cooks()
    {
        var output = Build();
        var cooked = output.Contains("Cooked ", StringComparison.Ordinal);
        var skipped = output.Contains("Skipping target \"SuperCook\"", StringComparison.Ordinal);

        Assert.True(cooked != skipped, output);
        Assert.Contains("0 Error(s)", output);

        return cooked;
    }

    private string Build()
    {
        return Dotnet(folder.FullName, "msbuild", "Game.csproj", "-t:SuperCook", "-nologo", "-v:n").Output;
    }

    /// <summary>
    /// Runs dotnet in a test game's folder, with the cook's cache in its <c>cache</c> folder, and returns its exit code
    /// and everything it printed.
    /// </summary>
    internal static (int ExitCode, string Output) Dotnet(string game, params string[] arguments)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = game,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };

        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        // A build node left running would hold the output's pipe open, and the cook mustn't touch the real cache.
        start.Environment["MSBUILDDISABLENODEREUSE"] = "1";
        start.Environment["DOTNET_CLI_UI_LANGUAGE"] = "en";
        start.Environment["SUPER_CACHE"] = Path.Combine(game, "cache");
        start.Environment.Remove("SUPER_COOK_TIMINGS");
        start.Environment.Remove("SUPER_COOK_VERBOSE");

        using var process = Process.Start(start)!;
        var errors = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();

        return (process.ExitCode, output + errors.Result);
    }

    private string Game(params string[] parts)
    {
        return Path.Combine([folder.FullName, .. parts]);
    }

    /// <summary>The cook tool as this build made it, in the same configuration as these tests.</summary>
    internal static string CookTool()
    {
        var configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
        var tool = Path.Combine(ProjectGraphTests.RepositoryRoot(), "tools", "Super.Cook.Tool", "bin", configuration, "net10.0", "super-cook.dll");

        Assert.True(File.Exists(tool), $"{tool} isn't built.");

        return tool;
    }
}
