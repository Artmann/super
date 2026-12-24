using System.Runtime.CompilerServices;

namespace Super;

/// <summary>
/// Finds the pairs of an <see cref="IKeyedRelation{TFirst, TSecond}"/>, asking only about seconds under the keys each
/// first looks in. It gives the same pairs in the same order as asking about all of them.
/// </summary>
internal sealed class PairSearch<TFirst, TSecond>
    where TFirst : struct
    where TSecond : struct
{
    // One is kept per thread, so a loop allocates nothing once it has run before. A loop inside a loop makes its own.
    [ThreadStatic]
    private static PairSearch<TFirst, TSecond>? _idle;

    private readonly PairKeys _keys = new();
    private readonly List<long> _look = [];
    private readonly List<int> _found = [];
    private IKeyedRelation<TFirst, TSecond> _relation = null!;
    private int _count;
    private Entity[] _entities = [];
    private TSecond[] _seconds = [];

    // The same values in the keys' order, so those under a key are read side by side.
    private TSecond[] _filed = [];

    public static PairSearch<TFirst, TSecond> Start(World world, IKeyedRelation<TFirst, TSecond> relation, in ComponentMask seconds)
    {
        var search = _idle ?? new PairSearch<TFirst, TSecond>();
        _idle = null;
        search._relation = relation;
        search.Gather(world, seconds);
        search.File();
        return search;
    }

    /// <summary>The numbers of the seconds the last <see cref="Find"/> found, in the world's order.</summary>
    public List<int> Found => _found;

    public Entity EntityAt(int number) => _entities[number];

    public ref readonly TSecond SecondAt(int number) => ref _seconds[number];

    /// <summary>Finds every second after number <paramref name="after"/> that the relation holds for, except the entity itself.</summary>
    public void Find(Entity entity, in TFirst first, int after)
    {
        _found.Clear();
        _look.Clear();
        _relation.KeysFor(in first, _look);
        _keys.BeginLook();
        var order = _keys.Order;
        foreach (long key in _look)
        {
            var range = _keys.Look(key);
            for (int i = range.Start.Value; i < range.End.Value; i++)
            {
                if (order[i] > after && _relation.Holds(in first, in _filed[i]) && _entities[order[i]] != entity)
                {
                    _found.Add(order[i]);
                }
            }
        }

        _found.Sort();
    }

    /// <summary>Keeps the search for the next loop, without what it held.</summary>
    public void End()
    {
        if (RuntimeHelpers.IsReferenceOrContainsReferences<TSecond>())
        {
            Array.Clear(_seconds);
            Array.Clear(_filed);
        }

        _relation = null!;
        _idle = this;
    }

    private void Gather(World world, in ComponentMask mask)
    {
        _count = 0;
        int index = -1;
        while (world.Archetypes.NextMatching(ref index, mask) is { } archetype)
        {
            int count = archetype.Count;
            if (_entities.Length < _count + count)
            {
                int size = Math.Max(_count + count, _entities.Length * 2);
                Array.Resize(ref _entities, size);
                Array.Resize(ref _seconds, size);
                _filed = new TSecond[size];
            }

            archetype.Entities.AsSpan(0, count).CopyTo(_entities.AsSpan(_count));
            archetype.Column<TSecond>(world.TypeId<TSecond>()).Values.AsSpan(0, count).CopyTo(_seconds.AsSpan(_count));
            _count += count;
        }
    }

    private void File()
    {
        _keys.Clear(_count);
        for (int i = 0; i < _count; i++)
        {
            _keys.Add(_relation.KeyOf(in _seconds[i]));
        }

        _keys.Sort();
        var order = _keys.Order;
        for (int i = 0; i < order.Length; i++)
        {
            _filed[i] = _seconds[order[i]];
        }
    }
}
