namespace Super;

/// <summary>Whether a program on the link has the game stand still, and with it the game's sounds.</summary>
internal sealed class LinkPause(GameLoop host)
{
    private bool _silenced;

    public bool On { get; private set; }

    /// <summary>Stops the game. Returns false when it stood still already.</summary>
    public bool Begin()
    {
        if (On)
        {
            return false;
        }

        // Unless something else holds the audio, which then also decides when it goes on.
        _silenced = !host.Audio.Device.Manual;
        host.Audio.Device.Pause();
        On = true;
        return true;
    }

    /// <summary>Has the game go on. Returns false when it did already.</summary>
    public bool End()
    {
        if (!On)
        {
            return false;
        }

        if (_silenced)
        {
            host.Audio.Device.Resume();
        }

        On = false;
        return true;
    }
}
