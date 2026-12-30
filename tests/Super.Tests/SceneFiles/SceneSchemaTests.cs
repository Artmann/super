using System.ComponentModel.DataAnnotations;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Super.Testing;

namespace Super.Tests.SceneFiles;

public class SceneSchemaTests
{
    private static readonly JsonNode Schema = Made();

    /// <summary>The schema a game with these tests' components gets.</summary>
    private static JsonNode Made()
    {
        var content = new Content(new MemoryContent { ["scenes/none.scene"] = """{ "entities": {} }""" });
        content.Data.Scenes.Components.Game = typeof(SceneSchemaTests).Assembly;
        return JsonNode.Parse(SceneSchema.Text(content.Data.Scenes.Components, []))!;
    }

    private static JsonNode Entity => Schema["$defs"]!["entity"]!;

    private static JsonNode At(string pointer)
    {
        Assert.StartsWith("#/", pointer);
        return pointer[2..].Split('/').Aggregate(Schema, (node, step) => (node is JsonArray list ? list[int.Parse(step)] : node[step])!);
    }

    private static JsonNode Followed(JsonNode node) => At(node["$ref"]!.GetValue<string>());

    [SceneComponent]
    private record struct Watched([Range(1, 9), Unit("m"), Label("How far")] float Reach, Entity? By = null, Branch? Tree = null);

    private sealed record Branch(string Name, Branch? Left = null);

    [Fact]
    public void A_file_holds_entities_by_name_and_children_the_same()
    {
        Assert.Equal(["entities"], Schema["required"]!.AsArray().Select(name => name!.GetValue<string>()));
        Assert.False(Schema["additionalProperties"]!.GetValue<bool>());
        Assert.True(Schema["allowComments"]!.GetValue<bool>());
        Assert.True(Schema["allowTrailingCommas"]!.GetValue<bool>());
        Assert.NotNull(Schema["properties"]!["$schema"]);
        var entities = Followed(Schema["properties"]!["entities"]!);
        Assert.Same(Entity, Followed(entities["additionalProperties"]!));
        Assert.Same(entities, Followed(Entity["properties"]!["children"]!));
        Assert.DoesNotMatch(entities["propertyNames"]!["pattern"]!.GetValue<string>(), "a/b");
        Assert.Matches(entities["propertyNames"]!["pattern"]!.GetValue<string>(), "torch-left 2");
    }

    [Fact]
    public void An_entity_can_have_the_components_of_Super_and_of_the_game()
    {
        var names = Entity["properties"]!.AsObject().Select(field => field.Key).ToArray();

        Assert.Contains("pointLight", names);
        Assert.Contains("watched", names);
        Assert.DoesNotContain("unmarked", names);
        Assert.Equal("scene", Entity["properties"]!["scene"]!["x-super"]!["kind"]!.GetValue<string>());
    }

    [Fact]
    public void An_entity_can_place_a_prefab_and_not_a_scene_beside_it()
    {
        Assert.Equal("prefab", Entity["properties"]!["prefab"]!["x-super"]!["kind"]!.GetValue<string>());
        Assert.Equal(["scene", "prefab"], Entity["not"]!["required"]!.AsArray().Select(key => key!.GetValue<string>()));
    }

    [Fact]
    public void A_component_has_the_hints_a_record_has()
    {
        var reach = At("#/$defs/components/watched")["properties"]!["reach"]!;

        Assert.Equal((1, 9), (reach["minimum"]!.GetValue<int>(), reach["maximum"]!.GetValue<int>()));
        Assert.Equal("How far", reach["title"]!.GetValue<string>());
        Assert.Equal("m", reach["x-super"]!["unit"]!.GetValue<string>());
    }

    [Fact]
    public void An_entity_path_and_a_scale_have_kinds_of_their_own()
    {
        var by = At("#/$defs/components/watched")["properties"]!["by"]!;
        Assert.Equal(["string", "null"], by["type"]!.AsArray().Select(type => type!.GetValue<string>()));
        Assert.Equal("entity", by["x-super"]!["kind"]!.GetValue<string>());

        var scale = At("#/$defs/components/transform")["properties"]!["scale"]!;
        Assert.Equal(["number", "array"], scale["type"]!.AsArray().Select(type => type!.GetValue<string>()));
        Assert.Equal("scale", scale["x-super"]!["kind"]!.GetValue<string>());
        Assert.Equal(1, scale["default"]!.GetValue<int>());
    }

    [Fact]
    public void A_component_with_a_value_can_be_just_that()
    {
        var forms = At("#/$defs/components/model")["anyOf"]!.AsArray();

        Assert.Equal("modelRef", forms[0]!["x-super"]!["kind"]!.GetValue<string>());
        Assert.Equal("modelRef", forms[1]!["properties"]!["value"]!["x-super"]!["kind"]!.GetValue<string>());
        Assert.Null(At("#/$defs/components/pointLight")["anyOf"]);
    }

    [Fact]
    public void An_angle_is_in_degrees_with_its_default()
    {
        var view = At("#/$defs/components/camera")["properties"]!["fieldOfView"]!;

        Assert.Equal("number", view["type"]!.GetValue<string>());
        Assert.Equal(45f, view["default"]!.GetValue<float>());
        Assert.Equal("°", view["x-super"]!["unit"]!.GetValue<string>());
    }

    private sealed record Shot(string Id, Camera From);

    [Fact]
    public void A_record_of_a_catalog_has_the_same_angle_as_code_does()
    {
        var content = new Content(new MemoryContent { ["shots/door.json"] = """{ "id": "door", "from": { "fieldOfView": 1.5 } }""" });

        Assert.Equal(1.5f, content.LoadAll<Shot>("shots")["door"].From.FieldOfView);
        var field = JsonNode.Parse(content.Data.SchemaText(typeof(Shot)))!["properties"]!["from"]!["properties"]!["fieldOfView"]!;
        Assert.Null(field["x-super"]);
    }

    [Fact]
    public void What_must_be_there_must_only_be_there_without_a_placed_scene()
    {
        var beside = Followed(Entity["properties"]!["pointLight"]!["anyOf"]![0]!);
        Assert.Null(beside["required"]);
        Assert.NotNull(beside["properties"]!["range"]);

        Assert.Equal(["scene", "prefab"], Entity["if"]!["not"]!["anyOf"]!.AsArray().Select(key => key!["required"]![0]!.GetValue<string>()));
        var alone = Followed(Entity["then"]!["properties"]!["pointLight"]!);
        Assert.Equal(["color", "range"], alone["required"]!.AsArray().Select(name => name!.GetValue<string>()));
        // One that needs nothing is the same either way.
        Assert.Same(At("#/$defs/components/static"), Followed(Entity["properties"]!["static"]!["anyOf"]![0]!));
        Assert.Null(Entity["then"]!["properties"]!["static"]);
    }

    [Fact]
    public void A_nested_value_needs_no_whole_either_when_it_changes_a_placed_scene()
    {
        Assert.NotNull(At("#/$defs/components/model/anyOf/1/properties/fade")["required"]);
        Assert.Null(At("#/$defs/changes/model/anyOf/1/properties/fade")["required"]);
        // A list is replaced as a whole, so what's in it must be.
        Assert.NotNull(At("#/$defs/changes/model/anyOf/1/properties/levels/items")["required"]);
    }

    [Fact]
    public void A_path_before_a_component_is_only_for_placed_scenes()
    {
        var (pattern, target) = Entity["patternProperties"]!.AsObject().Single(entry => Regex.IsMatch("hall/torch/pointLight", entry.Key));

        Assert.DoesNotMatch(pattern, "pointLight");
        Assert.Null(Followed(target!["anyOf"]![0]!)["required"]);
        Assert.DoesNotMatch(Entity["then"]!["propertyNames"]!["pattern"]!.GetValue<string>(), "torch/pointLight");
    }

    [Fact]
    public void Null_takes_something_out_only_beside_a_placed_scene()
    {
        // A component, a component at a path, and any other key, which is an entity's path, can each be null.
        Assert.Equal("null", Entity["properties"]!["pointLight"]!["anyOf"]![1]!["type"]!.GetValue<string>());
        var (_, inside) = Entity["patternProperties"]!.AsObject().Single(entry => Regex.IsMatch("flame/pointLight", entry.Key));
        Assert.Equal("null", inside!["anyOf"]![1]!["type"]!.GetValue<string>());
        Assert.Equal("null", Entity["additionalProperties"]!["type"]!.GetValue<string>());

        // Without a placed scene every key, whatever it is, must not be null.
        var (every, rule) = Assert.Single(Entity["then"]!["patternProperties"]!.AsObject());
        Assert.Matches(every, "pointLight");
        Assert.Matches(every, "anything else");
        Assert.Equal("null", rule!["not"]!["type"]!.GetValue<string>());
    }

    [Fact]
    public void Every_pointer_leads_somewhere()
    {
        // .NET points back into a type that holds itself, such as a branch with a branch, from the top of its own schema.
        var branch = At("#/$defs/changes/watched/properties/tree/properties/left/properties/left");
        Assert.Equal("#/$defs/changes/watched/properties/tree/properties/left", branch["$ref"]!.GetValue<string>());
        // What's beside a pointer counts too, and would leave it no fields at all.
        Assert.Null(branch["additionalProperties"]);

        int pointers = 0;
        void Follow(JsonNode? node)
        {
            switch (node)
            {
                case JsonObject fields:
                    if (fields["$ref"] is JsonValue)
                    {
                        Assert.NotNull(Followed(fields));
                        pointers++;
                    }

                    foreach (var (_, field) in fields)
                    {
                        Follow(field);
                    }

                    break;
                case JsonArray items:
                    foreach (var item in items)
                    {
                        Follow(item);
                    }

                    break;
            }
        }

        Follow(Schema);
        Assert.True(pointers > 60, $"Only {pointers} pointers were followed.");
    }
}
