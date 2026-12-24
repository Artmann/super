using System.Numerics;

namespace Rendition;

/// <summary>
/// Picks a frame's batch for <see cref="ProbeScheduler"/>: the best of the probes that aren't clean, each turned into
/// one number and the lowest of them brought forward, then the clean probes updated longest ago from the capture
/// queue. It numbers only the probes of the blocks that may hold the best, see <see cref="Lowest"/>, and once its
/// arrays have grown it allocates nothing: it hands back the same list each call.
/// </summary>
internal sealed class ProbeBatchPicker(ProbeStates states)
{
    // How many blocks are numbered at first, for each probe of the budget and at the least.
    private const int BudgetPerBlock = 8;
    private const int FirstBlocks = 16;

    // The blocks with waiting probes, by the lowest number their probes may have.
    private ulong[] _blocks = [];

    // The dirty probes of the fine groups, and all the rest that wait, as the numbers of ProbeKeys, so choosing
    // among them compares numbers. Only those of the blocks that were looked at.
    private ulong[] _nearKeys = [];
    private ulong[] _restKeys = [];

    // The best of the rest as candidates, with room after them for the clean probes that fill what they leave.
    private ProbeCandidate[] _rest = [];
    private readonly List<ProbeId> _batch = [];

    /// <summary>
    /// The probes to update in <paramref name="frame"/>, best first: never more than <paramref name="budget"/>, none
    /// twice, and at most <paramref name="refreshes"/> of them clean probes refreshed for their age. The list is the
    /// picker's own and the next call refills it.
    /// </summary>
    public IReadOnlyList<ProbeId> Pick(long frame, int budget, Vector3 camera, Vector3 forward, int refreshes)
    {
        _batch.Clear();
        if (budget <= 0)
        {
            return _batch;
        }

        MakeRoom(budget);
        states.Waiting.Measure(camera, forward);
        var near = Lowest(near: true, _nearKeys, budget, camera, forward);
        var lowest = Lowest(near: false, _restKeys, budget, camera, forward);
        int size = lowest.Length;
        for (int i = 0; i < size; i++)
        {
            _rest[i] = ProbeKeys.Candidate(lowest[i]);
        }

        // Clean probes come after every other, so they only fill what the rest leaves of the budget.
        int room = Math.Min(budget - size, refreshes);
        size += states.CaptureQueue.TakeOldest(_rest.AsSpan(size, Math.Max(room, 0)), frame, camera, forward);

        // The numbers are made again every call, so they can be sorted in place. The order is total, so any sort
        // gives the same result.
        var rest = _rest.AsSpan(0, size);
        near.Sort();
        rest.Sort();
        FillBatch(near, rest, budget, refreshes);
        return _batch;
    }

    private void MakeRoom(int budget)
    {
        if (_rest.Length < budget)
        {
            _rest = new ProbeCandidate[budget];
        }

        // A block can wait twice, for its never-captured probes and its dirty ones.
        var waiting = states.Waiting;
        if (_blocks.Length < waiting.Blocks * 2)
        {
            _blocks = new ulong[waiting.Blocks * 2];
        }

        if (_restKeys.Length < waiting.Probes)
        {
            _restKeys = new ulong[waiting.Probes];
            _nearKeys = new ulong[waiting.Probes];
        }
    }

    // The lowest `budget` numbers of the fine groups' dirty probes, or of all the others that wait, in no order and
    // written into `keys`. It numbers the probes of the blocks that may hold the lowest first, and then twice as many
    // more each time, until `budget` numbers are lower than any a block left out may hold. So it gives the same
    // numbers as choosing from every waiting probe would.
    private Span<ulong> Lowest(bool near, ulong[] keys, int budget, Vector3 camera, Vector3 forward)
    {
        var blocks = _blocks.AsSpan(0, states.Waiting.Bounds(near, _blocks));
        int count = 0;
        int take = Math.Max(budget / BudgetPerBlock, FirstBlocks);
        while (blocks.Length > 0)
        {
            int taken = ProbeKeys.BringLowestForward(blocks, take);
            foreach (ulong block in blocks[..taken])
            {
                count += states.Waiting.Number(block, camera, forward, keys.AsSpan(count));
            }

            ulong reach = ProbeKeys.LowestAt(ProbeKeys.Highest(blocks[..taken]));
            if (ProbeKeys.Below(keys.AsSpan(0, count), reach) >= budget)
            {
                break;
            }

            blocks = blocks[taken..];
            take *= 2;
        }

        return keys.AsSpan(0, ProbeKeys.BringLowestForward(keys.AsSpan(0, count), budget));
    }

    // Takes the best of the sorted probes into the batch: the near dirty probes, then the rest, within the budget and
    // with at most `refreshes` clean probes.
    private void FillBatch(ReadOnlySpan<ulong> near, ReadOnlySpan<ProbeCandidate> rest, int budget, int refreshes)
    {
        // Never-captured probes sort first in the rest; up to a quarter of the budget is theirs whatever is dirty.
        int waiting = ProbeCandidate.Ahead(rest, ProbeStates.Dirty);
        int nearTaken = Math.Min(near.Length, budget - Math.Min(waiting, budget / 4));
        int restTaken = Math.Min(rest.Length, budget - nearTaken);

        // Clean probes sort last in the rest.
        if (refreshes < restTaken)
        {
            restTaken = Math.Min(restTaken, ProbeCandidate.Ahead(rest, ProbeStates.Clean) + refreshes);
        }

        foreach (ulong key in near[..nearTaken])
        {
            _batch.Add(ProbeKeys.Id(key));
        }

        foreach (var candidate in rest[..restTaken])
        {
            _batch.Add(new ProbeId(candidate.Group, candidate.Slot));
        }
    }
}
