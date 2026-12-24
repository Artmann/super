namespace Super;

/// <summary>
/// Numbers filed under keys, so the ones under a key are found without looking at the rest. Its arrays grow to the most
/// it has held and are used again.
/// </summary>
internal sealed class PairKeys
{
    // An open-addressed table from a key to its slot plus one. A slot is a key's number, in the order keys first came.
    // Never of length 0, so a look before anything was added finds an empty place.
    private int[] _table = new int[1];
    private long[] _keys = [];
    private int[] _starts = [];
    private long[] _visits = [];
    private int[] _slotOf = [];
    private int[] _order = [];
    private int _slots;
    private int _count;
    private long _visit;

    /// <summary>Every number, with those under the same key side by side and in the order they were added.</summary>
    public ReadOnlySpan<int> Order => _order.AsSpan(0, _count);

    /// <summary>Empties it, with room for <paramref name="count"/> numbers.</summary>
    public void Clear(int count)
    {
        if (_slotOf.Length < count)
        {
            int size = Math.Max(16, (int)System.Numerics.BitOperations.RoundUpToPowerOf2((uint)count));
            _table = new int[size * 2];
            _keys = new long[size];
            _visits = new long[size];
            _slotOf = new int[size];
            _order = new int[size];
            _starts = new int[size + 2];
        }

        Array.Clear(_table);
        Array.Clear(_starts);
        Array.Clear(_visits);
        _visit = 0;
        _slots = 0;
        _count = 0;
    }

    /// <summary>Files the next number, counting from 0, under <paramref name="key"/>.</summary>
    public void Add(long key)
    {
        ref int entry = ref Entry(key);
        if (entry == 0)
        {
            _keys[_slots++] = key;
            entry = _slots;
        }

        _slotOf[_count++] = entry - 1;

        // Two along, so Sort can use the place before as each slot's cursor and leave the starts right.
        _starts[entry + 1]++;
    }

    /// <summary>Puts what was added in <see cref="Order"/>.</summary>
    public void Sort()
    {
        for (int i = 2; i < _slots + 2; i++)
        {
            _starts[i] += _starts[i - 1];
        }

        for (int i = 0; i < _count; i++)
        {
            _order[_starts[_slotOf[i] + 1]++] = i;
        }
    }

    /// <summary>Starts a new look, in which each key is found once.</summary>
    public void BeginLook() => _visit++;

    /// <summary>The part of <see cref="Order"/> under <paramref name="key"/>. Empty when there's none, or this look had it already.</summary>
    public Range Look(long key)
    {
        int slot = Entry(key) - 1;
        if (slot < 0 || _visits[slot] == _visit)
        {
            return default;
        }

        _visits[slot] = _visit;
        return new Range(_starts[slot], _starts[slot + 1]);
    }

    private ref int Entry(long key)
    {
        int mask = _table.Length - 1;
        int at = (int)((ulong)(key * -7046029254386353131L) >> 32) & mask;
        while (_table[at] != 0 && _keys[_table[at] - 1] != key)
        {
            at = (at + 1) & mask;
        }

        return ref _table[at];
    }
}
