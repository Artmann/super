using System.Text.Json;
using System.Text.Json.Nodes;

namespace Super;

/// <summary>Checks and makes one component on its own, by the rules that hold for one in a scene file.</summary>
/// <param name="options">What reads scene files, with entities by whatever name they go by here.</param>
internal sealed class SingleComponent(Content content, JsonSerializerOptions options)
{
    // What a problem starts with when it has no file: the line, which is always the first.
    private const string Place = ":1: ";

    /// <summary>The first thing that's wrong with the fields of a component, which are JSON on one line, or null when nothing is.</summary>
    /// <param name="onlyChanges">Whether they only change some of a component's fields, so none is missing.</param>
    public string? Problem(ReadOnlyMemory<byte> json, SceneComponentType type, bool onlyChanges)
    {
        content.Data.Scenes.Components.RequireValid(type);
        var problems = new List<string>();
        var references = new List<ContentReference>();
        var log = new JsonProblemLog(string.Empty, json.Span, problems);
        new ContentValidator(log, json, options, content.Store.Files, references).Check(new CheckedComponent(type, type.Name, onlyChanges));
        return problems.Count > 0
            ? problems[0][Place.Length..]
            : references.Where(reference => reference.Target != typeof(Entity)).Select(Problem).FirstOrDefault(problem => problem is not null);
    }

    /// <summary>What's wrong with a reference into the catalogs there are, or null when nothing is.</summary>
    private string? Problem(ContentReference reference) => content.Data.Catalogs.Any(catalog => catalog.RecordType == reference.Target && catalog.Has(reference.Id))
        ? null
        : $"{reference.Field} points at {reference.Id}, but there is no {reference.Target.Name} called that";

    /// <summary>The component with these fields, which must have no problem.</summary>
    public object Make(JsonObject json, SceneComponentType type)
    {
        object made = json.Deserialize(options.GetTypeInfo(type.Written))!;
        return made is IWrittenComponent written ? written.ToComponent() : made;
    }
}
