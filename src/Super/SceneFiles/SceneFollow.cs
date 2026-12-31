using System.Text.Json.Nodes;

namespace Super;

/// <summary>
/// Changes the copies of scene files in the open scene to match their files, after those were read again. Only what a
/// file changed is touched: an entity or a component the file has as before is left as the game has it by now, such as
/// an enemy where it has walked to.
/// </summary>
internal static class SceneFollow
{
    /// <summary>Brings the scene the game went to, and every copy placed in it from code, up to their files.</summary>
    public static void Follow(this SceneLibrary library, Scene scene)
    {
        var copies = new List<SceneCopy>();
        if (scene.Opened is { } opened)
        {
            copies.Add(opened);
        }

        // A scene with no number holds what was spawned to outlive every scene, which is a member of none.
        foreach (var row in scene.World.Query<PlacedCopy>())
        {
            int member = scene.World.Has<SceneMember>(row.Entity) ? scene.World.Get<SceneMember>(row.Entity).Scene : WorldSpawn.NoScene;
            if (member == scene.Id)
            {
                copies.Add(row.First.Copy);
            }
        }

        foreach (var copy in copies)
        {
            if (library.PlanFor(copy) is { } plan && !ReferenceEquals(plan, copy.Plan) && copy.Fits(plan))
            {
                new SceneChange(library, scene, copy, plan).Make();
            }
        }
    }

    /// <summary>The plan a copy's file has now. Null for a file that's gone or has a mistake in it, which leaves its copies as they are.</summary>
    private static ScenePlan? PlanFor(this SceneLibrary library, SceneCopy copy)
    {
        if (library.Wrong || SceneNames.Problem(library.Files, copy.Name) is not null)
        {
            return null;
        }

        try
        {
            return library.Get(copy.Name).Plan;
        }
        catch (ContentException)
        {
            // A scene that wasn't read with the rest, as the game hadn't asked for it since the scenes were forgotten.
            return null;
        }
    }
}

/// <summary>One copy of a scene on its way from the plan it was built from to the one its file has now.</summary>
internal sealed class SceneChange(SceneLibrary library, Scene scene, SceneCopy copy, ScenePlan plan)
{
    private readonly World _world = scene.World;
    // An entity that's never alive stands for one that wasn't made, as the default is the first entity of the world.
    private readonly Entity[] _made = [.. Enumerable.Repeat(new Entity(-1, 0), plan.Entities.Count)];

    /// <summary>The entities the copy had, by what each is known by. One the new plan has too is taken out.</summary>
    private readonly Dictionary<string, (PlannedEntity Planned, Entity Entity)> _before = new(StringComparer.Ordinal);

    /// <summary>The components that name entities, which are made once every entity is there.</summary>
    private readonly List<(int Place, SceneComponent Component, SceneComponent? Before)> _naming = [];

    private readonly FieldChanges _fields = new(library.Components);

    public void Make()
    {
        for (int i = 0; i < copy.Made.Length; i++)
        {
            _before[copy.KeyOf(copy.Plan, copy.Plan.Entities[i])] = (copy.Plan.Entities[i], copy.Made[i]);
        }

        // As when a scene is built, every change waits for the end, so a handler sees the whole of it.
        _world.BeginIteration();
        try
        {
            for (int i = 0; i < _made.Length; i++)
            {
                Bring(i);
            }

            foreach (var (place, component, was) in _naming)
            {
                Func<string, Entity> entities = path => _made[plan.PlaceOf(path)];
                object value = library.Components.Make(component, entities);
                var kind = BoxedComponent.Of(value);
                kind.AddTo(_world, _made[place], _fields.Over(kind.On(_world, _made[place]), was, component, value, entities));
            }

            // What's left is no longer in the file. Its children aren't either, and go with it.
            foreach (var (_, gone) in _before.Values.Where(left => _world.IsAlive(left.Entity)))
            {
                _world.Destroy(gone);
            }

            // Before any handler runs, so one that throws leaves a copy that matches the world.
            copy.Plan = plan;
            copy.Made = _made;
        }
        finally
        {
            _world.EndIteration();
        }
    }

    /// <summary>Changes the entity at a place of the new plan when the copy has it, and spawns it when it's new.</summary>
    private void Bring(int place)
    {
        var entity = plan.Entities[place];
        Transform? at = entity.Parent < 0 ? copy.At : null;
        if (_before.Remove(copy.KeyOf(plan, entity), out var was))
        {
            // One the game has destroyed stays gone: the file didn't ask for it anew.
            _made[place] = was.Entity;
            if (_world.IsAlive(was.Entity))
            {
                Change(was.Entity, was.Planned, entity, at, place);
            }

            return;
        }

        Entity? parent = entity.Parent < 0 ? copy.Under : _made[entity.Parent];
        if (parent is { } above && !_world.IsAlive(above))
        {
            return;
        }

        object[] components = at is { } spot ? SceneBuild.Moved(entity.Components, spot) : entity.Components;
        _made[place] = scene.Spawn(ParentInFile.Under(components, parent));
        _naming.AddRange(entity.Naming.Select(component => (place, component, (SceneComponent?)null)));
    }

    /// <summary>Gives an entity the components its file has changed or added, and takes off those the file no longer has.</summary>
    private void Change(Entity entity, PlannedEntity before, PlannedEntity now, Transform? at, int place)
    {
        foreach (var (key, component) in now.Written)
        {
            if (before.Written.TryGetValue(key, out var was) && Same(was, component))
            {
                continue;
            }

            if (component.Value is not { } value)
            {
                _naming.Add((place, component, was));
                continue;
            }

            object placed = value is Transform own && at is { } spot ? SceneBuild.Moved(own, spot) : value;
            var kind = BoxedComponent.Of(placed);
            kind.AddTo(_world, entity, _fields.Over(kind.On(_world, entity), was, component, placed));
        }

        Settle(entity, before, now, at);
    }

    /// <summary>
    /// Whether a component is written as it was. Keys in another order, 1.0 for 1, and a default now written out all
    /// count as the same, so tidying a file moves nothing.
    /// </summary>
    private static bool Same(SceneComponent before, SceneComponent now) =>
        JsonNode.DeepEquals(before.Json, now.Json) || (before.Value is { } was && now.Value is { } value && was.Equals(value));

    /// <summary>
    /// Takes off what the file no longer has. Another component may need the transform, so one the file had isn't taken
    /// off: it goes back to where the file's silence puts it. An entity that now holds children gets one when it has
    /// none. An entity whose file never had a transform is left where the game has it.
    /// </summary>
    private void Settle(Entity entity, PlannedEntity before, PlannedEntity now, Transform? at)
    {
        bool dropped = TakeOff(entity, before, now);
        if (now.Written.Values.Any(component => component.Value is Transform))
        {
            return;
        }

        if (dropped || (now.Holds && !_world.Has<Transform>(entity)))
        {
            _world.Add(entity, at ?? Transform.Identity);
        }
    }

    /// <summary>
    /// Takes off the components the file no longer has. One that a component still in the file requires goes back to
    /// the value that brings, as a rebuild would give it. A transform stays on, and the answer is whether the file had one.
    /// </summary>
    private bool TakeOff(Entity entity, PlannedEntity before, PlannedEntity now)
    {
        bool hadTransform = false;
        int[]? kept = null;
        foreach (var (_, was) in before.Written.Where(written => !now.Written.ContainsKey(written.Key)))
        {
            object value = ValueOf(was);
            hadTransform |= value is Transform;
            if (value is Transform)
            {
                continue;
            }

            var kind = BoxedComponent.Of(value);
            kept ??= [.. now.Written.Values.Select(component => BoxedComponent.Of(ValueOf(component)).TypeId(_world))];
            if (_world.Archetypes.Required.Bringing(kept, kind.TypeId(_world)) is { } requirement)
            {
                requirement.SetOn(_world, entity);
            }
            else
            {
                kind.RemoveFrom(_world, entity);
            }
        }

        return hadTransform;
    }

    /// <summary>A component as it is in the world. One that names entities is made with none, which is enough to know its type.</summary>
    private object ValueOf(SceneComponent component) => component.Value ?? library.Components.Make(component, _ => default);
}
