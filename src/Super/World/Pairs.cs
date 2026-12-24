namespace Super;

/// <summary>
/// Something that can be true of two entities, such as being near each other or on the same team. The game says what it
/// means, and <c>world.Pairs</c> finds the entities it holds for.
/// </summary>
/// <typeparam name="TFirst">The component it looks at on the first entity.</typeparam>
/// <typeparam name="TSecond">The component it looks at on the second. It can be the same one.</typeparam>
public interface IRelation<TFirst, TSecond>
    where TFirst : struct
    where TSecond : struct
{
    /// <summary>
    /// Whether it holds. It should only depend on what it's given. When both are the same component, it should give the
    /// same answer either way round, since each pair is asked about once.
    /// </summary>
    bool Holds(in TFirst first, in TSecond second);
}

/// <summary>
/// A relation that also says where to look, so <c>world.Pairs</c> can skip most of the entities. It finds the same pairs
/// in the same order, only faster. Every second entity is filed under a key, such as its team or the cell of the map
/// it's in, and each first entity names the keys it could relate to.
/// </summary>
public interface IKeyedRelation<TFirst, TSecond> : IRelation<TFirst, TSecond>
    where TFirst : struct
    where TSecond : struct
{
    /// <summary>The key this one is filed under.</summary>
    long KeyOf(in TSecond second);

    /// <summary>
    /// Adds every key that could hold an entity <paramref name="first"/> relates to. A key too many costs a little time.
    /// One too few loses pairs. The same key twice does no harm.
    /// </summary>
    void KeysFor(in TFirst first, List<long> keys);
}

/// <summary>Finds entities by how they relate to each other.</summary>
public static class WorldPairs
{
    /// <summary>
    /// Every two entities that <paramref name="relation"/> holds for, each pair once and never an entity with itself,
    /// in a repeatable order: all of one entity's pairs come together. The components are read-only, and changes to the
    /// world's shape wait until the loop ends. It asks about every possible pair, so the cost grows with the number of
    /// first entities times the number of second ones, unless the relation is an <see cref="IKeyedRelation{TFirst, TSecond}"/>.
    /// </summary>
    public static Pairs<TFirst, TSecond> Pairs<TFirst, TSecond>(this World world, IRelation<TFirst, TSecond> relation)
        where TFirst : struct
        where TSecond : struct =>
        new(world, relation, default(ComponentMask).With(world.TypeId<TFirst>()), default(ComponentMask).With(world.TypeId<TSecond>()));
}

/// <summary>Two entities a relation holds for, with the components it looked at. As <c>var (a, b)</c> it gives the entities.</summary>
public readonly ref struct Pair<TFirst, TSecond>(Entity a, Entity b, ref readonly TFirst first, ref readonly TSecond second)
    where TFirst : struct
    where TSecond : struct
{
    private readonly ref readonly TFirst _first = ref first;
    private readonly ref readonly TSecond _second = ref second;

    public Entity A { get; } = a;

    public Entity B { get; } = b;

    /// <summary><see cref="A"/>'s component.</summary>
    public ref readonly TFirst First => ref _first;

    /// <summary><see cref="B"/>'s component.</summary>
    public ref readonly TSecond Second => ref _second;

    public void Deconstruct(out Entity a, out Entity b) => (a, b) = (A, B);
}

public readonly ref struct Pairs<TFirst, TSecond>
    where TFirst : struct
    where TSecond : struct
{
    private readonly World _world;
    private readonly IRelation<TFirst, TSecond> _relation;
    private readonly ComponentMask _first;
    private readonly ComponentMask _second;

    internal Pairs(World world, IRelation<TFirst, TSecond> relation, ComponentMask first, ComponentMask second)
    {
        _world = world;
        _relation = relation;
        _first = first;
        _second = second;
    }

    /// <summary>
    /// Only pairs of an <typeparamref name="TA"/> and a <typeparamref name="TB"/>, such as a tower and an enemy, when
    /// the relation looks at something they both have, such as where they are.
    /// </summary>
    public Pairs<TFirst, TSecond> Between<TA, TB>()
        where TA : struct
        where TB : struct =>
        new(_world, _relation, _first.With(_world.TypeId<TA>()), _second.With(_world.TypeId<TB>()));

    public Enumerator GetEnumerator() => new(_world, _relation, _first, _second);

    public ref struct Enumerator
    {
        private readonly World _world;
        private readonly IRelation<TFirst, TSecond> _relation;
        private readonly PairSearch<TFirst, TSecond>? _search;

        // Both sides are the same entities, so each looks only at the ones after it.
        private readonly bool _same;
        private PairSide<TFirst> _first;
        private PairSide<TSecond> _second;

        // In a search, the second's place among those found.
        private int _at;

        internal Enumerator(World world, IRelation<TFirst, TSecond> relation, ComponentMask first, ComponentMask second)
        {
            _world = world;
            _relation = relation;
            _first = new PairSide<TFirst>(world, first);
            _second = new PairSide<TSecond>(world, second);
            _same = typeof(TFirst) == typeof(TSecond) && first.Equals(second);
            _search = relation is IKeyedRelation<TFirst, TSecond> keyed ? PairSearch<TFirst, TSecond>.Start(world, keyed, second) : null;
            world.BeginIteration();
        }

        public readonly Pair<TFirst, TSecond> Current => _search is null
            ? new(_first.Entity, _second.Entity, in _first.Value, in _second.Value)
            : new(_first.Entity, _search.EntityAt(_search.Found[_at]), in _first.Value, in _search.SecondAt(_search.Found[_at]));

        public bool MoveNext() => _search is null ? MoveThroughAll() : MoveThroughFound(_search);

        public readonly void Dispose()
        {
            _search?.End();
            _world.EndIteration();
        }

        private bool MoveThroughFound(PairSearch<TFirst, TSecond> search)
        {
            _at++;
            while (_first.Archetype is null || _at >= search.Found.Count)
            {
                if (!_first.MoveNext())
                {
                    return false;
                }

                search.Find(_first.Entity, in _first.Value, _same ? _first.Number : -1);
                _at = 0;
            }

            return true;
        }

        private bool MoveThroughAll()
        {
            // The second entity moves first, through every archetype it can be in, then the first moves on by one.
            while (_second.Archetype is not null || NextFirst())
            {
                if (FindSecond())
                {
                    return true;
                }

                _second.MoveNextArchetype();
            }

            return false;
        }

        private bool NextFirst()
        {
            if (!_first.MoveNext())
            {
                return false;
            }

            _second.StartAt(_same ? _first.Index : 0);
            if (_same)
            {
                _second.Row = _first.Row;
            }

            return true;
        }

        private bool FindSecond()
        {
            var seconds = _second.Values;
            ref readonly var first = ref _first.Value;
            int self = ReferenceEquals(_first.Archetype, _second.Archetype) ? _first.Row : -1;
            for (int j = _second.Row + 1; j < seconds.Length; j++)
            {
                if (j != self && _relation.Holds(in first, in seconds[j]))
                {
                    _second.Row = j;
                    return true;
                }
            }

            return false;
        }
    }
}

/// <summary>Where a pair loop has got to on one side.</summary>
internal ref struct PairSide<T>(World world, ComponentMask mask)
    where T : struct
{
    private readonly World _world = world;
    private readonly ComponentMask _mask = mask;
    private int _index = -1;

    public Archetype? Archetype { get; private set; }

    /// <summary>The archetype's number, for <see cref="StartAt"/>.</summary>
    public readonly int Index => _index;

    public ReadOnlySpan<T> Values { get; private set; }

    public int Row { get; set; } = -1;

    /// <summary>How many rows <see cref="MoveNext"/> went past before this one, in every archetype.</summary>
    public int Number { get; private set; } = -1;

    public readonly Entity Entity => Archetype!.Entities[Row];

    public readonly ref readonly T Value => ref Values[Row];

    public bool MoveNext()
    {
        Row++;
        Number++;
        if (Archetype is not null && Row < Values.Length)
        {
            return true;
        }

        MoveNextArchetype();
        Row = 0;
        return Archetype is not null;
    }

    /// <summary>Goes to the first matching archetype from number <paramref name="index"/> on, before its first row.</summary>
    public void StartAt(int index)
    {
        _index = index - 1;
        MoveNextArchetype();
    }

    /// <summary>Goes to the next archetype, before its first row.</summary>
    public void MoveNextArchetype()
    {
        Archetype = _world.Archetypes.NextMatching(ref _index, _mask);
        Values = Archetype is null ? default : Archetype.Column<T>(_world.TypeId<T>()).Values.AsSpan(0, Archetype.Count);
        Row = -1;
    }
}
