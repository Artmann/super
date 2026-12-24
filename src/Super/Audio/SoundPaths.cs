using System.Globalization;
using System.Numerics;

namespace Super;

/// <summary>
/// The way from one placed sound to the listener. The game thread writes how blocked it is, and the voice that plays
/// the sound reads it each block and gives the path back as it ends.
/// </summary>
internal sealed class SoundPath
{
    private float _blocked;
    private bool _inUse;

    /// <summary>From 0 (clear) to 1 (fully blocked). Written by the game thread, read by whatever mixes.</summary>
    public float Blocked
    {
        get => Volatile.Read(ref _blocked);
        set => Volatile.Write(ref _blocked, value);
    }

    /// <summary>True from <see cref="SoundPaths.Track"/> until <see cref="Release"/>.</summary>
    public bool InUse => Volatile.Read(ref _inUse);

    // Game thread only, from here on.

    /// <summary>The loop that plays the sound, or -1 for a one-shot.</summary>
    public int Loop { get; private set; }

    public Vector3 At { get; set; }

    public float Far { get; private set; }

    /// <summary>How much of the game's answer counts for this sound, from 0 to 1.</summary>
    public float Strength { get; set; }

    /// <summary>The time on screen from which the game is asked again.</summary>
    public double AskFrom { get; set; }

    /// <summary>Whoever ends the sound calls this last: the voice, or the game thread for a start it couldn't send.</summary>
    public void Release() => Volatile.Write(ref _inUse, false);

    public void Take(int loop, Vector3 at, float far, float strength)
    {
        Loop = loop;
        At = at;
        Far = far;
        Strength = strength;
        AskFrom = double.NegativeInfinity;
        Blocked = 0;
        Volatile.Write(ref _inUse, true);
    }
}

/// <summary>
/// Game thread: every placed sound that plays, and how blocked its way to the listener is. It asks the game's
/// <see cref="IAudioOcclusion"/> about each one within reach, a few times a second. Everything is made up front.
/// </summary>
internal sealed class SoundPaths
{
    /// <summary>How long an answer stands before the game is asked again, in seconds on screen.</summary>
    public const double AskEvery = 0.1;

    // Only 64 voices play at once, so the rest is room for starts the mixer hasn't taken yet. The first _count are in use.
    private readonly SoundPath[] _paths = new SoundPath[1024];
    private int _count;

    // Per id slot, the path of the loop last started there. It may have moved on to another sound since.
    private readonly SoundPath?[] _ofLoops = new SoundPath?[AudioLoops.MaxIds];
    private Vector3 _listener;
    private double _now;

    public SoundPaths()
    {
        for (int i = 0; i < _paths.Length; i++)
        {
            _paths[i] = new SoundPath();
        }
    }

    /// <summary>Who answers, or null when nothing muffles.</summary>
    public IAudioOcclusion? By
    {
        get;
        set
        {
            field = value;
            for (int i = 0; i < _count; i++)
            {
                _paths[i].AskFrom = double.NegativeInfinity;
            }
        }
    }

    /// <summary>The path for a sound about to start, or null for a flat one, or when every path is in use.</summary>
    public SoundPath? Track(int loop, Vector3? at, float far, float strength)
    {
        SoundPath? path = at is Vector3 position ? Take(loop, position, far, strength) : null;
        if (loop != AudioIdPool.NoId)
        {
            _ofLoops[AudioIdPool.Slot(loop)] = path;
        }

        return path;
    }

    /// <summary>The path of a loop the game holds the id of, or null when it's flat or its voice has ended.</summary>
    public SoundPath? Of(int loop)
    {
        SoundPath? path = _ofLoops[AudioIdPool.Slot(loop)];
        return path?.Loop == loop ? path : null;
    }

    private SoundPath? Take(int loop, Vector3 at, float far, float strength)
    {
        if (_count == _paths.Length)
        {
            DropEnded();
            if (_count == _paths.Length)
            {
                return null;
            }
        }

        SoundPath path = _paths[_count++];
        path.Take(loop, at, far, strength);
        return path;
    }

    /// <summary>Moves the listener and asks about every sound whose answer has run out.</summary>
    public void Update(Vector3 listener, double now)
    {
        _listener = listener;
        _now = now;
        Update();
    }

    /// <summary>As above with the listener where it last was, which reaches the sounds started since.</summary>
    public void Update()
    {
        DropEnded();
        for (int i = 0; i < _count; i++)
        {
            Ask(_paths[i]);
        }
    }

    private void Ask(SoundPath path)
    {
        if (By is null || path.Strength == 0)
        {
            path.Blocked = 0;
            return;
        }

        if (Vector3.Distance(_listener, path.At) >= path.Far)
        {
            // Out of earshot, so it's asked about as soon as it can be heard.
            path.AskFrom = double.NegativeInfinity;
            return;
        }

        if (_now < path.AskFrom)
        {
            return;
        }

        float blocked = By.Occlusion(_listener, path.At);
        if (!(blocked >= 0 && blocked <= 1))
        {
            throw new InvalidOperationException(string.Create(CultureInfo.InvariantCulture, $"{By.GetType().Name}.Occlusion gave {blocked} for a sound at {path.At}; it must be from 0 (clear) to 1 (fully blocked)."));
        }

        path.Blocked = blocked * path.Strength;
        path.AskFrom = _now + AskEvery;
    }

    private void DropEnded()
    {
        for (int i = _count - 1; i >= 0; i--)
        {
            if (!_paths[i].InUse)
            {
                _count--;
                (_paths[i], _paths[_count]) = (_paths[_count], _paths[i]);
            }
        }
    }
}
