using Microsoft.Extensions.DependencyInjection;
using Super.Testing;

namespace Super.Tests;

public class ContentCheckTests
{
    public record Item(string Id, int Power);

    public record Recipe(string Id, Ref<Item> Makes);

    public record Bell(string Id, Curve Swing);

    public record Rope(string Id, Ref<Bell> Rings);

    /// <summary>Loads the recipes before the items they name.</summary>
    private sealed class Smithy(Content content) : IGame
    {
        private readonly Catalog<Recipe> _recipes = content.LoadAll<Recipe>("recipes");

        public void Load() => content.LoadAll<Item>("items");

        public void Update(GameTime time) => throw new InvalidOperationException("A check plays no ticks.");

        public void Draw(View view) => throw new InvalidOperationException($"A check draws nothing, not even {_recipes.Count} recipes.");
    }

    private sealed class NeedsAxe(Content content) : IGame
    {
        public void Load()
        {
            _ = content.LoadAll<Item>("items")["axe"];
            content.LoadAll<Recipe>("recipes");
        }

        public void Update(GameTime time)
        {
        }

        public void Draw(View view)
        {
        }
    }

    private sealed class OnlyRecipes(Content content) : IGame
    {
        public void Load() => content.LoadAll<Recipe>("recipes");

        public void Update(GameTime time)
        {
        }

        public void Draw(View view)
        {
        }
    }

    private sealed class Tower(Content content) : IGame
    {
        public void Load()
        {
            content.LoadAll<Bell>("bells");
            content.LoadAll<Rope>("ropes");
        }

        public void Update(GameTime time)
        {
        }

        public void Draw(View view)
        {
        }
    }

    [Fact]
    public void Right_content_passes_and_says_what_was_checked()
    {
        var (code, output, errors) = Check<Smithy>(new MemoryContent
        {
            ["items/axe.json"] = """{ "id": "axe", "power": 3 }""",
            ["recipes/axe.json"] = """{ "id": "axe", "makes": "axe" }""",
        });

        Assert.Equal(0, code);
        Assert.Equal(["No mistakes in items, recipes."], output);
        Assert.Empty(errors);
    }

    [Fact]
    public void One_run_lists_the_mistakes_of_every_catalog()
    {
        var (code, output, errors) = Check<Smithy>(new MemoryContent
        {
            ["items/axe.json"] = "{\n  \"id\": \"axe\",\n  \"power\": \"much\"\n}",
            ["items/saw.json"] = """{ "id": "saw", "power": 2 }""",
            ["recipes/axe.json"] = """{ "id": "axe", "makes": "axe" }""", // The axe is there, only wrong, so this is no second mistake.
            ["recipes/bow.json"] = """{ "id": "bow", "makes": "bow" }""",
            ["recipes/cup.json"] = """{ "id": "cup" }""",
        });

        Assert.Equal(1, code);
        Assert.Equal(
            [
                "recipes/cup.json:1: makes is missing",
                "items/axe.json:3: power must be a number",
                "recipes/bow.json:1: makes points at bow, but there is no Item called that",
            ],
            output);
        Assert.Empty(errors);
    }

    [Fact]
    public void A_record_that_refuses_its_own_value_gives_one_mistake_and_not_one_for_each_reference_to_it()
    {
        var (code, output, _) = Check<Tower>(new MemoryContent
        {
            ["bells/big.json"] = """{ "id": "big", "swing": { "keys": [{ "time": 1, "value": 0 }, { "time": 0, "value": 1 }] } }""",
            ["ropes/long.json"] = """{ "id": "long", "rings": "big" }""",
        });

        Assert.Equal(1, code);
        Assert.StartsWith("bells/big.json", Assert.Single(output));
    }

    [Fact]
    public void A_reference_to_a_catalog_the_game_never_loads_is_a_mistake()
    {
        var (code, output, _) = Check<OnlyRecipes>(new MemoryContent { ["recipes/axe.json"] = """{ "id": "axe", "makes": "axe" }""" });

        Assert.Equal(1, code);
        Assert.Equal(["recipes/axe.json:1: makes points at axe, but no Item was loaded"], output);
    }

    [Fact]
    public void A_game_that_cannot_go_on_without_a_broken_record_still_gets_its_mistakes_listed()
    {
        var (code, output, errors) = Check<NeedsAxe>(new MemoryContent
        {
            ["items/axe.json"] = """{ "id": "axe" }""",
            ["recipes/axe.json"] = """{ "id": "axe" }""",
        });

        Assert.Equal(1, code);
        Assert.Equal(["items/axe.json:1: power is missing"], output);
        Assert.Equal(
            ["The game stopped while it was loading, so what it loads after that wasn't checked and the schemas weren't written: "
                + "KeyNotFoundException: There is nothing called axe in content/items."],
            errors);
    }

    [Fact]
    public void A_model_the_code_names_and_the_content_lacks_is_a_mistake()
    {
        var (code, output, errors) = Check<Statue>(new MemoryContent());

        Assert.Equal(1, code);
        Assert.Contains("statue.glb", Assert.Single(output), StringComparison.Ordinal);
        Assert.EndsWith("the last problem above", Assert.Single(errors), StringComparison.Ordinal);
    }

    private sealed class Statue(Content content) : IGame
    {
        public void Load() => content.Model("statue.glb");

        public void Update(GameTime time)
        {
        }

        public void Draw(View view)
        {
        }
    }

    public record Fussy(string Id, int Power)
    {
        public int Doubled { get; } = Power < 10 ? Power * 2 : throw new InvalidOperationException("Too strong.");
    }

    private sealed class Arena(Content content) : IGame
    {
        public void Load()
        {
            content.LoadAll<Fussy>("fighters");
            content.LoadAll<Item>("items");
        }

        public void Update(GameTime time)
        {
        }

        public void Draw(View view)
        {
        }
    }

    [Fact]
    public void An_error_in_a_record_s_own_code_names_its_file_and_hides_no_other_mistake()
    {
        var (code, output, errors) = Check<Arena>(new MemoryContent
        {
            ["fighters/ann.json"] = """{ "id": "ann" }""",
            ["fighters/bo.json"] = """{ "id": "bo", "power": 20 }""",
            ["items/axe.json"] = """{ "id": "axe" }""",
        });

        Assert.Equal(1, code);
        Assert.Equal(
            ["fighters/ann.json:1: power is missing", "fighters/bo.json: InvalidOperationException: Too strong.", "items/axe.json:1: power is missing"],
            output);
        Assert.Empty(errors);
    }

    [Fact]
    public void A_missing_folder_is_one_mistake_and_not_one_for_each_reference_into_it()
    {
        var (code, output, _) = Check<Smithy>(new MemoryContent
        {
            ["recipes/axe.json"] = """{ "id": "axe", "makes": "axe" }""",
            ["recipes/bow.json"] = """{ "id": "bow", "makes": "bow" }""",
        });

        Assert.Equal(1, code);
        Assert.Equal(["content/items: there is no such folder"], output);
    }

    private sealed class Hall(Content content, InnerGames inner) : IGame
    {
        public void Load()
        {
            inner.Start<Smithy>(new InnerGameOptions(64, 64));
            content.LoadAll<Fussy>("fighters");
        }

        public void Update(GameTime time)
        {
        }

        public void Draw(View view)
        {
        }
    }

    [Fact]
    public void An_inner_game_s_content_is_checked_too()
    {
        var files = new MemoryContent
        {
            ["fighters/ann.json"] = """{ "id": "ann" }""",
            ["items/axe.json"] = """{ "id": "axe" }""",
            ["recipes/axe.json"] = """{ "id": "axe" }""",
        };

        var (code, output, errors) = Check<Hall>(files);

        Assert.Equal(1, code);
        Assert.Equal(["recipes/axe.json:1: makes is missing", "items/axe.json:1: power is missing", "fighters/ann.json:1: power is missing"], output);
        Assert.Empty(errors);

        files["fighters/ann.json"] = """{ "id": "ann", "power": 1 }""";
        files["items/axe.json"] = """{ "id": "axe", "power": 1 }""";
        files["recipes/axe.json"] = """{ "id": "axe", "makes": "axe" }""";
        Assert.Equal(["No mistakes in fighters, items, recipes."], Check<Hall>(files).Output);
    }

    [Fact]
    public void Schemas_that_cannot_be_written_are_no_mistake_in_the_content()
    {
        using var game = new LiveReloadTests.TempGame(dev: true);
        File.WriteAllText(Path.Combine(game.Sources, ".schemas"), "A file where the folder should go.");

        var (code, output, errors) = Check<Armory>(game.Folder);

        Assert.Equal(0, code);
        Assert.Equal(["No mistakes in items."], output);
        Assert.StartsWith("The schemas couldn't be written: ", Assert.Single(errors), StringComparison.Ordinal);
    }

    [Fact]
    public void A_check_writes_the_schemas_into_the_sources()
    {
        using var game = new LiveReloadTests.TempGame(dev: true);

        var (code, _, _) = Check<Armory>(game.Folder);

        Assert.Equal(0, code);
        Assert.Contains("\"power\"", File.ReadAllText(Path.Combine(game.Sources, ".schemas", "items.schema.json")), StringComparison.Ordinal);
    }

    private sealed class Armory(Content content) : IGame
    {
        public void Load() => content.LoadAll<Item>("items");

        public void Update(GameTime time)
        {
        }

        public void Draw(View view)
        {
        }
    }

    private sealed class Clumsy(Content content) : IGame, IDisposable
    {
        public void Load() => content.LoadAll<Item>("items");

        public void Update(GameTime time)
        {
        }

        public void Draw(View view)
        {
        }

        public void Dispose() => throw new InvalidOperationException("Nothing was drawn.");
    }

    [Fact]
    public void A_game_that_fails_to_close_has_no_mistake_in_its_content()
    {
        using var game = new LiveReloadTests.TempGame(dev: true);

        var (code, output, errors) = Check<Clumsy>(game.Folder);

        Assert.Equal(0, code);
        Assert.Equal(["No mistakes in items."], output);
        Assert.Equal(["The content was checked, but closing the game failed: InvalidOperationException: Nothing was drawn."], errors);
        Assert.True(File.Exists(Path.Combine(game.Sources, ".schemas", "items.schema.json")));
    }

    internal static (int Code, string[] Output, string[] Errors) Check<TGame>(IContentFiles files)
        where TGame : class, IGame
    {
        var output = new StringWriter();
        var errors = new StringWriter();
        int code = ContentCheck.Run<TGame>(
            new GameOptions(), GameArguments.Parse(["--check-content"]), services => services.AddSingleton(files), output, errors);
        return (code, Lines(output), Lines(errors));
    }

    private static string[] Lines(StringWriter text) => text.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
}
