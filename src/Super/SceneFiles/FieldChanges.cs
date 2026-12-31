using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;

namespace Super;

/// <summary>
/// Brings a component a game has up to its file field by field, so a value the game set by itself stays when the file only
/// changed another.
/// </summary>
internal sealed class FieldChanges(SceneComponents components)
{
    /// <summary>
    /// What a component becomes: the one the entity has, with the fields the file changed as the file has them now. It's
    /// the file's as a whole when the entity or the file had none, or when a mix of the two wouldn't be right.
    /// </summary>
    /// <param name="held">A copy of the component the entity has, which this may change, or null when it has none.</param>
    /// <param name="before">What the file had, or null when it had none.</param>
    /// <param name="made">The component the file has now, with the entities it names, and counted from where the copy was put.</param>
    /// <param name="entities">Finds an entity the component names, or null when it names none.</param>
    public object Over(object? held, SceneComponent? before, SceneComponent now, object made, Func<string, Entity>? entities = null)
    {
        if (held is null || before is null || before.Type != now.Type)
        {
            return made;
        }

        if (held is Transform transform)
        {
            return Moved(transform, (Transform)before.Value!, (Transform)now.Value!, (Transform)made);
        }

        try
        {
            object mixed = now.Type.Written == now.Type.Type ? Plain(held, before, now, made) : Formed(held, before, now, entities) ?? made;
            return mixed is Model model ? Masked(model, (Model)before.Value!, (Model)made) : mixed;
        }
        catch (ArgumentException)
        {
            // Such as a zone the game made a ball of, whose file now has another size of box.
            return made;
        }
    }

    /// <summary>
    /// A transform, by its three values: a copy that code placed has each counted from another place, and a rotation
    /// wouldn't come back from degrees quite the same.
    /// </summary>
    private static Transform Moved(Transform held, Transform before, Transform now, Transform made) => new(
        now.Position == before.Position ? held.Position : made.Position,
        now.Rotation == before.Rotation ? held.Rotation : made.Rotation,
        now.Scale == before.Scale ? held.Scale : made.Scale);

    /// <summary>A model with the right meshes: a mask is of one model, so it goes with that.</summary>
    private static Model Masked(Model mixed, Model before, Model made) => before.Value == made.Value ? mixed : mixed with { Meshes = made.Meshes };

    /// <summary>A component whose own fields a file has.</summary>
    private object Plain(object held, SceneComponent before, SceneComponent now, object made) =>
        Put(held, components.Options.GetTypeInfo(now.Type.Written), new Versions(before.Json, now.Json, before.Value, made)) ? held : made;

    /// <summary>A component with a form for files, or null when it has to be the file's as a whole.</summary>
    private object? Formed(object held, SceneComponent before, SceneComponent now, Func<string, Entity>? entities)
    {
        var info = components.Options.GetTypeInfo(now.Type.Written);
        // One that names entities has no value to compare, as those entities may be others by now.
        object? was = before.Value is null ? null : components.Fields(before);
        var file = new Versions(before.Json, now.Json, was, components.Fields(now, entities));
        // Of another kind, it has fields that the one the entity has can't tell of, such as the mass of a body that stood still.
        bool sameKind = !info.Properties.Any(property => property.PropertyType.IsEnum && file.Of(property) is not null);
        return sameKind && SceneWriter.FormOf(now.Type).From(held) is { } form && Put(form, info, file) ? form.ToComponent() : null;
    }

    /// <summary>Puts the fields that changed into a boxed struct. Returns false when one of them can't be put.</summary>
    private bool Put(object into, JsonTypeInfo info, Versions file)
    {
        foreach (var property in info.Properties.Where(SceneWriter.IsFilled))
        {
            if (file.Of(property) is not { } change)
            {
                continue;
            }

            if (property.Set is not { } set)
            {
                return false;
            }

            object? inside = property.Get!(into);
            if (Inner(inside, change) is not { } inner)
            {
                set(into, change.Is);
            }
            else if (Put(inside!, inner, change))
            {
                set(into, inside);
            }
            else
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>The fields to go into for a value that has some of its own, or null for one that's replaced as a whole.</summary>
    private JsonTypeInfo? Inner(object? held, Versions change) =>
        held is not null && change is { Is: not null, Before: JsonObject, Now: JsonObject } && components.Options.GetTypeInfo(held.GetType()) is var info && SceneWriter.HasFields(info)
            ? info
            : null;

    /// <summary>What a file has for a value, as it was and as it is now, written and read.</summary>
    /// <param name="Was">What was read before, or null when that can't be compared.</param>
    private readonly record struct Versions(JsonNode? Before, JsonNode? Now, object? Was, object? Is)
    {
        /// <summary>The versions of one of its fields, or null when the file didn't change that.</summary>
        public Versions? Of(JsonPropertyInfo property)
        {
            bool hadIt = Before!.AsObject().TryGetPropertyValue(property.Name, out var before);
            bool hasIt = Now!.AsObject().TryGetPropertyValue(property.Name, out var now);
            object? value = property.Get!(Is!);
            object? was = Was is null ? null : property.Get(Was);
            bool isAsWritten = hadIt == hasIt && JsonNode.DeepEquals(before, now);
            // A default that's now written out changes nothing.
            bool isAsRead = Was is not null && Equals(was, value);
            // One that isn't written has none of its own fields written.
            return isAsWritten || isAsRead ? null : new Versions(hadIt ? before : new JsonObject(), hasIt ? now : new JsonObject(), was, value);
        }
    }
}
