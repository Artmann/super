using Microsoft.Extensions.DependencyInjection;
using Super.Testing;

namespace Super.Tests;

public class ContentRuleTests
{
    public record Part(int Count, string Note = "");

    public record Tool(
        string Id, float Weight = 0f, Part[]? Cost = null, Dictionary<string, Part>? Spares = null, Ref<Tool>? Better = null);

    /// <summary>A rule written in the test.</summary>
    private sealed class Rule(Action<Tool, RecordProblems> check) : IContentRule<Tool>
    {
        public void Check(Tool record, RecordProblems problems) => check(record, problems);
    }

    /// <summary>A game that only loads, as the test says.</summary>
    private sealed class Loads(Content content, InnerGames inner, Action<Content, InnerGames> load) : IGame
    {
        public void Load() => load(content, inner);

        public void Update(GameTime time)
        {
        }

        public void Draw(View view)
        {
        }
    }

    [Fact]
    public void A_broken_rule_is_a_mistake_on_the_field_s_line_and_the_rest_pass()
    {
        var (code, output, errors) = CheckRule(
            new MemoryContent
            {
                ["tools/axe.json"] = "{\n  \"id\": \"axe\",\n  // Too light.\n  \"weight\": 0\n}",
                ["tools/saw.json"] = """{ "id": "saw", "weight": 2 }""",
            },
            Weighs);

        Assert.Equal(1, code);
        Assert.Equal(["tools/axe.json:4: weight must be more than 0"], output);
        Assert.Empty(errors);
    }

    [Fact]
    public void Content_that_follows_the_rules_passes()
    {
        var (code, output, errors) = CheckRule(new MemoryContent { ["tools/saw.json"] = """{ "id": "saw", "weight": 2 }""" }, Weighs);

        Assert.Equal(0, code);
        Assert.Equal(["No mistakes in tools."], output);
        Assert.Empty(errors);
    }

    [Theory]
    [InlineData("Weight", "3: weight is wrong")]
    [InlineData("weight", "3: weight is wrong")]
    [InlineData("Cost", "4: cost is wrong")]
    [InlineData("Cost[1]", "6: cost[1] is wrong")]
    [InlineData("Cost[1].Count", "7: cost[1].count is wrong")]
    [InlineData("Cost[1].Note", "6: cost[1].note is wrong")] // Not in the file, so it's at what it belongs in.
    [InlineData("Cost[2].Count", "4: cost[2].count is wrong")]
    [InlineData("Spares[Edge].Count", "12: spares.Edge.count is wrong")] // A key is the file's own word.
    [InlineData("Spares[models/axe.glb].Count", "13: spares.models/axe.glb.count is wrong")]
    [InlineData("Spares[none]", "10: spares.none is wrong")]
    [InlineData("Better", "1: better is wrong")]
    public void A_field_is_found_by_its_path(string field, string expected)
    {
        const string Axe = """
            {
              "id": "axe",
              "weight": 1,
              "cost": [
                { "count": 1 },
                {
                  "count": 2
                },
              ],
              "spares": {
                "edge": { "count": 1 },
                "Edge": { "count": 2 },
                "models/axe.glb": { "count": 3 }
              }
            }
            """;

        var (_, output, errors) = CheckRule(new MemoryContent { ["tools/axe.json"] = Axe }, (_, problems) => problems.Add(field, "is wrong"));

        Assert.Empty(errors);
        Assert.Equal([$"tools/axe.json:{expected}"], output);
    }

    [Fact]
    public void A_problem_with_the_whole_record_is_one_line_where_the_record_starts()
    {
        var (_, output, _) = CheckRule(
            new MemoryContent { ["tools/axe.json"] = "// An axe.\n{ \"id\": \"axe\" }" },
            (_, problems) => problems.Add("nothing makes this\nor sells it"));

        Assert.Equal(["tools/axe.json:2: nothing makes this or sells it"], output);
    }

    [Fact]
    public void A_fix_is_the_line_under_its_problem()
    {
        var (code, output, errors) = CheckRule(
            new MemoryContent
            {
                ["tools/axe.json"] = "{\n  \"id\": \"axe\",\n  \"weight\": 0\n}",
                ["tools/saw.json"] = """{ "id": "saw" }""",
            },
            (tool, problems) =>
            {
                problems.Add("Weight", "must be more than 0", fix: $"weigh {tool.Id}");
                problems.Add("Cost", "is missing");
            });

        Assert.Equal(1, code);
        Assert.Equal(
            [
                "tools/axe.json:3: weight must be more than 0",
                "    fix: weigh axe",
                "tools/axe.json:1: cost is missing",
                "tools/saw.json:1: weight must be more than 0",
                "    fix: weigh saw",
                "tools/saw.json:1: cost is missing",
            ],
            output);
        Assert.Empty(errors);
    }

    [Theory]
    [InlineData("weigh it\nand write that down")]
    [InlineData("weigh it\r\nand write that down")]
    public void A_fix_of_many_lines_becomes_one(string fix)
    {
        var (_, output, _) = CheckRule(
            new MemoryContent { ["tools/axe.json"] = """{ "id": "axe" }""" },
            (_, problems) => problems.Add("Weight", "must be more than 0", fix));

        Assert.Equal(["tools/axe.json:1: weight must be more than 0", "    fix: weigh it and write that down"], output);
    }

    [Fact]
    public void A_blank_fix_is_the_rule_s_mistake()
    {
        var (code, output, errors) = CheckRule(
            new MemoryContent { ["tools/axe.json"] = """{ "id": "axe" }""" },
            (_, problems) => problems.Add("Weight", "must be more than 0", fix: " "));

        Assert.Equal(1, code);
        Assert.Empty(output);
        Assert.StartsWith("The rule Rule failed on tools/axe.json: ArgumentException: ", Assert.Single(errors), StringComparison.Ordinal);
    }

    [Fact]
    public void A_fix_is_no_problem_of_its_own_and_repeats_only_with_its_problem()
    {
        Content? game = null;
        var files = new MemoryContent { ["tools/axe.json"] = """{ "id": "axe" }""", ["tools/saw.json"] = """{ "id": "saw" }""" };

        var (_, output, _) = Check(files, (content, _) =>
        {
            game = content;
            var tools = content.LoadAll<Tool>("tools");
            var rule = new Rule((_, problems) => problems.Add("Weight", "must be more than 0", fix: "weigh it"));
            tools.AddRule(rule);
            tools.AddRule(rule);
        });

        // Two rules on two tools. Each problem prints once, and the two that differ keep the fix they share.
        Assert.Equal(4, game!.Data.Mistakes.Found.Count);
        Assert.Equal(
            [
                "tools/axe.json:1: weight must be more than 0",
                "    fix: weigh it",
                "tools/saw.json:1: weight must be more than 0",
                "    fix: weigh it",
            ],
            output);
    }

    [Theory]
    [InlineData("Wieght", "Tool has no field Wieght. (Parameter 'path')")]
    [InlineData("Weight.Count", "Tool has no field Weight.Count. (Parameter 'path')")]
    [InlineData("Weight[0]", "Tool has no field Weight[0]. (Parameter 'path')")]
    [InlineData("Cost[x]", "Tool has no field Cost[x]. (Parameter 'path')")]
    [InlineData("Spares.Edge", "Tool has no field Spares.Edge. (Parameter 'path')")]
    [InlineData("Cost[]", "Cost[] isn't the path of a field, such as Cost[1].Count. (Parameter 'path')")]
    public void A_field_the_record_lacks_is_the_rule_s_mistake_and_not_the_content_s(string field, string expected)
    {
        var (code, output, errors) = CheckRule(
            new MemoryContent { ["tools/axe.json"] = """{ "id": "axe" }""", ["tools/saw.json"] = """{ "id": "saw" }""" },
            (_, problems) => problems.Add(field, "is wrong"));

        Assert.Equal(1, code);
        Assert.Empty(output);
        Assert.Equal([$"The rule Rule failed on tools/axe.json and 1 more: ArgumentException: {expected}"], errors);
    }

    [Fact]
    public void A_rule_that_fails_on_one_record_still_checks_the_others()
    {
        var (code, output, errors) = CheckRule(
            new MemoryContent
            {
                ["tools/axe.json"] = """{ "id": "axe" }""",
                ["tools/saw.json"] = """{ "id": "saw" }""",
            },
            (tool, problems) =>
            {
                if (tool.Id == "axe")
                {
                    throw new InvalidOperationException("Oh no.");
                }

                Weighs(tool, problems);
            });

        Assert.Equal(1, code);
        Assert.Equal(["tools/saw.json:1: weight must be more than 0"], output);
        Assert.Equal(["The rule Rule failed on tools/axe.json: InvalidOperationException: Oh no."], errors);
    }

    [Fact]
    public void A_rule_checks_the_right_records_of_its_catalog_and_can_look_in_others()
    {
        var files = new MemoryContent
        {
            ["tools/axe.json"] = """{ "id": "axe", "weight": "much" }""",
            ["tools/saw.json"] = """{ "id": "saw" }""",
            ["more/awl.json"] = """{ "id": "awl", "weight": 1 }""",
        };

        var (code, output, errors) = Check(files, (content, _) =>
        {
            Catalog<Tool>? more = null;
            // Added first, yet it can look in a catalog that loads later.
            content.LoadAll<Tool>("tools").AddRule(new Rule((_, problems) =>
                problems.Add($"loses to one of {more!["awl"].Weight} kg")));
            more = content.LoadAll<Tool>("more");
        });

        Assert.Equal(1, code);
        Assert.Equal(["tools/axe.json:1: weight must be a number", "tools/saw.json:1: loses to one of 1 kg"], output);
        Assert.Empty(errors);
    }

    [Theory]
    [InlineData("""{ "id": "saw", "better": "awl" }""", "tools/saw.json:1: better points at awl, but there is no Tool called that")] // Nowhere.
    [InlineData("""{ "id": "saw", "better": "axe" }""", "tools/axe.json:1: weight must be a number")] // Left out.
    public void A_lookup_that_fails_for_another_mistake_does_not_blame_the_rule(string saw, string mistake)
    {
        bool broken = mistake.StartsWith("tools/axe.json", StringComparison.Ordinal);
        string axe = broken ? """{ "id": "axe", "weight": "much" }""" : """{ "id": "axe" }""";

        var (code, output, errors) = Check(new MemoryContent { ["tools/axe.json"] = axe, ["tools/saw.json"] = saw }, LooksUpBetter);

        Assert.Equal(1, code);
        Assert.Equal([mistake], output);
        Assert.StartsWith(
            "The rule Rule couldn't check tools/saw.json, probably because of another mistake in the content: KeyNotFoundException: ",
            Assert.Single(errors), StringComparison.Ordinal);
    }

    [Fact]
    public void A_lookup_that_fails_in_right_content_is_the_rule_s_mistake()
    {
        var (_, output, errors) = Check(new MemoryContent { ["tools/axe.json"] = """{ "id": "axe" }""" }, (content, _) =>
        {
            var tools = content.LoadAll<Tool>("tools");
            tools.AddRule(new Rule((_, _) => Assert.Null(tools["awl"])));
        });

        Assert.Empty(output);
        Assert.StartsWith("The rule Rule failed on tools/axe.json: KeyNotFoundException: ", Assert.Single(errors), StringComparison.Ordinal);
    }

    private static void LooksUpBetter(Content content, InnerGames inner)
    {
        var tools = content.LoadAll<Tool>("tools");
        tools.AddRule(new Rule((tool, _) =>
        {
            if (tool.Better is { } better)
            {
                Assert.Null(tools[better]);
            }
        }));
    }

    [Fact]
    public void A_rule_added_by_a_rule_comes_too_late_and_loses_no_mistakes()
    {
        var (_, output, errors) = Check(new MemoryContent { ["tools/axe.json"] = """{ "id": "axe" }""" }, (content, _) =>
        {
            var tools = content.LoadAll<Tool>("tools");
            tools.AddRule(new Rule((tool, problems) =>
            {
                Weighs(tool, problems);
                tools.AddRule(new Rule((_, late) => late.Add("is late")));
            }));
        });

        Assert.Equal(["tools/axe.json:1: weight must be more than 0"], output);
        Assert.Empty(errors);
    }

    private sealed class Never<T> : IContentRule<T>
        where T : notnull
    {
        public void Check(T record, RecordProblems problems) => throw new InvalidOperationException("Never.");
    }

    [Fact]
    public void A_generic_rule_is_named_as_in_the_code()
    {
        var (_, _, errors) = Check(
            new MemoryContent { ["tools/axe.json"] = """{ "id": "axe" }""" },
            (content, _) => content.LoadAll<Tool>("tools").AddRule(new Never<Tool>()));

        Assert.Equal(["The rule Never<Tool> failed on tools/axe.json: InvalidOperationException: Never."], errors);
    }

    [Fact]
    public void An_inner_game_s_rules_check_its_own_content()
    {
        var files = new MemoryContent { ["tools/axe.json"] = """{ "id": "axe" }""" };

        var (code, output, errors) = Check(files, (_, inner) =>
            inner.Start<Loads>(new InnerGameOptions(64, 64), services => services.AddSingleton<Action<Content, InnerGames>>((content, _) =>
                content.LoadAll<Tool>("tools").AddRule(new Rule(Weighs)))));

        Assert.Equal(1, code);
        Assert.Equal(["tools/axe.json:1: weight must be more than 0"], output);
        Assert.Empty(errors);
    }

    [Fact]
    public void Rules_are_left_out_when_the_game_stops_while_loading()
    {
        var (code, output, errors) = Check(new MemoryContent { ["tools/axe.json"] = """{ "id": "axe" }""" }, (content, inner) =>
        {
            var tools = content.LoadAll<Tool>("tools");
            tools.AddRule(new Rule(Weighs));
            _ = tools["saw"];
        });

        Assert.Equal(1, code);
        Assert.Empty(output);
        Assert.Equal(2, errors.Length);
        Assert.Equal("The game's own rules weren't checked either.", errors[1]);
    }

    [Fact]
    public void Play_runs_no_rules()
    {
        int checks = 0;
        var files = new MemoryContent { ["tools/axe.json"] = """{ "id": "axe" }""" };
        Action<Content, InnerGames> load = (content, _) =>
            content.LoadAll<Tool>("tools").AddRule(new Rule((_, _) => checks++));

        using (var run = new GameHost<Loads>(1, 60, services => services.AddSingleton<IContentFiles>(files).AddSingleton(load)))
        {
            run.Tick();
        }

        Assert.Equal(0, checks);
        Check(files, load);
        Assert.Equal(1, checks);
    }

    private static void Weighs(Tool tool, RecordProblems problems)
    {
        if (tool.Weight <= 0f)
        {
            problems.Add(nameof(Tool.Weight), "must be more than 0");
        }
    }

    /// <summary>Checks a game that loads its tools and has one rule.</summary>
    private static (int Code, string[] Output, string[] Errors) CheckRule(MemoryContent files, Action<Tool, RecordProblems> rule) =>
        Check(files, (content, _) =>
            content.LoadAll<Tool>("tools").AddRule(new Rule(rule)));

    private static (int Code, string[] Output, string[] Errors) Check(MemoryContent files, Action<Content, InnerGames> load)
    {
        var output = new StringWriter();
        var errors = new StringWriter();
        int code = ContentCheck.Run<Loads>(
            new GameOptions(), GameArguments.Parse(["--check-content"]),
            services => services.AddSingleton<IContentFiles>(files).AddSingleton(load), output, errors);
        return (code, Lines(output), Lines(errors));
    }

    private static string[] Lines(StringWriter text) => text.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
}
