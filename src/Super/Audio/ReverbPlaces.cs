namespace Super;

/// <summary>Game thread: hands the mixer's <see cref="MixBuses.MaxReverbs"/> reverbs their settings and what's sent to them.</summary>
internal sealed class ReverbSlots(AudioCommands commands)
{
    private readonly ReverbUnit?[] _units = new ReverbUnit?[MixBuses.MaxReverbs];

    public void Set(int slot, Reverb settings)
    {
        _units[slot] ??= new ReverbUnit();
        commands.Push(new AudioCommand { Kind = AudioCommandKind.Reverb, Id = slot, Reverb = settings, Unit = _units[slot] });
    }

    public void Send(Channel channel, int slot, float amount, float fadeSeconds)
    {
        commands.Push(new AudioCommand { Kind = AudioCommandKind.Send, Channel = channel, Id = slot, Value = amount, FadeSeconds = fadeSeconds });
    }
}

/// <summary>
/// Game thread: the reverbs round places, in the slots after the named ones. Each frame says how much of every place is
/// heard, between <see cref="Start"/> and <see cref="End"/>, and only what changed is sent.
/// </summary>
internal sealed class ReverbPlaces(ReverbSlots slots)
{
    // The first of the slots for places, and how many there are.
    private const int First = AudioBuses.MaxNamed;
    private const int Most = MixBuses.MaxReverbs - First;

    // The channels a reverb round a place reaches: what sounds in the world. Music, the interface and ambiences, which
    // are recorded where they belong, stay dry.
    private static readonly Channel[] InTheWorld = [Channel.Effects, Channel.Dialogue];

    // The settings each slot holds, how much of it is heard, what this frame wants, and when it was last heard.
    private readonly Reverb?[] _held = new Reverb?[Most];
    private readonly float[] _amounts = new float[Most];
    private readonly float[] _wanted = new float[Most];
    private readonly long[] _heard = new long[Most];
    private long _frame;

    /// <summary>Starts a frame's <see cref="Hear"/> calls.</summary>
    public void Start()
    {
        _frame++;
        Array.Clear(_wanted);
    }

    /// <summary>
    /// Says the camera hears this much of a place with this reverb. Places with equal settings share one, at the most any
    /// of them is heard. With every slot heard already, the place stays dry.
    /// </summary>
    public void Hear(Reverb settings, float amount)
    {
        if (amount <= 0)
        {
            return;
        }

        int slot = SlotFor(settings);
        if (slot >= 0)
        {
            _wanted[slot] = MathF.Max(_wanted[slot], amount);
            _heard[slot] = _frame;
        }
    }

    /// <summary>Sends how much of each place is heard now, when it changed enough to tell.</summary>
    public void End()
    {
        for (int slot = 0; slot < Most; slot++)
        {
            float amount = _wanted[slot];
            bool end = amount is 0 or 1;
            if (end ? amount == _amounts[slot] : MathF.Abs(amount - _amounts[slot]) < 0.01f)
            {
                continue;
            }

            _amounts[slot] = amount;
            foreach (Channel channel in InTheWorld)
            {
                slots.Send(channel, First + slot, amount, AudioBuses.FadeSeconds);
            }
        }
    }

    /// <summary>The slot that holds these settings, or the one silent longest given them, or -1 with every one heard.</summary>
    private int SlotFor(Reverb settings)
    {
        int slot = Array.IndexOf(_held, settings);
        if (slot >= 0)
        {
            return slot;
        }

        for (int i = 0; i < Most; i++)
        {
            bool silent = _amounts[i] == 0 && _wanted[i] == 0;
            if (silent && (slot < 0 || _heard[i] < _heard[slot]))
            {
                slot = i;
            }
        }

        if (slot >= 0)
        {
            _held[slot] = settings;
            slots.Set(First + slot, settings);
        }

        return slot;
    }
}
