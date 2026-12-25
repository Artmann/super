using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using System.Text.RegularExpressions;

namespace Super;

/// <summary>Finds a field that code names, by a path such as <c>Cost[1].Count</c>, in the file its record was read from.</summary>
internal static partial class RecordFields
{
    /// <summary>
    /// The field's path as the file writes it, and the byte its value starts at. A field the file leaves out is at the
    /// innermost thing around it that is there. Throws when the record has no such field.
    /// </summary>
    public static (string Name, long Offset) Find(ReadOnlySpan<byte> json, Type record, string path, JsonSerializerOptions options)
    {
        var reader = new Utf8JsonReader(json, new JsonReaderOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        reader.Read();
        long offset = reader.TokenStartIndex;
        bool there = true;
        string name = string.Empty;
        var type = record;
        foreach (string step in Steps(path))
        {
            var info = options.GetTypeInfo(Nullable.GetUnderlyingType(type) ?? type);
            string inner = step.Trim('[', ']');
            bool bracketed = inner.Length < step.Length;
            if (bracketed && info.Kind == JsonTypeInfoKind.Enumerable && int.TryParse(inner, NumberStyles.None, CultureInfo.InvariantCulture, out int index))
            {
                there = there && ToElement(ref reader, index);
                name += step;
                type = info.ElementType!;
            }
            else if (bracketed == (info.Kind == JsonTypeInfoKind.Dictionary) && FieldOf(info, inner) is { } field)
            {
                there = there && ToField(ref reader, field.Name);
                name = JsonProblemLog.FieldPath(name, field.Name);
                type = field.Type;
            }
            else
            {
                throw new ArgumentException($"{record.Name} has no field {path}.", nameof(path));
            }

            offset = there ? reader.TokenStartIndex : offset;
        }

        return (name, offset);
    }

    private static IEnumerable<string> Steps(string path) => path.Length == 0 || PathShape().IsMatch(path)
        ? StepShape().Matches(path).Select(step => step.Value)
        : throw new ArgumentException($"{path} isn't the path of a field, such as Cost[1].Count.", nameof(path));

    /// <summary>The name in the file and the type of what an object or dictionary holds under a name, or null when it can't hold it.</summary>
    private static (string Name, Type Type)? FieldOf(JsonTypeInfo info, string name)
    {
        if (info.Kind == JsonTypeInfoKind.Dictionary)
        {
            return (name, info.ElementType!);
        }

        var property = info.Properties.FirstOrDefault(property => property.Name == name)
            ?? info.Properties.FirstOrDefault(property => (property.AttributeProvider as MemberInfo)?.Name == name);
        return property is null ? null : (property.Name, property.PropertyType);
    }

    /// <summary>Moves from the start of an object to the value of one of its fields. False when it isn't there.</summary>
    private static bool ToField(ref Utf8JsonReader reader, string name)
    {
        if (reader.TokenType != JsonTokenType.StartObject)
        {
            return false;
        }

        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            bool found = reader.ValueTextEquals(name);
            reader.Read();
            if (found)
            {
                return true;
            }

            reader.Skip();
        }

        return false;
    }

    /// <summary>Moves from the start of a list to one of its elements. False when it isn't there.</summary>
    private static bool ToElement(ref Utf8JsonReader reader, int index)
    {
        if (reader.TokenType != JsonTokenType.StartArray)
        {
            return false;
        }

        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            if (index-- == 0)
            {
                return true;
            }

            reader.Skip();
        }

        return false;
    }

    [GeneratedRegex(@"^[^.\[\]]+(\.[^.\[\]]+|\[[^\[\]]+\])*$")]
    private static partial Regex PathShape();

    [GeneratedRegex(@"\[[^\[\]]+\]|[^.\[\]]+")]
    private static partial Regex StepShape();
}
