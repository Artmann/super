using System.Xml.Linq;

namespace Super.WebExamples.Tests;

public class PublisherTests
{
    [Fact]
    public void Traversal_lists_every_project_once_and_publishes_them_side_by_side()
    {
        var project = XDocument.Parse(Publisher.Traversal([@"C:\Code\examples\Cove\Cove.csproj", @"C:\Code\R&D\Anvil.csproj"]));

        var listed = project.Descendants("Example").Select(example => (string?)example.Attribute("Include"));
        Assert.Equal([@"C:\Code\examples\Cove\Cove.csproj", @"C:\Code\R&D\Anvil.csproj"], listed);
        var publish = project.Descendants("Target").Single(target => (string?)target.Attribute("Name") == "Publish")
            .Elements("MSBuild").Single(call => (string?)call.Attribute("Targets") == "Publish");
        Assert.Equal("@(Example)", (string?)publish.Attribute("Projects"));
        Assert.Equal("true", (string?)publish.Attribute("BuildInParallel"));
        Assert.Equal("true", (string?)publish.Attribute("ContinueOnError"));
    }

    [Fact]
    public void Traversal_trims_every_example_together_before_publishing_them()
    {
        var project = XDocument.Parse(Publisher.Traversal([@"C:\Code\examples\Cove\Cove.csproj", @"C:\Code\R&D\Anvil.csproj"]));

        var steps = project.Descendants("Target").Single(target => (string?)target.Attribute("Name") == "Publish")
            .Elements("MSBuild").Select(call => (string?)call.Attribute("Targets")).ToList();
        Assert.Equal(["SuperTrimInputs", "SuperSharedTrim", "Publish"], steps);
    }

    [Fact]
    public void Traversal_restores_every_project_as_one_graph()
    {
        var project = XDocument.Parse(Publisher.Traversal([@"C:\Code\examples\Cove\Cove.csproj", @"C:\Code\R&D\Anvil.csproj"]));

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

        var lines = Publisher.WhatWentWrong(output, cove).ToList();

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

        var errors = Publisher.ItsErrors(output, cove).ToList();

        Assert.Equal(["Super.targets(110,5): error : Cove uses physics."], errors);
    }
}
