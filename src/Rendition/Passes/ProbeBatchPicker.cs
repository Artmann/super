using System.Numerics;

namespace Rendition;

/// <summary>
/// Picks a frame's batch for <see cref="ProbeScheduler"/>: the best of the probes that aren't clean, each turned into
/// one number and the lowest of them brought forward, then the clean probes updated longest ago from the capture
/// queue. It never looks at every probe, only the ones that wait, and once its arrays have grown it allocates
/// nothing: it hands back the same list each call.
/// </summary>
internal sealed class ProbeBatchPicker(ProbeStates states)
{
    // The cut lets about this many budgets of the rest through, and the short list has room for this many.
    private const int CutBudgets = 16;
    private const int ShortListBudgets = 64;

    // The dirty probes of the fine groups, and all the rest that wait, as the numbers of ProbeKeys, so choosing
    // among them compares numbers.
    private ulong[] _nearKeys = Array.Empty<ulong>();
    private ulong[] _restKeys = Array.Empty<ulong>();

    // The rest's numbers no higher than the cut, which earlier frames set, so most frames choose among a few hundred
    // numbers instead of tens of thousands. Choosing from them gives the same batch, see LowestOfRest.
    private ulong[] _shortList = Array.Empty<ulong>();
    private ulong _cut;

    // The best of the rest as candidates, with room after them for the clean probes that fill what they leave.
    private ProbeCandidate[] _rest = Array.Empty<ProbeCandidate>();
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

        if (_rest.Length < budget)
        {
            _rest = new ProbeCandidate[budget];
            _shortList = new ulong[budget * ShortListBudgets];
        }

        var (nearCount, restCount, passed) = NumberUnsettled(camera, forward);
        int nearSize = ProbeKeys.BringLowestForward(_nearKeys.AsSpan(0, nearCount), budget);
        var lowest = LowestOfRest(restCount, passed, budget);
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
        var near = _nearKeys.AsSpan(0, nearSize);
        var rest = _rest.AsSpan(0, size);
        near.Sort();
        rest.Sort();
        FillBatch(near, rest, budget, refreshes);
        return _batch;
    }

    // Gives every probe that isn't clean its number for this frame: dirty probes of the fine groups among the near
    // numbers, the rest among the others, and those of the rest no higher than the cut in the short list too while it
    // has room. Returns how many of each, and how many of the rest were no higher than the cut.
    private (int Near, int Others, int Passed) NumberUnsettled(Vector3 camera, Vector3 forward)
    {
        var waiting = states.Waiting;
        var ids = waiting.Ids;
        var positions = waiting.Positions;
        var tiers = waiting.Tiers;
        if (_restKeys.Length < ids.Length)
        {
            _restKeys = new ulong[waiting.Room];
            _nearKeys = new ulong[waiting.Room];
        }

        var shortList = _shortList;
        ulong cut = _cut;
        int near = 0;
        int rest = 0;
        int passed = 0;
        for (int i = 0; i < ids.Length; i++)
        {
            var id = ids[i];
            float rank = ProbeCandidate.Rank(positions[i], id.Cascade, camera, forward);
            ulong key = ProbeKeys.Of(tiers[i], rank, id.Cascade, id.Slot);
            bool fine = id.Cascade <= 1 || id.Cascade == ProbeStates.GridGroup;
            if (fine && tiers[i] == ProbeStates.Dirty)
            {
                _nearKeys[near++] = key;
            }
            else
            {
                _restKeys[rest++] = key;
                if (key <= cut)
                {
                    // Once the list is full the last place takes the rest, and LowestOfRest leaves the list alone.
                    shortList[Math.Min(passed, shortList.Length - 1)] = key;
                    passed++;
                }
            }
        }

        return (near, rest, passed);
    }

    // The rest's lowest `budget` numbers, in no order. When at least `budget` numbers were no higher than the cut and
    // the short list held them all, the lowest are all among them, so it chooses from those alone and gives the same
    // numbers as choosing from all would. Otherwise it chooses from all, and the cut is set again so about CutBudgets
    // budgets of numbers pass it next frame. As probes are captured and the camera moves, fewer pass, until a frame
    // chooses from all again.
    private ReadOnlySpan<ulong> LowestOfRest(int count, int passed, int budget)
    {
        bool shortListHoldsThem = passed >= budget && passed <= _shortList.Length;
        var from = shortListHoldsThem ? _shortList.AsSpan(0, passed) : _restKeys.AsSpan(0, count);
        int wanted = budget * CutBudgets;
        if (from.Length > wanted)
        {
            ProbeKeys.BringLowestForward(from, wanted);
            from = from[..wanted];
            _cut = ProbeKeys.Highest(from);
        }
        else if (!shortListHoldsThem)
        {
            // So few wait that all of them can pass.
            _cut = ulong.MaxValue;
        }

        return from[..ProbeKeys.BringLowestForward(from, budget)];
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
