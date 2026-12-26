namespace Super;

/// <summary>Whether the program on the line is shown the world, and whether there's news of it to show. The game's thread only.</summary>
internal sealed class LinkShowing(GameLoop host, Scenes scenes)
{
    private What _what;
    private bool _due;
    private Exception? _stopped;

    private enum What
    {
        Nothing,

        /// <summary>The program has asked, and is told of everything next.</summary>
        Afresh,
        Changes,
    }

    /// <summary>Whether the program has asked and hasn't been shown anything yet.</summary>
    public bool Owes => _what == What.Afresh;

    /// <summary>Starts over with someone new on the line, who hasn't asked.</summary>
    public void Reset() => _what = What.Nothing;

    /// <summary>Does what the program asks: shows it everything and then what changes, or nothing.</summary>
    public void Watch(LinkCaller caller, bool on)
    {
        _what = on ? What.Afresh : What.Nothing;
        _due = on;
        caller.World.Forget();
    }

    /// <summary>Says that something changed the world with no tick, so that there's news of it.</summary>
    public void Changed() => _due = true;

    /// <summary>
    /// Shows whoever is on the line the world after this many ticks, if it wants that and there's news. While it's still
    /// busy with the last one, that waits.
    /// </summary>
    public void Show(LinkCaller? caller, int ticks)
    {
        // A tick that an error stopped part way doesn't count, and may have changed things all the same.
        var stopped = host.Halts.Stopped;
        _due |= ticks > 0 || !ReferenceEquals(stopped, _stopped);
        _stopped = stopped;
        if (_due && _what != What.Nothing && caller!.TryShow(scenes.World, scenes.Current, host.Time.Tick, afresh: Owes))
        {
            _due = false;
            _what = What.Changes;
        }
    }
}
