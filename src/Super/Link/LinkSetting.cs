using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;

namespace Super;

/// <summary>
/// Changes the components of a running game to what the program on the link says. A value is checked by the rules of
/// scene files, but names entities as the link does. The game's thread only, between ticks.
/// </summary>
internal sealed class LinkSetting
{
    private const string Form = "set takes an entity, a component and its fields, such as set #12.0 health {\"amount\":4}.";

    private readonly World _world;
    private readonly SceneComponents _components;
    private readonly JsonSerializerOptions _options;
    private readonly SingleComponent _reading;

    public LinkSetting(World world, Content content)
    {
        _world = world;
        _components = content.Data.Scenes.Components;
        _options = SceneJson.Options(content.Data.Options, name => Find(name) ?? throw new JsonException($"{name} is not an entity in the game"), content);
        _reading = new SingleComponent(content, _options);
    }

    /// <summary>
    /// Does a request such as <c>set #12.0 health {"amount":4}</c>. The fields that aren't there stay as they are, and
    /// an entity without the component gets it. Returns why not, or null.
    /// </summary>
    public string? Set(string request)
    {
        if (request.Split(' ', 4, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) is not [_, var id, var name, var value])
        {
            return Form;
        }

        if (Find(id) is not { } entity)
        {
            return $"There's no entity {id} in the game.";
        }

        try
        {
            return Held(entity, name) is { } held ? Change(entity, name, held, value) : Add(entity, name, value);
        }
        catch (Exception problem)
        {
            // Making a component and adding it run the game's own code, which can throw anything.
            return $"{name}: {JsonProblemLog.Plain(problem.Message)}";
        }
    }

    /// <summary>The entity a program names, such as <c>#12.0</c>, or null when there's none.</summary>
    private Entity? Find(string name)
    {
        return name.StartsWith('#') && name[1..].Split('.') is [var id, var generation] && IsNumber(id, out int first) && IsNumber(generation, out int second)
            && new Entity(first, second) is var entity && _world.IsAlive(entity)
            ? entity
            : null;

        static bool IsNumber(string text, out int number) => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out number);
    }

    /// <summary>A copy of the component by this name that an entity has, or null when it has none.</summary>
    private object? Held(Entity entity, string name)
    {
        var slot = _world.Entities.Of(entity);
        for (int type = slot.Archetype!.Mask.Next(-1); type >= 0; type = slot.Archetype.Mask.Next(type))
        {
            object component = slot.Archetype.ColumnOf(type).Boxed(slot.Row);
            if (LinkValues.NameOf(component.GetType()) == name)
            {
                return component;
            }
        }

        return null;
    }

    private string? Change(Entity entity, string name, object held, string value)
    {
        // A component of the game's that scene files can't write can still be changed, by the names of its fields.
        // A parent too: a file shows which entity it is by where the entity sits, and here it's named.
        var type = _components.Types.TryGet(name, out var known) && known.Type == held.GetType() && held is not Parent
            ? known
            : new SceneComponentType(name, held.GetType(), held.GetType());
        bool hasForm = type.Written != type.Type;
        object? fields = hasForm ? SceneWriter.FormOf(type).From(held) : held;
        if (fields is null)
        {
            return $"{name} was made in a way that only code can, so it can't be changed from here.";
        }

        if (_reading.Problem(Encoding.UTF8.GetBytes(value), type, onlyChanges: true) is { } problem)
        {
            return problem;
        }

        if (Put(fields, _options.GetTypeInfo(type.Written), Parse(value), name) is { } fixedField)
        {
            return $"{fixedField} can't be changed, as the game's code only gives it once.";
        }

        return Give(entity, hasForm ? ((IWrittenComponent)fields).ToComponent() : fields);
    }

    private string? Add(Entity entity, string name, string value)
    {
        if (!_components.Types.TryGet(name, out var type))
        {
            return $"{LinkLines.Id(entity)} has no {name} to change, and {name} {_components.Types.Unknown(name)}.";
        }

        return _reading.Problem(Encoding.UTF8.GetBytes(value), type, onlyChanges: false) ?? Give(entity, _reading.Make(Parse(value), type));
    }

    private string? Give(Entity entity, object component)
    {
        if (component is Parent parent && IsUnder(parent.Value, entity))
        {
            return $"{LinkLines.Id(entity)} can't be its own parent, or have one that's below it.";
        }

        BoxedComponent.Of(component).AddTo(_world, entity, component);
        return null;
    }

    /// <summary>Whether an entity is another, or has it above it.</summary>
    private bool IsUnder(Entity entity, Entity above)
    {
        while (entity != above)
        {
            if (!_world.IsAlive(entity) || !_world.Has<Parent>(entity))
            {
                return false;
            }

            entity = _world.ParentOf(entity).Value;
        }

        return true;
    }

    private static JsonObject Parse(string value) =>
        JsonNode.Parse(value, null, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip })!.AsObject();

    /// <summary>
    /// Puts the fields that are written into a boxed struct, and leaves its others as they are. Returns the path of one
    /// that can't be put, or null.
    /// </summary>
    private string? Put(object fields, JsonTypeInfo info, JsonObject written, string path)
    {
        foreach (var (name, value) in written)
        {
            var property = info.Properties.First(property => property.Name == name);
            string field = JsonProblemLog.FieldPath(path, name);
            if (property.Set is not { } set)
            {
                return field;
            }

            if (value is JsonObject inside && property.Get!(fields) is { } held && _options.GetTypeInfo(held.GetType()) is var inner && SceneWriter.HasFields(inner))
            {
                if (Put(held, inner, inside, field) is { } fixedField)
                {
                    return fixedField;
                }

                set(fields, held);
                continue;
            }

            set(fields, property.CustomConverter is DegreesConverter
                ? float.DegreesToRadians(value!.GetValue<float>())
                : value?.Deserialize(_options.GetTypeInfo(property.PropertyType)));
        }

        return null;
    }
}
