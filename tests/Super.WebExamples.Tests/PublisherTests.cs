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
        var publish = project.Descendants("Target").Single(target => (string?)target.Attribute("Name") == "Publish").Element("MSBuild")!;
        Assert.Equal("true", (string?)publish.Attribute("BuildInParallel"));
        Assert.Equal("true", (string?)publish.Attribute("ContinueOnError"));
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
}
