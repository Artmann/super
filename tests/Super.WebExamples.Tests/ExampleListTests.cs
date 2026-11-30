namespace Super.WebExamples.Tests;

public class ExampleListTests
{
    private const string Readme = """
        # Super

        | Library | What it does |
        |---|---|
        | [Super](src/Super) | The engine |

        | Example | What it shows |
        |---|---|
        | [Cove](examples/Cove) | Waves on a beach |
        | [Anvil](examples/Anvil) | A forge, built in [the guide](docs/guides/forge.md) with `Spawn` |
        """;

    [Fact]
    public void Descriptions_reads_the_examples_table_in_its_order_and_skips_other_tables()
    {
        var descriptions = ExampleList.Descriptions(Readme.ReplaceLineEndings("\r\n"));

        Assert.Equal(["Cove", "Anvil"], descriptions.Keys);
        Assert.Equal("Waves on a beach", descriptions["Cove"]);
        Assert.Equal("A forge, built in [the guide](docs/guides/forge.md) with `Spawn`", descriptions["Anvil"]);
    }

    [Fact]
    public void Find_lists_projects_in_the_readme_order_then_the_unlisted_ones_by_name()
    {
        using var root = new TempFolder();
        root.Write("README.md", Readme);
        root.Write("examples/Anvil/Anvil.csproj", "<Project />");
        root.Write("examples/Cove/Cove.csproj", "<Project />");
        root.Write("examples/Zinc/Zinc.csproj", "<Project />");
        root.Write("examples/Bell/Bell.csproj", "<Project />");
        root.Write("examples/Shared/Flicker.cs", "");

        var examples = ExampleList.Find(root.Path);

        Assert.Equal(["Cove", "Anvil", "Bell", "Zinc"], examples.Select(example => example.Name));
        Assert.Equal("Waves on a beach", examples[0].Description);
        Assert.Equal("", examples[2].Description);
        Assert.Equal(Path.Combine(root.Path, "examples", "Cove", "Cove.csproj"), examples[0].Project);
    }
}
