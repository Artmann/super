using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Super;

/// <summary>How one component of a scene file is checked.</summary>
/// <param name="Field">What the messages call it: its entity's path and its name.</param>
/// <param name="OnlyChanges">Whether it only changes some values of a placed scene's component, so no field of it is missing.</param>
/// <param name="JustValue">
/// Whether the file has just the value of its field called value, and the text the rest round it. The messages then
/// leave out the field, which the file doesn't name.
/// </param>
internal sealed record CheckedComponent(SceneComponentType Type, string Field, bool OnlyChanges = false, bool JustValue = false);

/// <summary>Reads the components of a game's scene files: which there are, and what their fields are read into.</summary>
internal sealed class SceneComponents
{
    private readonly HashSet<Type> _valid = [];
    private SceneComponentTypes? _types;

    // How much code had been reloaded when the components were found, as a reload can bring new ones.
    private int _codeChanges;

    // The entities of the scene being built, by path, for the components that name them.
    private Func<string, Entity>? _entities;

    private readonly Content _from;

    /// <param name="content">How catalogs are read.</param>
    /// <param name="from">Where what a file names is found.</param>
    public SceneComponents(JsonSerializerOptions content, Content from)
    {
        _from = from;
        Options = SceneJson.Options(content, path => _entities is null ? default : _entities(path), from);
    }

    /// <summary>The assembly of the game, whose components its scenes can use. Null for content with no game, which has only Super's.</summary>
    public Assembly? Game { get; set; }

    public JsonSerializerOptions Options { get; }

    /// <summary>The components there are, found the first time they're needed.</summary>
    public SceneComponentTypes Types
    {
        get
        {
            if (_types is null || _codeChanges != HotReload.Changes)
            {
                _codeChanges = HotReload.Changes;
                _types = SceneComponentTypes.Of(Game);
            }

            return _types;
        }
    }

    /// <summary>Whether a component can be written as just the value of its field called value.</summary>
    public bool HasShortForm(SceneComponentType type) => Options.GetTypeInfo(type.Written).Properties.Any(property => property.Name == "value");

    /// <summary>Stops a component no file could be right for. This is a mistake in code, not data.</summary>
    public void RequireValid(SceneComponentType type)
    {
        if (_valid.Add(type.Written))
        {
            if (type.Written.IsDefined(typeof(JsonConverterAttribute), false))
            {
                throw new InvalidOperationException(
                    $"{type.Written.Name} has a JsonConverter of its own, which a scene component can't have. A file writes a component as its fields, so take the converter off, or put it on the field's type.");
            }

            FieldHints.RequireValid(type.Written, Options);
        }
    }

    /// <summary>A component from its checked fields. The entities it names are only the real ones while a scene is built.</summary>
    public object Make(SceneComponentType type, JsonObject json)
    {
        object made = json.Deserialize(Options.GetTypeInfo(type.Written))!;
        if (made is Model { Meshes.Names: { } names } model)
        {
            try
            {
                return model with { Meshes = _from.Models.Meshes(model.Value, names) };
            }
            catch (InvalidOperationException wrong)
            {
                // A static model cooked without its meshes: the file's mistake, so it's reported as one.
                throw new ArgumentException(wrong.Message, wrong);
            }
        }

        return made is IWrittenComponent written ? written.ToComponent() : made;
    }

    /// <summary>Makes a component that names entities, for a copy of the scene that has these.</summary>
    public object Make(SceneComponent component, Func<string, Entity> entities) => Naming(entities, () => Make(component.Type, component.Json));

    /// <summary>What the file of a component has, as the type its fields are read into. That isn't the component's own when it has a form for files.</summary>
    public object Fields(SceneComponent component, Func<string, Entity>? entities = null) =>
        Naming(entities, () => component.Json.Deserialize(Options.GetTypeInfo(component.Type.Written))!);

    private object Naming(Func<string, Entity>? entities, Func<object> make)
    {
        _entities = entities;
        try
        {
            return make();
        }
        finally
        {
            _entities = null;
        }
    }
}
