using System.Globalization;
using System.Text.Json;

namespace Super;

/// <summary>Does what programs on the link ask of a game, on the game's thread and between its ticks.</summary>
/// <param name="holding">What takes hold of entities for the program.</param>
/// <param name="values">How the link shows components.</param>
internal sealed class LinkRequests(GameLoop host, Scenes scenes, LinkPause pause, LinkShowing showing, LinkHolding holding, JsonSerializerOptions values)
{
    /// <summary>The most ticks one request can ask for, so a slip of the hand doesn't hang the game.</summary>
    private const int MostSteps = 10_000;

    private readonly LinkSetting _setting = new(scenes.World, host.Content);
    private readonly LinkFiles _files = new(scenes, host.Content.Data.Scenes);

    /// <summary>Does what a request asks. Returns why not, or null. Words after the ones it knows are left for a later version.</summary>
    public string? Do(LinkCaller caller, string request)
    {
        string[] words = request.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return words switch
        {
            // What a program says of itself changes nothing here.
            ["super-link", ..] => null,
            ["watch" or "unwatch", var topic, ..] => Watch(caller, topic, words[0] == "watch"),
            ["pause" or "resume", ..] => Pause(caller, words[0] == "pause"),
            ["step", ..] => Play(caller, words.ElementAtOrDefault(1) ?? "1"),
            ["set", ..] => Set(request),
            ["files", ..] => Files(request),
            ["hold" or "release", ..] => Hold(request, words),
            ["capture", ..] => Capture(caller, words.ElementAtOrDefault(1)),
            _ => $"There's no request {(words.FirstOrDefault() ?? "here")}. This game knows watch, unwatch, pause, step, resume, set, files, hold, release and capture.",
        };
    }

    private string? Watch(LinkCaller caller, string topic, bool on)
    {
        switch (topic)
        {
            case "log":
                caller.WatchesLog = on;
                return null;
            case "entities":
                showing.Watch(caller, on);
                return null;
            default:
                return $"There's nothing called {topic} to watch. There is log and entities.";
        }
    }

    private string? Pause(LinkCaller caller, bool on)
    {
        if (on ? pause.Begin() : pause.End())
        {
            caller.Say(on ? "paused" : "playing");
        }

        return null;
    }

    private string? Hold(string request, string[] words) =>
        words[0] == "hold" ? holding.Hold(words.ElementAtOrDefault(1)) : holding.Release(request);

    private string? Set(string request)
    {
        // Also when it's refused, as the game's own code may have changed something before it failed.
        showing.Changed();
        return _setting.Set(request);
    }

    private string? Files(string request)
    {
        // Also when it's refused, as with a set.
        showing.Changed();
        return _files.Take(request);
    }

    /// <summary>Tells the program the game's entities as a scene file, after what such a file can't hold.</summary>
    /// <param name="id">The entity to tell of with what's under it, or null for all of them.</param>
    private string? Capture(LinkCaller caller, string? id)
    {
        var only = id is null ? null : LinkLines.Find(scenes.World, id);
        if (id is not null && only is null)
        {
            return LinkLines.NoEntity(id);
        }

        try
        {
            var (text, gaps) = SceneCapture.Of(scenes.World, scenes.Current, host.Content, values, only);
            foreach (var gap in gaps)
            {
                caller.Say($"left-out {LinkLines.Word(gap.What)} {gap.Entities} {LinkLines.Quoted(gap.Why)}");
            }

            // With its id, so that a program can tell this from a game that only knows to send all of them.
            caller.Say(only is null ? $"scene {text}" : $"scene {id} {text}");
            return null;
        }
        catch (ContentException problem)
        {
            return problem.Message;
        }
    }

    /// <summary>Plays this many ticks at once and stands still after them.</summary>
    private string? Play(LinkCaller caller, string count)
    {
        if (!int.TryParse(count, NumberStyles.None, CultureInfo.InvariantCulture, out int ticks) || ticks is < 1 or > MostSteps)
        {
            return $"step takes a number of ticks from 1 to {MostSteps}.";
        }

        Pause(caller, true);
        for (int i = 0; i < ticks; i++)
        {
            host.Tick();
            if (host.Halts.Stopped is { } error)
            {
                return $"An error stopped the game after {i} of the {ticks} ticks, until its code or content changes: {error.Message}";
            }
        }

        return null;
    }
}
