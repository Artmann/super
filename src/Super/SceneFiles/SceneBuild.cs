using System.Numerics;

namespace Super;

/// <summary>Builds the scenes of a <see cref="SceneLibrary"/> into a world, for the scene that's open there.</summary>
internal static class SceneBuild
{
    /// <summary>Makes a scene's entities, as the scene the game went to.</summary>
    public static void Open(this SceneLibrary library, Scene scene, string name)
    {
        var copy = new SceneCopy(name, library.Get(name).Plan, [], null, null, placed: false);
        library.Build(scene, copy, _ => scene.Opened = copy);
    }

    /// <summary>
    /// Places a copy of a scene in the one that's open, and gives its top entity, or an entity that holds them when it has
    /// more than one. <paramref name="at"/> is counted as if the copy were a child of an entity there.
    /// </summary>
    public static Entity Place(this SceneLibrary library, Scene scene, string name, Transform? at)
    {
        var plan = library.Get(name).Plan;
        if (plan.Tops == 1)
        {
            var copy = new SceneCopy(name, plan, [], null, at, placed: true);
            return library.Build(scene, copy, made => scene.World.Add(made[0], new PlacedCopy(copy)))[0];
        }

        var group = scene.Spawn(at ?? Transform.Identity);
        var held = new SceneCopy(name, plan, [], group, null, placed: true);
        scene.World.Add(group, new PlacedCopy(held));
        library.Build(scene, held, _ => { });
        return group;
    }

    /// <summary>
    /// Makes a copy's entities all at once, so an <c>OnAdded</c> handler sees the whole of it. The copy knows its
    /// entities, and <paramref name="register"/> has run, before any handler does: a handler can find an entity by its path,
    /// and one that throws leaves a copy that still follows its file.
    /// </summary>
    private static Entity[] Build(this SceneLibrary library, Scene scene, SceneCopy copy, Action<Entity[]> register)
    {
        var world = scene.World;
        var plan = copy.Plan;
        var (under, at) = (copy.Under, copy.At);
        var made = new Entity[plan.Entities.Count];
        // As during a query, every change waits for the end.
        world.BeginIteration();
        try
        {
            for (int i = 0; i < made.Length; i++)
            {
                var entity = plan.Entities[i];
                Entity? parent = entity.Parent < 0 ? under : made[entity.Parent];
                object[] components = entity.Parent < 0 && at is { } place ? Moved(entity.Components, place) : entity.Components;
                made[i] = parent is { } above ? scene.Spawn([.. components, new Parent(above)]) : scene.Spawn(components);
            }

            for (int i = 0; i < made.Length; i++)
            {
                foreach (var component in plan.Entities[i].Naming)
                {
                    object value = library.Components.Make(component, path => made[plan.PlaceOf(path)]);
                    BoxedComponent.Of(value).AddTo(world, made[i], value);
                }
            }

            copy.Made = made;
            register(made);
        }
        finally
        {
            world.EndIteration();
        }

        return made;
    }

    /// <summary>The components with their transform counted from another place.</summary>
    internal static object[] Moved(object[] components, Transform place) =>
        [.. components.Where(component => component is not Transform), Moved(components.OfType<Transform>().FirstOrDefault(Transform.Identity), place)];

    /// <summary>A transform counted from another place.</summary>
    internal static Transform Moved(Transform own, Transform place) => new(
        place.Position + Vector3.Transform(place.Scale * own.Position, place.Rotation),
        place.Rotation * own.Rotation,
        place.Scale * own.Scale);
}
