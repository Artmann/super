using System.Numerics;

namespace Rendition;

/// <summary>
/// What <see cref="ProbeScheduler"/> knows of each probe, per group (cascades 0 to 3, then the fixed grid) and slot:
/// whether it is never captured, dirty or clean, the frame it was last updated, and where it is. Alongside it keeps
/// the probes that aren't clean in a <see cref="ProbeWaitList"/>, every capture in order in a
/// <see cref="ProbeCaptureQueue"/>, and counts that change with the states, so nothing on the per-frame path scans
/// every probe.
/// </summary>
internal sealed class ProbeStates
{
    /// <summary>The group of the fixed grid, after the cascades.</summary>
    public const int GridGroup = ProbeCascades.Count;

    public const byte NeverCaptured = 0;
    public const byte Dirty = 1;
    public const byte Clean = 2;

    private const int Groups = GridGroup + 1;

    // The cascades' arrays are created by the first scroll, which is the only place their sizes are known.
    private readonly byte[]?[] _state = new byte[]?[Groups];
    private readonly long[]?[] _updated = new long[]?[Groups];
    private readonly Vector3[]?[] _position = new Vector3[]?[Groups];

    // Per group, how many probes are not clean (never captured or dirty), so FineSettled needn't scan.
    private readonly int[] _pending = new int[Groups];

    private readonly ProbeFollowUps _followUps = new(Groups);

    // Counts from the last frame that had a never-captured or dirty probe in any group.
    private readonly ProbeBounce _bounce;

    public ProbeStates(ProbeBounce? bounce = null)
    {
        _bounce = bounce ?? new ProbeBounce(ProbeScheduler.BounceRefreshes);
        CaptureQueue = new ProbeCaptureQueue(_state, _updated, _position, Clean);
    }

    /// <summary>The probes that aren't clean, for a frame to choose among.</summary>
    public ProbeWaitList Waiting { get; } = new(Groups);

    /// <summary>Every capture in the order they were made, so the oldest clean probes are at the front.</summary>
    public ProbeCaptureQueue CaptureQueue { get; }

    /// <summary>True when every probe in cascades 0 and 1 and in the fixed grid has been captured since its last change.</summary>
    public bool FineSettled => _pending[0] == 0 && _pending[1] == 0 && _pending[GridGroup] == 0;

    /// <summary>How many probes a group has: 0 for a cascade that hasn't been scrolled yet.</summary>
    public int ProbesIn(int group) => _state[group]?.Length ?? 0;

    /// <summary>
    /// Replaces a group's probes with a new grid of them, <paramref name="counts"/> along each axis, all never captured
    /// and at the origin.
    /// </summary>
    public void ReplaceGroup(int group, Int3 counts)
    {
        // What was known about the group's old probes goes with them.
        int count = checked(counts.X * counts.Y * counts.Z);
        Waiting.ReplaceGroup(group, counts);
        CaptureQueue.Forget(group);

        // Every new probe starts never captured.
        _state[group] = new byte[count];
        _updated[group] = new long[count];
        _position[group] = new Vector3[count];
        _pending[group] = count;
        _followUps.ReplaceGroup(group, count);

        CaptureQueue.Reserve(Waiting.Probes);

        for (int slot = 0; slot < count; slot++)
        {
            Waiting.Enlist(group, slot, NeverCaptured);
        }
    }

    /// <summary>
    /// The probe in a slot is now another probe, at <paramref name="position"/>, and never captured. Probes that share a
    /// slot along an axis must share that part of their position, as those of a grid do.
    /// </summary>
    public void MakeNew(int group, int slot, Vector3 position)
    {
        var state = _state[group]!;
        if (state[slot] == Clean)
        {
            _pending[group]++;
        }

        state[slot] = NeverCaptured;
        Waiting.Place(group, slot, position);
        Waiting.Enlist(group, slot, NeverCaptured);
        _updated[group]![slot] = 0;
        _position[group]![slot] = position;
    }

    /// <summary>Makes the probe in a slot dirty when it is captured and within <paramref name="range"/> of <paramref name="center"/>.</summary>
    public void DirtyIfNear(int group, int slot, Vector3 center, float range)
    {
        if (_state[group]![slot] != NeverCaptured && Vector3.DistanceSquared(_position[group]![slot], center) <= range * range)
        {
            _followUps.Changed(group, slot);
            MakeDirty(group, slot);
        }
    }

    /// <summary>
    /// Once every near probe is clean, makes those that need another update dirty again. Call it when a frame's whole
    /// batch is captured.
    /// </summary>
    public void StartNextRound()
    {
        if (!FineSettled || _followUps.Next.Count == 0)
        {
            return;
        }

        foreach (var id in _followUps.Next)
        {
            MakeDirty(id.Cascade, id.Slot);
        }

        _followUps.Clear();
    }

    private void MakeDirty(int group, int slot)
    {
        var state = _state[group]!;
        if (state[slot] == Clean)
        {
            state[slot] = Dirty;
            Waiting.Enlist(group, slot, Dirty);
            _pending[group]++;
        }
    }

    /// <summary>Makes every captured probe dirty.</summary>
    public void DirtyAll()
    {
        for (int group = 0; group < Groups; group++)
        {
            var state = _state[group];
            if (state == null)
            {
                continue;
            }

            for (int slot = 0; slot < state.Length; slot++)
            {
                if (state[slot] != NeverCaptured)
                {
                    _followUps.Changed(group, slot);
                    MakeDirty(group, slot);
                }
            }
        }
    }

    /// <summary>
    /// The probe, which must exist, was captured in <paramref name="frame"/>: it is clean and as old as that frame. When
    /// it was dirty and near it needs <paramref name="updatesPerChange"/> of these, see <see cref="StartNextRound"/>.
    /// </summary>
    public void MarkCaptured(ProbeId id, long frame, int updatesPerChange = 1)
    {
        var state = _state[id.Cascade]!;
        var updated = _updated[id.Cascade]!;
        if (state[id.Slot] != Clean)
        {
            _pending[id.Cascade]--;
            Waiting.Delist(id.Cascade, id.Slot);
            if (state[id.Slot] == Dirty)
            {
                _followUps.Updated(id, updatesPerChange);
            }
        }
        else
        {
            _bounce.Refreshed();
        }

        // A probe captured twice in a frame has its capture recorded already, even if it went dirty between.
        if (state[id.Slot] == NeverCaptured || updated[id.Slot] != frame)
        {
            CaptureQueue.Record(frame, id.Cascade, id.Slot);
        }

        state[id.Slot] = Clean;
        updated[id.Slot] = frame;
    }

    /// <summary>The probe's state, or false when there is no such probe.</summary>
    public bool TryStateOf(ProbeId id, out byte state)
    {
        state = NeverCaptured;
        if (id.Cascade < 0 || id.Cascade >= Groups)
        {
            return false;
        }

        var states = _state[id.Cascade];
        if (states == null || id.Slot < 0 || id.Slot >= states.Length)
        {
            return false;
        }

        state = states[id.Slot];
        return true;
    }

    /// <summary>
    /// Whether every probe has had its bounce refreshes since the last never-captured or dirty probe. A frame with such a
    /// probe starts the count again.
    /// </summary>
    public bool BounceBuiltUp()
    {
        long probes = 0;
        bool pending = false;
        for (int group = 0; group < Groups; group++)
        {
            probes += ProbesIn(group);
            pending |= _pending[group] > 0;
        }

        if (pending)
        {
            _bounce.Restart();
        }

        return _bounce.BuiltUp(probes);
    }
}
