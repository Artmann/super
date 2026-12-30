namespace Super;

/// <summary>How saved code can get into the running game.</summary>
internal enum CodeReloads
{
    /// <summary>Not without a restart, as in a plain <c>dotnet run</c>.</summary>
    Never,

    /// <summary>With an IDE's hot reload, which may wait for the user to ask for it.</summary>
    Ide,

    /// <summary>By itself, under <c>dotnet watch</c>.</summary>
    DotnetWatch,
}

/// <summary>What can change while the game runs, besides its code.</summary>
internal enum ReloadPart
{
    Shaders,
    Content,
}

/// <summary>How things stand, which picks the colour of the line's dot.</summary>
internal enum ReloadTone
{
    Good,
    Busy,
    Bad,
}

/// <summary>What the line says.</summary>
internal readonly record struct ReloadLine(ReloadTone Tone, string Text);

/// <summary>
/// Whether the running game has the newest code, shaders and content, which a small line at the top left shows while a
/// game is run from source in a window. See "Is my change in?" in docs/hot-reload.md. A published game, a screenshot, a
/// recording and a test never show it.
/// </summary>
public sealed class ReloadStatus
{
    /// <summary>
    /// How long a save may take to be applied before the line says it wasn't. Nothing tells the game that an update
    /// failed. Later is fine: when the update lands after all, the line says so.
    /// </summary>
    private static readonly TimeSpan ApplyingTime = TimeSpan.FromSeconds(5);

    private readonly TimeProvider _time;
    private CodeReloads _code;
    private bool _watching;

    // The newest of the start, and shaders and content that got in, with its timestamp. Saves knows about code.
    private (string What, long At) _newest;

    // The line as last worked out and what it was worked out from, so a frame with nothing new makes no garbage.
    private ReloadStanding _shownFor;
    private ReloadLine _line;

    public ReloadStatus()
        : this(TimeProvider.System)
    {
    }

    internal ReloadStatus(TimeProvider time) => _time = time;

    /// <summary>
    /// Whether the line shows while the game is run from source. On unless the game or <see cref="ToggleKey"/> turns
    /// it off, or the game is started with the environment variable SUPER_RELOAD_LINE set to "off".
    /// </summary>
    public bool Shown { get; set; } = true;

    /// <summary>
    /// The key that shows and hides the line, F2 unless the game picks another. The game never sees this key while it
    /// is run from source; a published game gets every key. Null turns the key off.
    /// </summary>
    public Key? ToggleKey { get; set; } = Key.F2;

    /// <summary>Which saves of the game's code are waiting.</summary>
    internal SourceSaves Saves { get; } = new();

    /// <summary>The shaders whose newest version the game couldn't take in.</summary>
    internal IReadOnlyList<string> BrokenShaders { get; set; } = [];

    /// <summary>Whether shaders are no longer reloaded, since their sources moved to another commit.</summary>
    internal bool ShadersNeedRestart { get; set; }

    /// <summary>Whether the newest content couldn't be cooked or read.</summary>
    internal bool ContentBroken { get; set; }

    /// <summary>What the line says now, or null when it isn't shown.</summary>
    internal ReloadLine? Line
    {
        get
        {
            if (!_watching || !Shown || !Saves.Ready)
            {
                return null;
            }

            var standing = Look();
            if (standing != _shownFor)
            {
                _shownFor = standing;
                _line = ReloadWords.Write(standing, _code);
            }

            return _line;
        }
    }

    /// <summary>Starts the line, for a game run from source in a window.</summary>
    /// <param name="code">How saved code gets into the game.</param>
    /// <param name="restarted">Whether <c>dotnet watch</c> started the game again after an edit it couldn't apply.</param>
    internal void Watch(CodeReloads code, bool restarted)
    {
        _watching = true;
        _code = code;
        _newest = (restarted ? "restarted" : "started", _time.GetTimestamp());
    }

    /// <summary>Notes that saved shaders or content just got into the game.</summary>
    internal void Updated(ReloadPart part) =>
        _newest = (part == ReloadPart.Shaders ? "shaders updated" : "content updated", _time.GetTimestamp());

    /// <summary>
    /// Takes a key from the window before the game sees it: the toggle key flips <see cref="Shown"/> when pressed.
    /// Returns whether the key was the toggle key, which the game then never hears of.
    /// </summary>
    internal bool TakeKey(Key key, bool pressed)
    {
        if (!_watching || key != ToggleKey)
        {
            return false;
        }

        if (pressed)
        {
            Shown = !Shown;
        }

        return true;
    }

    /// <summary>What needs the user to do something comes before what doesn't.</summary>
    private ReloadStanding Look()
    {
        var pending = Saves.Pending;
        if (Problem(pending) is { } problem)
        {
            return problem;
        }

        if (pending is not null)
        {
            return new ReloadStanding(ReloadState.Applying, pending);
        }

        long appliedAt = Saves.AppliedAt;
        var (what, at) = appliedAt != 0 && appliedAt >= _newest.At ? ("code updated", appliedAt) : _newest;
        return new ReloadStanding(ReloadState.UpToDate, what, ReloadWords.AgeSteps(_time.GetElapsedTime(at)));
    }

    /// <summary>The first thing the user has to do something about, or null when there's none.</summary>
    private ReloadStanding? Problem(PendingSaves? pending)
    {
        if (pending is not null && (_code == CodeReloads.Never || _time.GetElapsedTime(pending.SavedAt) > ApplyingTime))
        {
            return new ReloadStanding(ReloadState.CodeWaits, pending);
        }

        if (BrokenShaders.Count > 0)
        {
            return new ReloadStanding(ReloadState.ShadersBroken, BrokenShaders);
        }

        if (ShadersNeedRestart)
        {
            return new ReloadStanding(ReloadState.ShadersMoved);
        }

        return ContentBroken ? new ReloadStanding(ReloadState.ContentBroken) : null;
    }
}
