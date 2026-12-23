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

    public record Misused(string Id, [Range(0, 10)] string Name);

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
    public void A_range_on_something_else_than_a_number_is_a_mistake_in_the_code()
    {
        var content = new Content(new MemoryContent { ["misused/a.json"] = """{ "id": "a", "name": "b" }""" });
        var mistake = Assert.Throws<InvalidOperationException>(() => content.LoadAll<Misused>("misused"));
        Assert.Equal("Misused.name has a Range, but it isn't a number.", mistake.Message);
    }
}
