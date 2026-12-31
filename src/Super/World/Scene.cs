namespace Super;

/// <summary>Marks an entity as one a scene spawned, so it goes when the scene does.</summary>
internal readonly record struct SceneMember(int Scene);

/// <summary>
/// One built scene: what <see cref="Scenes.Go(Action{Scene}, Transition)"/> hands its build function. Entities spawned through it belong to the
/// scene and are destroyed when the game goes to another, along with their children. Entities spawned straight on the
/// <see cref="World"/> belong to no scene and stay, such as a party or the music.
/// </summary>
public sealed class Scene
{
    private readonly SceneLibrary _files;

    internal Scene(World world, SceneLibrary files, int id, Action<Scene> build)
    {
        World = world;
        _files = files;
        Id = id;
        Build = build;
    }

    /// <summary>The world the scene's entities live in.</summary>
    public World World { get; }

    internal int Id { get; }

    internal Action<Scene> Build { get; }

    /// <summary>The scene file the game went to, as it is in the world, or null for a scene built in code.</summary>
    internal SceneCopy? Opened { get; set; }

    /// <summary>
    /// The entity at a path in the scene file the game went to, such as <c>door/handle</c>: the names from the top of
    /// the file down. Null when the file has no entity there, when the game has destroyed it, or when the scene was built
    /// in code.
    /// </summary>
    public Entity? Find(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return Opened?.Find(World, path);
    }

    /// <summary>
    /// The entity at a path inside a copy that <see cref="Spawn(string, Transform?)"/> or
    /// <see cref="SpawnPrefab"/> placed, counted from the entity it gave: <c>flame</c> for
    /// the torch's flame. Null when there's none there, or when the entity isn't such a copy.
    /// </summary>
    public Entity? Find(Entity copy, string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return World.IsAlive(copy) && World.Has<PlacedCopy>(copy) ? World.Get<PlacedCopy>(copy).Copy.Find(World, path) : null;
    }

    /// <summary>Makes an entity that belongs to the scene, like <see cref="WorldSpawn.Spawn{T1}"/>.</summary>
    public Entity Spawn<T1>(in T1 first)
        where T1 : struct =>
        new WorldSpawn.Spawning(World, Id).Fill(in first);

    /// <summary>Makes an entity that belongs to the scene, like <see cref="WorldSpawn.Spawn{T1, T2}"/>.</summary>
    public Entity Spawn<T1, T2>(in T1 first, in T2 second)
        where T1 : struct
        where T2 : struct =>
        new WorldSpawn.Spawning(World, Id).Fill(in first, in second);

    /// <summary>Makes an entity that belongs to the scene, like <see cref="WorldSpawn.Spawn{T1, T2, T3}"/>.</summary>
    public Entity Spawn<T1, T2, T3>(in T1 first, in T2 second, in T3 third)
        where T1 : struct
        where T2 : struct
        where T3 : struct =>
        new WorldSpawn.Spawning(World, Id).Fill(in first, in second, in third);

    /// <summary>Makes an entity that belongs to the scene, like <see cref="WorldSpawn.Spawn{T1, T2, T3, T4}"/>.</summary>
    public Entity Spawn<T1, T2, T3, T4>(in T1 first, in T2 second, in T3 third, in T4 fourth)
        where T1 : struct
        where T2 : struct
        where T3 : struct
        where T4 : struct =>
        new WorldSpawn.Spawning(World, Id).Fill(in first, in second, in third, in fourth);

    /// <summary>Makes an entity that belongs to the scene, like <see cref="WorldSpawn.Spawn{T1, T2, T3, T4, T5}"/>.</summary>
    public Entity Spawn<T1, T2, T3, T4, T5>(in T1 first, in T2 second, in T3 third, in T4 fourth, in T5 fifth)
        where T1 : struct
        where T2 : struct
        where T3 : struct
        where T4 : struct
        where T5 : struct =>
        new WorldSpawn.Spawning(World, Id).Fill(in first, in second, in third, in fourth, in fifth);

    /// <summary>
    /// Makes an entity that belongs to the scene from any number of components, like
    /// <see cref="WorldSpawn.Spawn(World, ReadOnlySpan{object})"/>.
    /// </summary>
    public Entity Spawn(params ReadOnlySpan<object> components) => new WorldSpawn.Spawning(World, Id).Fill(components);

    /// <summary>
    /// Places a copy of a scene file in this scene, by the file's name in <c>content/scenes</c> with no extension, such
    /// as <c>rooms/hall</c>, and gives its top entity. A file with more than one entity at the top gets an entity of
    /// its own to hold them, and that's the one given. The first copy reads the file, and any mistake in it stops here
    /// with a <see cref="ContentException"/>, so spawn one while loading if play can't wait for that.
    /// </summary>
    /// <param name="name">The scene's name.</param>
    /// <param name="at">
    /// Where to place it, or null for where it was made. The top entity's own transform counts from there, so a hall
    /// that's half size in its file still is.
    /// </param>
    public Entity Spawn(string name, Transform? at = null)
    {
        return _files.Place(this, SceneNames.SceneNamed(name), at);
    }

    /// <summary>
    /// Places a copy of a prefab in this scene, by its file's name in <c>content/prefabs</c> with no extension, such as
    /// <c>props/torch</c>, and gives its top entity. The first copy reads the file, and any mistake in it stops here with
    /// a <see cref="ContentException"/>, so spawn one while loading if play can't wait for that.
    /// </summary>
    /// <param name="name">The prefab's name.</param>
    /// <param name="at">Where to place it, as for <see cref="Spawn(string, Transform?)"/>.</param>
    public Entity SpawnPrefab(string name, Transform? at = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        return _files.Place(this, SceneNames.PrefabNamed(name), at);
    }

    /// <summary>Destroys every entity the scene spawned, as the next scene opens.</summary>
    // Members are gathered first, since destroying one moves the rows after it.
    internal void Destroy()
    {
        int memberType = World.Archetypes.TypeIdOrMissing<SceneMember>();
        if (memberType < 0)
        {
            return;
        }

        var members = new List<Entity>();
        int index = -1;
        while (World.Archetypes.NextMatching(ref index, default(ComponentMask).With(memberType)) is { } archetype)
        {
            var tags = archetype.Column<SceneMember>(memberType).Values;
            for (int i = 0; i < archetype.Count; i++)
            {
                if (tags[i].Scene == Id)
                {
                    members.Add(archetype.Entities[i]);
                }
            }
        }

        foreach (var member in members)
        {
            if (World.IsAlive(member))
            {
                World.Destroy(member);
            }
        }
    }
}
