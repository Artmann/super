namespace Super;

/// <summary>
/// Swaps what's in the world: <c>Go</c> destroys the open scene's entities and builds the next. Ask for it in
/// your game's constructor. Scenes are for where in the world the game is; <see cref="States{TState}"/> are for where
/// the game is, such as a menu or paused, and a game can use either or both.
/// </summary>
public sealed class Scenes(World world, Transitions transitions, Content content)
{
    private Action<Scene>? _next;
    private int _built;

    // How many times the content had been read again when the open scene last matched its files.
    private int _reloads;

    // A transition to start at the swap, for the kinds that show the old picture over the new.
    private Transition? _atSwap;

    // The transition the last Go started, so IsChanging can tell it's still on screen.
    private Transition? _started;

    // A fade is going out: the swap waits for its cut, which sets _cutDue.
    private bool _waitingForCut;
    private bool _cutDue;

    // What holds the scene files spawned to outlive every scene. Its entities are members of no scene.
    private Scene? _lasting;
    private int _lastingReloads;

    /// <summary>The world the scenes are built in, for the loop's own steps over it.</summary>
    internal World World => world;

    /// <summary>The open scene, or none before the first <c>Go</c>.</summary>
    public Scene? Current { get; private set; }

    /// <summary>Whether a <c>Go</c> hasn't swapped yet, or its transition is still on screen.</summary>
    public bool IsChanging => _next is not null || (_started is not null && ReferenceEquals(transitions.Playing, _started));

    /// <summary>
    /// Goes to a new scene once this tick ends: the tick finishes in the old one, then its entities are destroyed and
    /// <paramref name="build"/> runs. Asking twice in a tick keeps the last. The build can't read input, as it runs
    /// between ticks. With a fade, the swap waits for the end of the tick the screen is all colour, and asking again
    /// before then only changes what gets built. The other transitions start at the swap and show the old picture
    /// going.
    /// </summary>
    public void Go(Action<Scene> build, Transition? transition = null)
    {
        ArgumentNullException.ThrowIfNull(build);
        _next = build;
        if (_waitingForCut)
        {
            return;
        }

        _atSwap = null;
        if (transition is null)
        {
            return;
        }

        if (transition.Kind != TransitionKind.Fade)
        {
            _atSwap = transition;
            return;
        }

        _waitingForCut = true;
        _cutDue = false;
        _started = transition;
        transitions.Play(transition, () => _cutDue = true);
    }

    /// <summary>
    /// Goes to a scene file, by its name in <c>content/scenes</c> with no extension, such as <c>crypt</c>, the way
    /// <see cref="Go(Action{Scene}, Transition)"/> goes to one built in code. The file is read now and not at the swap,
    /// so the models it names start loading, and any mistake in it stops here with a <see cref="ContentException"/>.
    /// </summary>
    public void Go(string name, Transition? transition = null)
    {
        var files = content.Data.Scenes;
        files.Get(SceneNames.SceneNamed(name));
        Go(scene => files.Open(scene, name), transition);
    }

    /// <summary>
    /// Builds the open scene again from the start, once this tick ends, for a restart or after a code change. After a
    /// <c>Go</c> that hasn't swapped yet it does nothing, as that scene is about to be built fresh anyway.
    /// A transition covers it the way it covers a <c>Go</c>.
    /// </summary>
    public void Rebuild(Transition? transition = null)
    {
        if (_next is not null)
        {
            return;
        }

        if (Current is null)
        {
            throw new InvalidOperationException("There's no scene to rebuild yet. Call Go first.");
        }

        Go(Current.Build, transition);
    }

    /// <summary>
    /// Spawns a scene file that belongs to no scene, such as a sky, so <see cref="Go(string, Transition?)"/> and
    /// <see cref="Rebuild"/> leave it where it is. It still changes with its file when the file is saved while the game
    /// runs. Destroy the entity it gives to take it away. <see cref="Scene.Spawn(string, Transform?)"/> is the one that
    /// goes with its scene.
    /// </summary>
    /// <param name="name">The scene file's name, such as <c>sky</c>.</param>
    /// <param name="at">Where its top entity's transform counts from. Left out, it's where the file has it.</param>
    /// <returns>The file's top entity, or with more than one, a new entity that holds them.</returns>
    public Entity Spawn(string name, Transform? at = null) => Lasting().Spawn(name, at);

    /// <summary>
    /// Spawns a prefab that belongs to no scene, such as the player, the way <see cref="Spawn(string, Transform?)"/>
    /// spawns a scene file. <see cref="Scene.SpawnPrefab"/> is the one that goes with its scene.
    /// </summary>
    /// <param name="name">The prefab's name, such as <c>characters/player</c>.</param>
    /// <param name="at">Where its top entity's transform counts from. Left out, it's where the file has it.</param>
    /// <returns>The prefab's top entity.</returns>
    public Entity SpawnPrefab(string name, Transform? at = null) => Lasting().SpawnPrefab(name, at);

    private Scene Lasting()
    {
        if (_lasting is null)
        {
            _lasting = new Scene(world, content.Data.Scenes, WorldSpawn.NoScene, _ => { });
            _lastingReloads = content.Data.Reloads;
        }

        return _lasting;
    }

    /// <summary>Swaps in the scene asked for, at the end of a tick, after state changes, once a fade's cut is due.</summary>
    internal void Apply()
    {
        if (_next is not { } build || (_waitingForCut && !_cutDue))
        {
            Follow();
            return;
        }

        _next = null;
        _waitingForCut = false;
        _cutDue = false;
        if (_atSwap is { } transition)
        {
            _atSwap = null;
            _started = transition;
            transitions.Play(transition);
        }

        if (Current is { } old)
        {
            Clear(old.Id);
        }

        // The new scene is built from the files as they are now, so only what outlives scenes has to follow them.
        Current = new Scene(world, content.Data.Scenes, ++_built, build);
        _reloads = content.Data.Reloads;
        Follow();
        build(Current);
    }

    /// <summary>Changes the open scene, and what was spawned to outlive it, to match their files once those have been read again.</summary>
    /// <param name="now">Whether to do so also when the content wasn't, as with files a program on the link sent.</param>
    internal void Follow(bool now = false)
    {
        if (_lasting is { } lasting && (now || _lastingReloads != content.Data.Reloads))
        {
            _lastingReloads = content.Data.Reloads;
            content.Data.Scenes.Follow(lasting);
        }

        if (Current is { } open && (now || _reloads != content.Data.Reloads))
        {
            _reloads = content.Data.Reloads;
            content.Data.Scenes.Follow(open);
        }
    }

    // Members are gathered first, since destroying one moves the rows after it.
    private void Clear(int scene)
    {
        int memberType = world.Archetypes.TypeIdOrMissing<SceneMember>();
        if (memberType < 0)
        {
            return;
        }

        var members = new List<Entity>();
        int index = -1;
        while (world.Archetypes.NextMatching(ref index, default(ComponentMask).With(memberType)) is { } archetype)
        {
            var tags = archetype.Column<SceneMember>(memberType).Values;
            for (int i = 0; i < archetype.Count; i++)
            {
                if (tags[i].Scene == scene)
                {
                    members.Add(archetype.Entities[i]);
                }
            }
        }

        foreach (var member in members)
        {
            if (world.IsAlive(member))
            {
                world.Destroy(member);
            }
        }
    }
}
