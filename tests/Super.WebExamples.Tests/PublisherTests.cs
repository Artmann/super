using System.Diagnostics;
using System.Xml.Linq;

namespace Super.WebExamples.Tests;

public class PublisherTests
{
    [Fact]
    public void Traversal_lists_every_project_once()
    {
        var project = XDocument.Parse(Traversal.Of([@"C:\Code\examples\Cove\Cove.csproj", @"C:\Code\R&D\Anvil.csproj"]));

        var listed = project.Descendants("Example").Select(example => (string?)example.Attribute("Include"));
        Assert.Equal([@"C:\Code\examples\Cove\Cove.csproj", @"C:\Code\R&D\Anvil.csproj"], listed);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void Traversal_trims_once_and_publishes_in_full_only_the_first_example_of_each_runtime()
    {
        using var folder = new TempFolder();
        var cove = StandIn(folder, "Cove", runtime: "11");
        var anvil = StandIn(folder, "Anvil", runtime: "11");
        var forge = StandIn(folder, "Forge", runtime: "22");
        var kiln = StandIn(folder, "Kiln", runtime: "22");

        var output = RunTraversal(folder, [cove, anvil, forge, kiln], "-p:SuperSharedTrim=list.txt", "-p:SuperSharedRuntime=true");

        Assert.Equal(["Trimmed by Cove"], Said(output, "Trimmed by "));
        Assert.Equal(["Published Cove", "Published Forge"], Said(output, "Published "));
        // The others' pages are made from those two, each with its own content.
        Assert.Equal(["Content of Anvil", "Content of Kiln"], Said(output, "Content of "));
        // What the build printed is what tells the publisher who shares a runtime with whom.
        var runtimes = new SharedRuntimes();
        foreach (var line in output)
        {
            runtimes.Note(line);
        }

        var examples = new[] { cove, anvil, forge, kiln }.Select(project => new Example(Path.GetFileNameWithoutExtension(project), project, "")).ToList();
        Assert.Equal(["Cove", "Cove", "Forge", "Forge"], examples.Select(example => runtimes.Lead(example, examples)?.Name));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void Traversal_publishes_every_example_in_full_when_runtimes_arent_shared()
    {
        using var folder = new TempFolder();
        var cove = StandIn(folder, "Cove", runtime: "11");
        var anvil = StandIn(folder, "Anvil", runtime: "11");

        var trimmedTogether = RunTraversal(folder, [cove, anvil], "-p:SuperSharedTrim=list.txt", "-p:SuperSharedRuntime=false");
        var eachItsOwn = RunTraversal(folder, [cove, anvil]);

        Assert.Equal(["Trimmed by Cove"], Said(trimmedTogether, "Trimmed by "));
        Assert.Equal(["Published Anvil", "Published Cove"], Said(trimmedTogether, "Published "));
        Assert.Empty(Said(eachItsOwn, "Trimmed by "));
        Assert.Equal(["Published Anvil", "Published Cove"], Said(eachItsOwn, "Published "));
        Assert.Empty(Said(trimmedTogether, "Content of "));
    }

    [Fact]
    public void Lead_is_null_for_an_example_the_build_said_nothing_about()
    {
        var cove = new Example("Cove", @"C:\Code\examples\Cove\Cove.csproj", "");
        var anvil = new Example("Anvil", @"C:\Code\examples\Anvil\Anvil.csproj", "");
        var runtimes = new SharedRuntimes();
        runtimes.Note(@"  Runtime -1234 C:\Code\examples\Cove\Cove.csproj");
        runtimes.Note(@"  Cove -> C:\Code\examples\Cove\bin\Cove.dll");

        Assert.Null(runtimes.Lead(anvil, [cove, anvil]));
        Assert.Equal(cove, runtimes.Lead(cove, [anvil, cove]));
        Assert.Null(runtimes.Lead(cove, [anvil]));
    }

    /// <summary>
    /// A project with the targets the traversal calls on an example, each saying that it ran, so a test sees what
    /// the traversal asks of which example without a real publish.
    /// </summary>
    private static string StandIn(TempFolder folder, string name, string runtime) => folder.Write($"{name}/{name}.proj", $"""
        <Project>
          <Target Name="SuperTrimInputs" Returns="@(Input)">
            <ItemGroup>
              <Input Include="$(MSBuildProjectFullPath)" SuperTrim="Settings" Runtime="{runtime}" />
              <Input Include="$(MSBuildProjectDirectory)\{name}.dll" SuperTrim="Assembly" />
            </ItemGroup>
          </Target>
          <Target Name="SuperSharedTrim">
            <Message Importance="high" Text="Trimmed by {name}" />
          </Target>
          <Target Name="SuperWebContent">
            <Message Importance="high" Text="Content of {name}" />
          </Target>
          <Target Name="Publish">
            <Message Importance="high" Text="Published {name}" />
          </Target>
        </Project>
        """);

    private static List<string> RunTraversal(TempFolder folder, IReadOnlyCollection<string> projects, params string[] properties)
    {
        var traversal = folder.Write("Examples.proj", Traversal.Of(projects));
        var start = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, WorkingDirectory = folder.Path };
        foreach (var argument in (string[])["msbuild", traversal, "-t:Publish", "-nologo", "-v:m", .. properties])
        {
            start.ArgumentList.Add(argument);
        }

        // A build node left running would hold the output's pipe open.
        start.Environment["MSBUILDDISABLENODEREUSE"] = "1";
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEnd().Split('\n').Select(line => line.Trim()).ToList();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, string.Join(Environment.NewLine, output));
        return output;
    }

    /// <summary>The lines that start with <paramref name="what"/>, sorted, since examples build side by side.</summary>
    private static IEnumerable<string> Said(IEnumerable<string> output, string what) =>
        output.Where(line => line.StartsWith(what, StringComparison.Ordinal)).Order(StringComparer.Ordinal);

    [Fact]
    public void Traversal_restores_every_project_as_one_graph()
    {
        var project = XDocument.Parse(Traversal.Of([@"C:\Code\examples\Cove\Cove.csproj", @"C:\Code\R&D\Anvil.csproj"]));

        Assert.Equal(@"C:\Code\examples\Cove\Cove.csproj;C:\Code\R&D\Anvil.csproj",
            project.Descendants("RestoreGraphProjectInput").Single().Value);
        Assert.Equal(@"$(MSBuildToolsPath)\NuGet.targets", (string?)project.Descendants("Import").Single().Attribute("Project"));
        Assert.DoesNotContain(project.Descendants("Target"), target => (string?)target.Attribute("Name") == "Restore");
    }

    [Fact]
    public void Mirror_links_new_and_changed_files_and_deletes_the_ones_gone()
    {
        using var folder = new TempFolder();
        var bundle = Path.Combine(folder.Path, "bundle");
        var page = Path.Combine(folder.Path, "page");
        folder.Write("bundle/.stamp", "");
        folder.Write("bundle/index.html", "<p>new</p>");
        folder.Write("bundle/_framework/Cove.wasm", "wasm");
        var old = folder.Write("page/index.html", "<p>old</p>");
        folder.Write("page/_framework/Gone.wasm", "gone");
        // The old page is the same size as the new one, so only its earlier time tells them apart, as it would after
        // a real publish.
        File.SetLastWriteTimeUtc(old, File.GetLastWriteTimeUtc(old).AddMinutes(-1));

        PageMirror.Mirror(bundle, page);

        var files = Directory.GetFiles(page, "*", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(page, file).Replace('\\', '/'))
            .Order(StringComparer.Ordinal);
        Assert.Equal(["_framework/Cove.wasm", "index.html"], files);
        Assert.Equal("<p>new</p>", File.ReadAllText(Path.Combine(page, "index.html")));
        Assert.Equal("wasm", File.ReadAllText(Path.Combine(page, "_framework", "Cove.wasm")));
    }

    [Fact]
    public void Mirror_leaves_a_file_with_the_same_size_and_time_alone()
    {
        using var folder = new TempFolder();
        var bundle = Path.Combine(folder.Path, "bundle");
        var page = Path.Combine(folder.Path, "page");
        var source = folder.Write("bundle/content/rock", "rock");
        var target = folder.Write("page/content/rock", "ROCK");
        File.SetLastWriteTimeUtc(target, File.GetLastWriteTimeUtc(source));

        PageMirror.Mirror(bundle, page);

        Assert.Equal("ROCK", File.ReadAllText(target));
    }

    [Fact]
    public void WhatWentWrong_keeps_the_lines_about_the_example_and_every_error()
    {
        var cove = new Example("Cove", @"C:\Code\examples\Cove\Cove.csproj", "");
        string[] output =
        [
            @"  Anvil -> bin\Release\net10.0\browser-wasm\publish\ (serve this folder; see docs/web.md)",
            @"ILLink.targets(103,5): error NETSDK1144: Optimizing assemblies for size failed. [C:\Code\examples\Cove\Cove.csproj]",
            @"C:\Code\src\Super\World.cs(3,1): error CS1002: ; expected [C:\Code\src\Super\Super.csproj]",
            @"Cove.cs(9,1): warning CS0168: unused [c:\code\examples\cove\cove.csproj]",
            @"C:\Code\src\Super\World.cs(3,1): error CS1002: ; expected [C:\Code\src\Super\Super.csproj]",
        ];

        var lines = PublishFailures.WhatWentWrong(output, cove).ToList();

        Assert.Equal([output[1], output[2], output[3]], lines);
    }

    [Fact]
    public void ItsErrors_gives_the_errors_of_the_examples_own_project_once_without_its_path()
    {
        var cove = new Example("Cove", @"C:\Code\examples\Cove\Cove.csproj", "");
        string[] output =
        [
            @"Super.targets(110,5): error : Cove uses physics. [C:\Code\examples\Cove\Cove.csproj]",
            @"Super.targets(110,5): error : Anvil uses physics. [C:\Code\examples\Anvil\Anvil.csproj]",
            @"C:\Code\src\Super\World.cs(3,1): error CS1002: ; expected [C:\Code\src\Super\Super.csproj]",
            @"Cove.cs(9,1): warning CS0168: unused [C:\Code\examples\Cove\Cove.csproj]",
            @"  Super.targets(110,5): error : Cove uses physics. [C:\Code\examples\Cove\Cove.csproj]  ",
        ];

        var errors = PublishFailures.ItsErrors(output, cove).ToList();

        Assert.Equal(["Super.targets(110,5): error : Cove uses physics."], errors);
    }
}
