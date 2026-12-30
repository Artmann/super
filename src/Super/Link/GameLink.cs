using System.Diagnostics;
using System.Text.Json;

namespace Super;

/// <summary>
/// Lets another program on the same machine look inside a running game and pause it, as <c>--link</c> asks. What they
/// say to each other is lines of text, listed in docs/game-link.md. This is the side of the game's own thread, which
/// comes by once a frame: <see cref="LinkListener"/> takes the calls and <see cref="LinkCaller"/> reads and sends. While
/// nobody is on the line it only looks at one field each frame.
/// </summary>
internal sealed class GameLink : IDisposable
{
    /// <summary>The version of what's said on the link. It goes up when an older program couldn't follow it any more.</summary>
    public const int Version = 1;

    /// <summary>How long requests may take in one frame before the rest wait for the next, so the window goes on.</summary>
    private static readonly TimeSpan MostTime = TimeSpan.FromMilliseconds(50);

    private readonly GameLoop _host;
    private readonly LinkConsole _console;
    private readonly LinkListener _listener;
    private readonly LinkPause _pause;
    private readonly LinkShowing _showing;
    private readonly LinkHolding _holding;
    private readonly LinkRequests _asked;

    // Who it last saw on the line, and what that one asked for.
    private LinkCaller? _caller;
    private long _requests;

    private GameLink(GameLoop host, Scenes scenes, LinkConsole console, LinkListener listener, JsonSerializerOptions values)
    {
        _host = host;
        _console = console;
        _listener = listener;
        _pause = new LinkPause(host);
        _showing = new LinkShowing(host, scenes);
        _holding = new LinkHolding(scenes.World);
        _asked = new LinkRequests(host, scenes, _pause, _showing, _holding, values);
    }

    /// <summary>Whether the game stands still because the program on the line asked.</summary>
    public bool Paused => _pause.On;

    /// <summary>Starts to listen at a path, where there must be no file yet. What stops it is a mistake in the options.</summary>
    /// <param name="title">The game's title, which who calls is told.</param>
    /// <param name="console">What hears the game print.</param>
    public static GameLink Open(string path, string title, GameLoop host, Scenes scenes, LinkConsole console)
    {
        string[] hello = [$"super-link {Version}", $"game {LinkLines.Quoted(title)} {host.Time.TicksPerSecond}"];
        var values = LinkValues.Options(host.Content);
        return new GameLink(host, scenes, console, LinkListener.Open(path, values, hello), values);
    }

    /// <summary>
    /// One frame's play, in place of <see cref="LoopSteps.Step"/>: does what the program on the line asked for, runs the
    /// ticks due unless it paused the game, and shows it the world after them. Returns how many ticks ran.
    /// </summary>
    public int Step(FixedStepClock clock, double elapsedSeconds)
    {
        long before = _host.Time.Tick;
        var onLine = _listener.OnLine is { Gone: false } there ? there : null;
        if (!ReferenceEquals(_caller, onLine))
        {
            Meet(onLine);
        }

        Answer();
        if (Paused)
        {
            clock.Hold();
        }
        else
        {
            _host.Step(clock, elapsedSeconds);
        }

        int ticks = (int)(_host.Time.Tick - before);
        _showing.Show(_caller, ticks);
        if (_caller is { Asked.IsDone: true } done && !_showing.Owes)
        {
            done.End();
        }

        return ticks;
    }

    /// <summary>Stops listening and lets go of who is on the line.</summary>
    public void Dispose()
    {
        _console.Caller = null;
        _listener.Dispose();
    }

    /// <summary>Starts over with someone new on the line. What the one before paused or held goes on, as that one is gone.</summary>
    private void Meet(LinkCaller? caller)
    {
        _pause.End();
        _holding.ReleaseAll();
        _caller = _console.Caller = caller;
        _requests = 0;
        _showing.Reset();
        caller?.Say("playing");
    }

    /// <summary>Does what was asked since the last frame, or as much of it as there's time for.</summary>
    private void Answer()
    {
        long start = Stopwatch.GetTimestamp();
        while (_caller is { } caller && Stopwatch.GetElapsedTime(start) < MostTime && caller.Asked.TryTake(out string? request))
        {
            _requests++;
            string? refused = _asked.Do(caller, request);
            caller.Say(refused is null ? $"ok {_requests}" : $"refused {_requests} {LinkLines.Quoted(refused)}");
        }
    }
}
