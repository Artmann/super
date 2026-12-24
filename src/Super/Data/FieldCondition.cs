using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;

namespace Super;

/// <summary>When a field applies, as its <see cref="ShowIfAttribute"/> says, in the names and values a file has.</summary>
/// <param name="Field">The field that decides it, as a file calls it.</param>
/// <param name="Values">The values of that field it applies for, as a file writes them.</param>
internal sealed record FieldCondition(string Field, IReadOnlyList<JsonNode?> Values)
{
    /// <summary>
    /// The condition on a field of an object, or null when it always applies. One that can never work is a mistake in
    /// code, not data, so it throws.
    /// </summary>
    public static FieldCondition? Of(JsonPropertyInfo property, JsonTypeInfo inside, JsonSerializerOptions options)
    {
        if (FieldHints.Of(property).ShowIf is not { } showIf)
        {
            return null;
        }

        var other = inside.Properties.FirstOrDefault(candidate => candidate.AttributeProvider is MemberInfo member && member.Name == showIf.Field);
        if (Problem(property, other, showIf, inside) is { } problem)
        {
            throw Mistake(property, problem);
        }

        return new FieldCondition(other!.Name, [.. showIf.Values.Select(value => Written(value, other, options)
            ?? throw Mistake(property, $"for {value ?? "null"}, which {showIf.Field} can't be"))
            .Select(written => written.Json)]);
    }

    /// <summary>What keeps a condition from ever working, or null when nothing does.</summary>
    /// <param name="other">The field it names, or null when there's none.</param>
    private static string? Problem(JsonPropertyInfo property, JsonPropertyInfo? other, ShowIfAttribute showIf, JsonTypeInfo inside)
    {
        if (FieldHints.IsRequired(property))
        {
            return "but no default, so a file would need a field that doesn't show";
        }

        if (other is null)
        {
            return $"on {showIf.Field}, which isn't a field of {inside.Type.Name}";
        }

        if (other == property)
        {
            return "on itself";
        }

        if (!IsPlain(TypeOf(other)))
        {
            return $"on {showIf.Field}, which isn't an enum, a text, a number or a bool";
        }

        return showIf.Values.Count == 0 ? "with no value to show it for" : null;
    }

    private static bool IsPlain(Type type) => type.IsEnum || type == typeof(string) || type == typeof(bool) || JsonLeafCheck.IsNumber(type);

    private static Type TypeOf(JsonPropertyInfo property) => Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;

    /// <summary>
    /// A value as a file writes it, or null when the field can never have it, which reading it back as that field finds.
    /// </summary>
    private static WrittenValue? Written(object? value, JsonPropertyInfo field, JsonSerializerOptions options)
    {
        if (value is null)
        {
            return field.IsSetNullable ? new WrittenValue(null) : null;
        }

        try
        {
            var json = JsonSerializer.SerializeToNode(value, options.GetTypeInfo(value.GetType()));
            JsonSerializer.Deserialize(json, options.GetTypeInfo(TypeOf(field)));
            return new WrittenValue(json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>This is a mistake in code, not data.</summary>
    private static InvalidOperationException Mistake(JsonPropertyInfo property, string what) =>
        new($"{property.DeclaringType.Name}.{property.Name} has a ShowIf {what}.");

    /// <summary>A value as JSON, whose null is null here.</summary>
    private sealed record WrittenValue(JsonNode? Json);
}
