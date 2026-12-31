namespace Super;

/// <summary>
/// A scene loading behind a cover, as <see cref="Scenes.Loading"/>: the cover stays at its colour until the scene's
/// models and textures are loaded and its lighting has settled, so nobody sees either arrive.
/// </summary>
public sealed class SceneLoading
{
    // Frames the new scene must have been drawn, with its content in, before the lighting's word is trusted.
    private const int FramesToTrust = 2;

    private readonly Transitions _transitions;
    private readonly Content _content;
    private readonly GameStats _stats;
    private readonly GameTime _time;
    private readonly List<Action> _started = [];
    private readonly List<Action> _done = [];

    // Whether the new scene is in, how long the cover may wait for it and has, and the frame to trust lighting from.
    private bool _swapped;
    private float _maxWait;
    private float _waited;
    private int _trustFrom;

    internal SceneLoading(Transitions transitions, Content content, GameStats stats, GameTime time)
    {
        _transitions = transitions;
        _content = content;
        _stats = stats;
        _time = time;
    }

    /// <summary>
    /// Whether a load is covering the screen: from the call until the scene is ready and the cover starts to lift.
    /// Draw a loading screen in <c>Ui</c> while it's true; the interface shows on top of the cover.
    /// </summary>
    public bool IsActive { get; private set; }

    /// <summary>
    /// How far the load has come, from 0 to 1, for a bar. Content fills the first nine tenths. Lighting has no
    /// measure, so it is the last tenth, and the bar waits there until the light is in. 1 when nothing is loading.
    /// </summary>
    public float Progress => IsActive ? (_swapped ? _content.Progress : 0f) * 0.9f : 1f;

    /// <summary>Runs <paramref name="hook"/> each time a load starts, before the cover fades out.</summary>
    public void OnStarted(Action hook) => _started.Add(hook ?? throw new ArgumentNullException(nameof(hook)));

    /// <summary>
    /// Runs <paramref name="hook"/> each time a loaded scene is ready, as the cover starts to lift. It runs between
    /// ticks, so it can't read input.
    /// </summary>
    public void OnDone(Action hook) => _done.Add(hook ?? throw new ArgumentNullException(nameof(hook)));

    /// <summary>Starts a load, after its fade has been played. One still fading out carries on as it was.</summary>
    internal void Begin(float maxWait)
    {
        _maxWait = maxWait;
        _transitions.HoldAtCut = true;
        if (IsActive)
        {
            return;
        }

        IsActive = true;
        Run(_started);
    }

    /// <summary>The scene was swapped in: the wait for it starts.</summary>
    internal void Swapped(bool covered)
    {
        if (!IsActive)
        {
            return;
        }

        _swapped = true;
        _waited = 0f;
        _trustFrom = _stats.LightingChecks;
        Wait(covered);
    }

    /// <summary>Lifts the cover once the scene is ready, or has been waited for long enough. Runs at the end of a tick.</summary>
    internal void Wait(bool covered)
    {
        if (!IsActive || !_swapped)
        {
            return;
        }

        if (!_content.IsLoaded)
        {
            // What arrives changes the picture, so the lighting has to be looked at again after it.
            _trustFrom = _stats.LightingChecks;
        }

        // Without a window nothing counts frames, and the lighting is always settled.
        bool drawn = _stats.LightingChecks == 0 || _stats.LightingChecks - _trustFrom >= FramesToTrust;
        bool ready = _content.IsLoaded && drawn && _stats.LightingSettled;
        if (ready || !covered || _waited >= _maxWait)
        {
            Finish();
            return;
        }

        _waited += _time.TickSeconds;
    }

    /// <summary>Ends a load whose scene is in, and lets its cover lift.</summary>
    internal void Finish()
    {
        if (!IsActive || !_swapped)
        {
            return;
        }

        IsActive = false;
        _swapped = false;
        _transitions.HoldAtCut = false;
        Run(_done);
    }

    private static void Run(List<Action> hooks)
    {
        foreach (var hook in hooks.ToArray())
        {
            hook();
        }
    }
}

/// <summary>Loading a scene behind a cover, on <see cref="Scenes"/>.</summary>
public static class SceneLoads
{
    /// <summary>
    /// Goes to a new scene behind a cover, and lifts the cover only once the scene is ready to be seen: its models and
    /// textures are loaded and its lighting has settled. The cover fades out, the scene is swapped and drawn behind
    /// it, and it stays at its colour until then. <c>Update</c> keeps running throughout, so check
    /// <c>scenes.Loading.IsActive</c> where the game should wait.
    /// </summary>
    /// <param name="scenes">The game's scenes.</param>
    /// <param name="build">Builds the scene, as for <see cref="Scenes.Go(Action{Scene}, Transition)"/>.</param>
    /// <param name="cover">A fade to cover with. Left out, 0.6 seconds to black.</param>
    /// <param name="maxWait">
    /// The longest the cover stays at its colour, in seconds. Making baked lighting can take minutes, so past this the
    /// scene shows as it is.
    /// </param>
    public static void Load(this Scenes scenes, Action<Scene> build, Transition? cover = null, float maxWait = 10f)
    {
        scenes.Go(build, Cover(cover, maxWait));
        scenes.Loading.Begin(maxWait);
    }

    /// <summary>Loads a scene file, by its name in <c>content/scenes</c>, as <see cref="Scenes.Go(string, Transition?)"/> goes to one.</summary>
    public static void Load(this Scenes scenes, string name, Transition? cover = null, float maxWait = 10f)
    {
        scenes.Go(name, Cover(cover, maxWait));
        scenes.Loading.Begin(maxWait);
    }

    private static Transition Cover(Transition? cover, float maxWait)
    {
        cover ??= Transition.Fade(0.6f);
        if (cover.Kind != TransitionKind.Fade)
        {
            throw new ArgumentException("A load is covered by a fade, such as Transition.Fade(0.6f). The other transitions show the scene at once.", nameof(cover));
        }

        if (!(maxWait >= 0f))
        {
            throw new ArgumentOutOfRangeException(nameof(maxWait), maxWait, "The longest wait must be zero or more seconds.");
        }

        return cover;
    }
}
