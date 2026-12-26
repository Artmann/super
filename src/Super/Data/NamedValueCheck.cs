using System.Numerics;
using System.Text.Json;

namespace Super;

/// <summary>
/// Checks the values that Super writes in a way of its own: assets by name, references, entities by their path, vectors
/// and scales. A reference is only noted, since what it points at may not have been read yet.
/// </summary>
internal sealed class NamedValueCheck(JsonProblemLog log, IContentFiles files, List<ContentReference> references)
{
    /// <summary>Checks a value of one of these types. False, with nothing read, for any other.</summary>
    public bool Check(ref Utf8JsonReader reader, Type type, string field)
    {
        if (ContentNames.KindOf(type) is { } kind)
        {
            Asset(ref reader, field, kind, type == typeof(Rig));
        }
        else if (ContentSchema.IsRef(type))
        {
            Reference(ref reader, type.GetGenericArguments()[0], field);
        }
        else if (type == typeof(Entity))
        {
            Reference(ref reader, type, field);
        }
        else if (type == typeof(Vector3))
        {
            JsonLeafCheck.ThreeNumbers(ref reader, field, log);
        }
        else if (type == typeof(Vector2))
        {
            JsonLeafCheck.TwoNumbers(ref reader, field, log);
        }
        else if (type == typeof(ScaleInFile))
        {
            JsonLeafCheck.OneOrThreeNumbers(ref reader, field, log);
        }
        else
        {
            return false;
        }

        return true;
    }

    /// <summary>Checks a cooked asset named by text, and for a rig that the model has one.</summary>
    private void Asset(ref Utf8JsonReader reader, string field, ContentKind kind, bool rig)
    {
        if (reader.TokenType != JsonTokenType.String)
        {
            log.Wrong(ref reader, field, "text");
            return;
        }

        string name = reader.GetString()!;
        string? problem = kind == ContentKind.Model && !rig ? ContentNames.ModelProblem(files, name) : ContentNames.Problem(files, name, kind);
        if (rig)
        {
            problem ??= ContentNames.RigProblem(files, name);
        }

        if (problem is not null)
        {
            log.Report(log.LineOf(reader.TokenStartIndex), $"{field} {problem}");
        }
    }

    private void Reference(ref Utf8JsonReader reader, Type target, string field)
    {
        if (reader.TokenType != JsonTokenType.String)
        {
            log.Wrong(ref reader, field, "text");
            return;
        }

        references.Add(new ContentReference(target, reader.GetString()!, log.PlaceOf(reader.TokenStartIndex), field));
    }
}
