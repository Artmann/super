using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Numerics;
using System.Text.Json.Nodes;
using Super.Testing;

namespace Super.Tests;

public class FieldAttributeTests
{
    public record Item(
        string Id,
        [Range(0, 10), Unit("hp"), Label("Chop power"), Description("Health taken by one swing.")] int Power = 1,
        [property: Range(0.5, double.PositiveInfinity), Unit("kg")] float? Weight = null,
        [Range(0.0, 1.0, MinimumIsExclusive = true, MaximumIsExclusive = true)] double Chance = 0.5);

    public record Holder(
        string Id,
        ModelRef Model,
        Rig Rig,
        Ref<Item> Item,
        Vector3 Place,
        Curve Fade,
        Spline Path,
        Vector3? Facing = null,
        Ref<Item>? Spare = null,
        Rig? Mount = null);

    public enum Rarity
    {
        Common,
        Rare,
    }

    public record Tool(string Id, [Range(0, 10), Unit("hp")] int Power);

    public record Axe(string Id, int Power) : Tool(Id, Power);

    public record SteelAxe(string Id, int Power) : Axe(Id, Power);

    public record Floats(
        string Id,
        [Range(0.1f, 1f)] float Low = 1f,
        [Range(0.0, 1.0, MinimumIsExclusive = true, MaximumIsExclusive = true)] float Inside = 0.5f);

    public record Lists(
        string Id,
        Ref<Tool>[] Needs,
        IReadOnlyList<ModelRef> Models,
        Dictionary<string, Vector3> Places,
        Vector3[][] Paths,
        Vector3?[]? Gaps = null);

    public record Misused(string Id, [Range(0, 10)] string? Name = null);

    public record MisusedChoice(string Id, [Range(0, 1)] Rarity Rarity = Rarity.Common);

    public record Nested(string Id, Dictionary<string, Misused[]>? Inner = null);

    public record Gear(
        string Id,
        Rarity Rarity,
        [Group("Looks")] ModelRef Model,
        [property: Group("Looks"), Unit("m")] float Size = 1f,
        [ShowIf(nameof(Rarity), Rarity.Rare)] int Glow = 1,
        [property: ShowIf(nameof(Gear.Size), 1, 2.5)] string? Note = null,
        [ShowIf(nameof(Note), null)] bool Plain = true);

    public record Shiny(string Id, Rarity Rarity, ModelRef Model, int Glow = 1) : Gear(Id, Rarity, Model, Glow: Glow);

    public record NoDefault(string Id, bool On, [ShowIf(nameof(On), true)] int Power);

    public record NoField(string Id, [ShowIf("Kind", 1)] int Power = 1);

    public record OnItself(string Id, [ShowIf(nameof(Power), 1)] int Power = 1);

    public record NoValue(string Id, bool On, [ShowIf(nameof(On))] int Power = 1);

    public record OnList(string Id, int[] Sizes, [ShowIf(nameof(Sizes), 1)] int Power = 1);

    public record WrongValue(string Id, Rarity Rarity, [ShowIf(nameof(Rarity), Rarity.Rare, 4)] int Power = 1);

    public record WrongNull(string Id, Rarity Rarity, [ShowIf(nameof(Rarity), null)] int Power = 1);

    public record NoSuchChoice(string Id, Rarity Rarity, [ShowIf(nameof(Rarity), (Rarity)9)] int Power = 1);

    private static JsonNode Fields(Type type, Content? content = null) =>
        JsonNode.Parse((content ?? new Content(new MemoryContent())).Data.SchemaText(type))!["properties"]!;

    private static string[] Problems(string fields)
    {
        var content = new Content(new MemoryContent { ["items/axe.json"] = $"{{\n  \"id\": \"axe\",\n  {fields}\n}}" });
        return Assert.Throws<ContentException>(() => content.LoadAll<Item>("items")).Problems.ToArray();
    }

    private static void Same(string expected, JsonNode? actual) =>
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(expected), actual), $"Expected {expected} but got {actual?.ToJsonString()}");

    [Fact]
    public void Attributes_on_a_parameter_go_into_the_schema()
    {
        Same(
            """
            {
              "type": "integer", "default": 1, "title": "Chop power", "description": "Health taken by one swing.",
              "minimum": 0, "maximum": 10, "x-super": { "unit": "hp" }
            }
            """,
            Fields(typeof(Item))["power"]);
    }

    [Fact]
    public void Attributes_on_a_property_go_into_the_schema_and_an_infinite_end_is_left_out()
    {
        Same("""{ "type": ["number", "null"], "default": null, "minimum": 0.5, "x-super": { "unit": "kg" } }""", Fields(typeof(Item))["weight"]);
    }

    [Fact]
    public void Exclusive_ends_are_written_as_exclusive()
    {
        Same("""{ "type": "number", "default": 0.5, "exclusiveMinimum": 0, "exclusiveMaximum": 1 }""", Fields(typeof(Item))["chance"]);
    }

    [Theory]
    [InlineData("model", "modelRef")]
    [InlineData("rig", "rig")]
    [InlineData("item", "ref")]
    [InlineData("place", "vector")]
    [InlineData("fade", "curve")]
    [InlineData("path", "spline")]
    [InlineData("facing", "vector")]
    [InlineData("spare", "ref")]
    [InlineData("mount", "rig")]
    public void A_field_says_what_it_holds(string field, string kind)
    {
        Assert.Equal(kind, (string?)Fields(typeof(Holder))[field]!["x-super"]!["kind"]);
    }

    [Fact]
    public void A_reference_says_which_folders_it_points_into()
    {
        var content = new Content(new MemoryContent
        {
            ["tools/axe.json"] = """{ "id": "axe" }""",
            ["food/bread.json"] = """{ "id": "bread" }""",
        });
        content.LoadAll<Item>("tools");
        content.LoadAll<Item>("food");
        Same("""{ "type": "string", "x-super": { "kind": "ref", "to": ["food", "tools"] } }""", Fields(typeof(Holder), content)["item"]);
    }

    [Theory]
    [InlineData("facing", "array")]
    [InlineData("spare", "string")]
    [InlineData("mount", "string")]
    public void An_optional_field_may_be_null_and_keeps_its_default(string field, string type)
    {
        var schema = Fields(typeof(Holder))[field]!.AsObject();
        Same($"""["{type}", "null"]""", schema["type"]);
        Assert.True(schema.ContainsKey("default"));
        Assert.Null(schema["default"]);
    }

    [Theory]
    [InlineData("\"power\": 11", "items/axe.json:3: power must be from 0 to 10")]
    [InlineData("\"power\": -1", "items/axe.json:3: power must be from 0 to 10")]
    [InlineData("\"power\": 2.5", "items/axe.json:3: power must be a whole number")]
    [InlineData("\"power\": \"high\"", "items/axe.json:3: power must be a number")]
    [InlineData("\"chance\": 0", "items/axe.json:3: chance must be more than 0 and less than 1")]
    [InlineData("\"chance\": 1", "items/axe.json:3: chance must be more than 0 and less than 1")]
    public void A_number_out_of_range_is_reported_with_its_line(string field, string problem)
    {
        Assert.Equal([problem], Problems(field));
    }

    [Fact]
    public void Limits_are_written_the_same_in_every_culture()
    {
        var before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("sv-SE");
            Assert.Equal(["items/axe.json:3: weight must be at least 0.5"], Problems("\"weight\": 0.25"));
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    [Theory]
    [InlineData("\"power\": 0, \"weight\": 0.5")]
    [InlineData("\"power\": 10, \"weight\": 900000")]
    [InlineData("\"weight\": null")]
    public void A_number_in_range_loads(string fields)
    {
        var content = new Content(new MemoryContent { ["items/axe.json"] = $"{{ \"id\": \"axe\", {fields} }}" });
        Assert.True(content.LoadAll<Item>("items").Contains("axe"));
    }

    [Fact]
    public void A_range_on_something_else_than_a_number_stops_the_load_even_when_no_file_sets_it()
    {
        Assert.Equal("Misused.name has a Range, but it isn't a number.", Mistake<Misused>());
        Assert.Equal("MisusedChoice.rarity has a Range, but it isn't a number.", Mistake<MisusedChoice>());
        Assert.Equal("Misused.name has a Range, but it isn't a number.", Mistake<Nested>());
    }

    private static string Mistake<T>()
        where T : notnull
    {
        var content = new Content(new MemoryContent { ["misused/a.json"] = """{ "id": "a" }""" });
        return Assert.Throws<InvalidOperationException>(() => content.LoadAll<T>("misused")).Message;
    }

    [Fact]
    public void An_inherited_field_keeps_its_attributes()
    {
        const string Limited = """{ "type": "integer", "minimum": 0, "maximum": 10, "x-super": { "unit": "hp" } }""";
        Same(Limited, Fields(typeof(Axe))["power"]);
        Same(Limited, Fields(typeof(SteelAxe))["power"]);

        var content = new Content(new MemoryContent { ["axes/a.json"] = """{ "id": "a", "power": 500 }""" });
        var mistake = Assert.Throws<ContentException>(() => content.LoadAll<Axe>("axes"));
        Assert.Equal(["axes/a.json:1: power must be from 0 to 10"], mistake.Problems);
    }

    [Fact]
    public void A_group_goes_into_the_schema_beside_the_other_hints()
    {
        Same("""{ "type": "string", "x-super": { "kind": "modelRef", "group": "Looks" } }""", Fields(typeof(Gear))["model"]);
        Same("""{ "type": "number", "default": 1, "x-super": { "unit": "m", "group": "Looks" } }""", Fields(typeof(Gear))["size"]);
    }

    [Theory]
    [InlineData("glow", """{ "field": "rarity", "is": ["rare"] }""")]
    [InlineData("note", """{ "field": "size", "is": [1, 2.5] }""")]
    [InlineData("plain", """{ "field": "note", "is": [null] }""")]
    public void A_condition_is_written_in_the_names_and_values_a_file_has(string field, string condition)
    {
        Same(condition, Fields(typeof(Gear))[field]!["x-super"]!["showIf"]);
    }

    [Fact]
    public void An_inherited_field_keeps_its_condition()
    {
        Same("""{ "field": "rarity", "is": ["rare"] }""", Fields(typeof(Shiny))["glow"]!["x-super"]!["showIf"]);
    }

    [Fact]
    public void A_field_that_does_not_show_is_still_read_and_checked()
    {
        var content = new Content(new MemoryContent { ["tools/a.json"] = """{ "id": "a", "kind": "hand", "power": 3 }""" });
        Assert.Equal(3, content.LoadAll<Hidden>("tools")["a"].Power);

        content = new Content(new MemoryContent { ["tools/a.json"] = """{ "id": "a", "kind": "hand", "power": 11 }""" });
        var mistake = Assert.Throws<ContentException>(() => content.LoadAll<Hidden>("tools"));
        Assert.Equal(["tools/a.json:1: power must be from 0 to 10"], mistake.Problems);
    }

    public record Hidden(string Id, string Kind, [Range(0, 10), ShowIf(nameof(Kind), "machine")] int Power = 1);

    [Fact]
    public void A_condition_that_can_never_work_stops_the_load()
    {
        Assert.Equal("NoDefault.power has a ShowIf but no default, so a file would need a field that doesn't show.", Mistake<NoDefault>());
        Assert.Equal("NoField.power has a ShowIf on Kind, which isn't a field of NoField.", Mistake<NoField>());
        Assert.Equal("OnItself.power has a ShowIf on itself.", Mistake<OnItself>());
        Assert.Equal("NoValue.power has a ShowIf with no value to show it for.", Mistake<NoValue>());
        Assert.Equal("OnList.power has a ShowIf on Sizes, which isn't an enum, a text, a number or a bool.", Mistake<OnList>());
        Assert.Equal("WrongValue.power has a ShowIf for 4, which Rarity can't be.", Mistake<WrongValue>());
        Assert.Equal("WrongNull.power has a ShowIf for null, which Rarity can't be.", Mistake<WrongNull>());
        Assert.Equal("NoSuchChoice.power has a ShowIf for 9, which Rarity can't be.", Mistake<NoSuchChoice>());
    }

    [Theory]
    [InlineData("low", "0.1", null)]
    [InlineData("low", "0.09", "low must be from 0.1 to 1")]
    [InlineData("inside", "0.999", null)]
    [InlineData("inside", "0.99999999999", "inside must be more than 0 and less than 1")]
    [InlineData("inside", "1e-60", "inside must be more than 0 and less than 1")]
    public void A_float_is_checked_as_it_will_be_stored(string field, string value, string? problem)
    {
        var content = new Content(new MemoryContent { ["floats/a.json"] = $"{{ \"id\": \"a\", \"{field}\": {value} }}" });
        if (problem is null)
        {
            Assert.True(content.LoadAll<Floats>("floats").Contains("a"));
            return;
        }

        var mistake = Assert.Throws<ContentException>(() => content.LoadAll<Floats>("floats"));
        Assert.Equal([$"floats/a.json:1: {problem}"], mistake.Problems);
    }

    [Fact]
    public void A_float_limit_is_written_as_it_is_in_the_code()
    {
        Same("""{ "type": "number", "default": 1, "minimum": 0.1, "maximum": 1 }""", Fields(typeof(Floats))["low"]);
    }

    [Fact]
    public void Lists_and_dictionaries_say_what_they_hold()
    {
        const string Place = """{ "type": "array", "items": { "type": "number" }, "minItems": 3, "maxItems": 3, "x-super": { "kind": "vector" } }""";
        var content = new Content(new MemoryContent { ["tools/axe.json"] = """{ "id": "axe", "power": 1 }""" });
        content.LoadAll<Tool>("tools");
        var fields = Fields(typeof(Lists), content);

        Same("""{ "type": "string", "x-super": { "kind": "ref", "to": ["tools"] } }""", fields["needs"]!["items"]);
        Same("""{ "type": "string", "x-super": { "kind": "modelRef" } }""", fields["models"]!["items"]);
        Same(Place, fields["places"]!["additionalProperties"]);
        Same(Place, fields["paths"]!["items"]!["items"]);
        Same("""["array", "null"]""", fields["gaps"]!["items"]!["type"]);
    }
}
