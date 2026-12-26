namespace Super;

/// <summary>Whether a program on the link has the game stand still, and with it the game's sounds.</summary>
internal sealed class LinkPause(GameLoop host)
{
    public bool On { get; private set; }

    /// <summary>Stops the game. Returns false when it stood still already.</summary>
    public bool Begin()
    {
        if (On)
        {
            return false;
        }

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

        host.Audio.Device.Resume();
        On = false;
        return true;
    }
}
