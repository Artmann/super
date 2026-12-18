namespace Rendition;

/// <summary>A run of particle slots in the shared buffer that one pool owns.</summary>
internal readonly record struct PoolRange(int First, int Count);

/// <summary>
/// Hands out runs of the shared particle buffer, first fit over the free runs in order, and joins a run given back
/// to the free ones beside it so the space doesn't break into pieces.
/// </summary>
internal sealed class PoolRanges(int capacity)
{
    private readonly List<PoolRange> _free = [new PoolRange(0, capacity)];

    /// <summary>The first free run with room for this many, or null when none has.</summary>
    public PoolRange? Take(int count)
    {
        for (int i = 0; i < _free.Count; i++)
        {
            var free = _free[i];
            if (free.Count < count)
            {
                continue;
            }

            if (free.Count == count)
            {
                _free.RemoveAt(i);
            }
            else
            {
                _free[i] = new PoolRange(free.First + count, free.Count - count);
            }

            return new PoolRange(free.First, count);
        }

        return null;
    }

    public void Give(PoolRange range)
    {
        int at = 0;
        while (at < _free.Count && _free[at].First < range.First)
        {
            at++;
        }

        if (at < _free.Count && range.First + range.Count == _free[at].First)
        {
            range = new PoolRange(range.First, range.Count + _free[at].Count);
            _free.RemoveAt(at);
        }

        if (at > 0 && _free[at - 1].First + _free[at - 1].Count == range.First)
        {
            _free[at - 1] = new PoolRange(_free[at - 1].First, _free[at - 1].Count + range.Count);
            return;
        }

        _free.Insert(at, range);
    }
}
