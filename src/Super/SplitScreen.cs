using Rendition;

namespace Super;

/// <summary>How a <see cref="SplitScreen"/> looks: how much of the screen the second camera takes, and the line between.</summary>
public sealed record SplitOptions
{
    /// <summary>
    /// The part of the screen's width the second camera takes once the split is fully open, more than 0 and at most 1.
    /// Half by default.
    /// </summary>
    public float Share { get; init; } = 0.5f;

    /// <summary>How wide the line between the two cameras is, in pixels. Zero draws no line.</summary>
    public float DividerWidth { get; init; } = 4f;

    /// <summary>The colour of the line. Black by default.</summary>
    public Color DividerColor { get; init; } = Color.Black;
}

/// <summary>
/// Shows a second camera on the right of the screen beside the game's own on the left, with a line between them.
/// The split slides in from the right edge and back out again. Ask for it in your game's constructor.
/// Each camera keeps its target in the middle of its own half. The interface is drawn over both. It runs on real
/// ticks, so slow motion doesn't stretch a slide. See docs/split-screen.md.
/// </summary>
public sealed class SplitScreen(GameTime time)
{
    private readonly record struct Slide(float From, float To, float Seconds, Easing Easing);

    private Slide _slide;
    private long _ticks;
    private bool _sliding;
    private float _progress;
    private SplitOptions _options = new();

    /// <summary>Whether the split is open, or sliding in. It's false from the moment a slide out has finished.</summary>
    public bool IsOpen { get; private set; }

    /// <summary>
    /// How far open the split is, from 0 where the game's camera has the whole screen to 1 where the second camera has
    /// its full share. It moves through a slide, as of the tick that just ran.
    /// </summary>
    public float Progress => _sliding ? At(_ticks * time.TickSeconds) : _progress;

    /// <summary>
    /// The second camera. Set it again each frame to follow something. Its picture is made for the whole screen's shape
    /// and the right part of it shows, so a camera that frames its target well on a full screen does so here.
    /// </summary>
    public Camera Camera { get; set; }

    /// <summary>How the split looks. Takes effect on the next frame.</summary>
    public SplitOptions Options
    {
        get => _options;
        set
        {
            Check(value);
            _options = value;
        }
    }

    /// <summary>
    /// Opens the split on <paramref name="camera"/>, sliding in over <paramref name="seconds"/> from wherever it is
    /// now. Zero seconds opens it at once. Opening a split that is already open points it at the new camera.
    /// </summary>
    public void Open(Camera camera, float seconds = 0.6f, Easing easing = Easing.InOut) =>
        Open(camera, new SplitOptions(), seconds, easing);

    /// <summary>As <see cref="Open(Camera, float, Easing)"/>, with a look for the split.</summary>
    public void Open(Camera camera, SplitOptions options, float seconds = 0.6f, Easing easing = Easing.InOut)
    {
        Check(options);
        CheckSeconds(seconds);
        Camera = camera;
        _options = options;
        IsOpen = true;
        SlideTo(1f, seconds, easing);
    }

    /// <summary>
    /// Slides the split out over <paramref name="seconds"/>, from wherever it is now, and closes it. Zero seconds closes
    /// it at once. Does nothing while it's closed.
    /// </summary>
    public void Close(float seconds = 0.6f, Easing easing = Easing.InOut)
    {
        CheckSeconds(seconds);
        if (!IsOpen)
        {
            return;
        }

        SlideTo(0f, seconds, easing);
    }

    /// <summary>
    /// Slides an open split to <paramref name="progress"/>, from 0 to 1, over <paramref name="seconds"/>. Does nothing
    /// while it's closed.
    /// </summary>
    public void Move(float progress, float seconds, Easing easing = Easing.InOut)
    {
        CheckSeconds(seconds);
        if (!(progress >= 0f && progress <= 1f))
        {
            throw new ArgumentOutOfRangeException(nameof(progress), progress, "A split's progress goes from 0 to 1.");
        }

        if (IsOpen)
        {
            SlideTo(progress, seconds, easing);
        }
    }

    /// <summary>Moves on a tick, before the game's Update.</summary>
    internal void BeforeUpdate()
    {
        if (!_sliding)
        {
            return;
        }

        _ticks++;

        // A frame shows the time between the last tick and this one, so once the tick before this reached the end,
        // every frame from here on shows it finished.
        if ((_ticks - 1) * time.TickSeconds >= _slide.Seconds)
        {
            Finish();
        }
    }

    /// <summary>Puts the split on a frame, after the game and any cutscene have placed the camera.</summary>
    internal void Apply(View view)
    {
        view.Effects.Look.Split = null;
        if (!IsOpen)
        {
            return;
        }

        float progress = _sliding ? At(MathF.Max(0f, (_ticks - 1 + view.Blend) * time.TickSeconds)) : _progress;

        float edge = 1f - _options.Share * Math.Clamp(progress, 0f, 1f);
        if (!SplitSums.Shows(edge))
        {
            return;
        }

        view.Effects.Look.Split = new ViewSplit(Camera, edge, _options.DividerWidth, _options.DividerColor);
    }

    /// <summary>Where the slide is this many seconds in.</summary>
    private float At(float seconds)
    {
        float through = Math.Clamp(seconds / _slide.Seconds, 0f, 1f);
        return _slide.From + (_slide.To - _slide.From) * Ease.Apply(_slide.Easing, through);
    }

    private void SlideTo(float to, float seconds, Easing easing)
    {
        // From where a slide under way has got to, so a new one carries on from there rather than jumping.
        _slide = new Slide(Progress, to, seconds, easing);
        _ticks = 0;
        if (seconds <= 0f)
        {
            Finish();
            return;
        }

        _sliding = true;
    }

    private void Finish()
    {
        _sliding = false;
        _progress = _slide.To;
        if (_progress <= 0f)
        {
            IsOpen = false;
        }
    }

    private static void CheckSeconds(float seconds)
    {
        if (!(seconds >= 0f) || !float.IsFinite(seconds))
        {
            throw new ArgumentOutOfRangeException(nameof(seconds), seconds, "A split's slide can't take a negative time.");
        }
    }

    private static void Check(SplitOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (!(options.Share > 0f && options.Share <= 1f))
        {
            throw new ArgumentOutOfRangeException(nameof(options), options.Share, "A split's share of the screen must be more than 0 and at most 1.");
        }

        if (!(options.DividerWidth >= 0f) || !float.IsFinite(options.DividerWidth))
        {
            throw new ArgumentOutOfRangeException(nameof(options), options.DividerWidth, "A split's line can't have a negative width.");
        }
    }
}

/// <summary>What a view shows of a <see cref="SplitScreen"/> this frame: the second camera and where the line stands.</summary>
internal readonly record struct ViewSplit(Camera Camera, float Edge, float DividerWidth, Color DividerColor);

/// <summary>The small sums behind a split.</summary>
internal static class SplitSums
{
    /// <summary>The narrowest the second picture can be before it isn't drawn, as a share of the screen's width.</summary>
    private const float MinimumShare = 0.005f;

    /// <summary>Whether a split with its line here shows a second picture.</summary>
    public static bool Shows(float edge) => 1f - edge >= MinimumShare;
}
