namespace Super;

/// <summary>Gives a world to code that may look but not touch.</summary>
public static class WorldReadOnly
{
    extension(World world)
    {
        /// <summary>This world, to read only. What should change goes in the <see cref="Changes"/> it gives.</summary>
        public ReadOnlyWorld ReadOnly => new(world);
    }
}

/// <summary>
/// A world that can be looked at but not changed: writing to anything it gives doesn't build. What should change goes in
/// <see cref="Changes"/>, which does nothing until it's applied.
/// </summary>
public readonly struct ReadOnlyWorld
{
    private readonly World _world;

    internal ReadOnlyWorld(World world) => _world = world;

    /// <summary>An empty set of changes to this world, to fill and return.</summary>
    public Changes Changes() => KeptChanges.For(_world);

    public bool IsAlive(Entity entity) => _world.IsAlive(entity);

    public bool Has<T>(Entity entity)
        where T : struct => _world.Has<T>(entity);

    public ref readonly T Get<T>(Entity entity)
        where T : struct => ref _world.Get<T>(entity);

    /// <summary>The one <typeparamref name="T"/> in the world. Throws when there is none or more than one.</summary>
    public ref readonly T Only<T>()
        where T : struct => ref _world.Only<T>();

    /// <summary>The one entity that has a <typeparamref name="T"/>. Throws when there is none or more than one.</summary>
    public Entity Single<T>()
        where T : struct => _world.Single<T>();

    public int Count<T>()
        where T : struct => _world.Count<T>();

    /// <summary>Like <see cref="World.Query{T1}"/>, with rows to read.</summary>
    public ReadOnlyQuery<T1> Query<T1>()
        where T1 : struct => new(_world);

    /// <summary>Like <see cref="World.Query{T1, T2}"/>, with rows to read.</summary>
    public ReadOnlyQuery<T1, T2> Query<T1, T2>()
        where T1 : struct
        where T2 : struct => new(_world);

    /// <summary>Like <see cref="World.Query{T1, T2, T3}"/>, with rows to read.</summary>
    public ReadOnlyQuery<T1, T2, T3> Query<T1, T2, T3>()
        where T1 : struct
        where T2 : struct
        where T3 : struct => new(_world);

    /// <summary>Like <see cref="World.Query{T1, T2, T3, T4}"/>, with rows to read.</summary>
    public ReadOnlyQuery<T1, T2, T3, T4> Query<T1, T2, T3, T4>()
        where T1 : struct
        where T2 : struct
        where T3 : struct
        where T4 : struct => new(_world);

    /// <summary>Like <see cref="WorldPairs.Pairs"/>, whose pairs are always to read.</summary>
    public Pairs<TFirst, TSecond> Pairs<TFirst, TSecond>(IRelation<TFirst, TSecond> relation)
        where TFirst : struct
        where TSecond : struct => _world.Pairs(relation);

    /// <summary>
    /// The entities that have these components, a whole array at a time. Read a component's values with
    /// <see cref="ReadOnlyChunk.Read{T}"/>, and change them with <see cref="Changes.Edit{T}"/>.
    /// </summary>
    public ReadOnlyChunks Chunks<T1>()
        where T1 : struct => new(_world, default(ComponentMask).With(_world.TypeId<T1>()));

    /// <inheritdoc cref="Chunks{T1}"/>
    public ReadOnlyChunks Chunks<T1, T2>()
        where T1 : struct
        where T2 : struct => new(_world, default(ComponentMask).With(_world.TypeId<T1>()).With(_world.TypeId<T2>()));

    /// <inheritdoc cref="Chunks{T1}"/>
    public ReadOnlyChunks Chunks<T1, T2, T3>()
        where T1 : struct
        where T2 : struct
        where T3 : struct =>
        new(_world, default(ComponentMask).With(_world.TypeId<T1>()).With(_world.TypeId<T2>()).With(_world.TypeId<T3>()));

    /// <inheritdoc cref="Chunks{T1}"/>
    public ReadOnlyChunks Chunks<T1, T2, T3, T4>()
        where T1 : struct
        where T2 : struct
        where T3 : struct
        where T4 : struct =>
        new(_world, default(ComponentMask).With(_world.TypeId<T1>()).With(_world.TypeId<T2>()).With(_world.TypeId<T3>()).With(_world.TypeId<T4>()));
}

/// <summary>One entity of a <see cref="ReadOnlyQuery{T1}"/>.</summary>
public readonly ref struct ReadOnlyRow<T1>(Entity entity, ref readonly T1 first)
{
    private readonly ref readonly T1 _first = ref first;

    public Entity Entity { get; } = entity;

    public ref readonly T1 First => ref _first;
}

public readonly ref struct ReadOnlyQuery<T1>(World world)
    where T1 : struct
{
    public Enumerator GetEnumerator() => new(world.Query<T1>().GetEnumerator());

    public ref struct Enumerator(Query<T1>.Enumerator rows)
    {
        private Query<T1>.Enumerator _rows = rows;

        public readonly ReadOnlyRow<T1> Current
        {
            get
            {
                var row = _rows.Current;
                return new(row.Entity, in row.First);
            }
        }

        public bool MoveNext() => _rows.MoveNext();

        public void Dispose() => _rows.Dispose();
    }
}

/// <summary>One entity of a <see cref="ReadOnlyQuery{T1, T2}"/>.</summary>
public readonly ref struct ReadOnlyRow<T1, T2>(Entity entity, ref readonly T1 first, ref readonly T2 second)
{
    private readonly ref readonly T1 _first = ref first;
    private readonly ref readonly T2 _second = ref second;

    public Entity Entity { get; } = entity;

    public ref readonly T1 First => ref _first;

    public ref readonly T2 Second => ref _second;
}

public readonly ref struct ReadOnlyQuery<T1, T2>(World world)
    where T1 : struct
    where T2 : struct
{
    public Enumerator GetEnumerator() => new(world.Query<T1, T2>().GetEnumerator());

    public ref struct Enumerator(Query<T1, T2>.Enumerator rows)
    {
        private Query<T1, T2>.Enumerator _rows = rows;

        public readonly ReadOnlyRow<T1, T2> Current
        {
            get
            {
                var row = _rows.Current;
                return new(row.Entity, in row.First, in row.Second);
            }
        }

        public bool MoveNext() => _rows.MoveNext();

        public void Dispose() => _rows.Dispose();
    }
}

/// <summary>One entity of a <see cref="ReadOnlyQuery{T1, T2, T3}"/>.</summary>
public readonly ref struct ReadOnlyRow<T1, T2, T3>(Entity entity, ref readonly T1 first, ref readonly T2 second, ref readonly T3 third)
{
    private readonly ref readonly T1 _first = ref first;
    private readonly ref readonly T2 _second = ref second;
    private readonly ref readonly T3 _third = ref third;

    public Entity Entity { get; } = entity;

    public ref readonly T1 First => ref _first;

    public ref readonly T2 Second => ref _second;

    public ref readonly T3 Third => ref _third;
}

public readonly ref struct ReadOnlyQuery<T1, T2, T3>(World world)
    where T1 : struct
    where T2 : struct
    where T3 : struct
{
    public Enumerator GetEnumerator() => new(world.Query<T1, T2, T3>().GetEnumerator());

    public ref struct Enumerator(Query<T1, T2, T3>.Enumerator rows)
    {
        private Query<T1, T2, T3>.Enumerator _rows = rows;

        public readonly ReadOnlyRow<T1, T2, T3> Current
        {
            get
            {
                var row = _rows.Current;
                return new(row.Entity, in row.First, in row.Second, in row.Third);
            }
        }

        public bool MoveNext() => _rows.MoveNext();

        public void Dispose() => _rows.Dispose();
    }
}

/// <summary>One entity of a <see cref="ReadOnlyQuery{T1, T2, T3, T4}"/>.</summary>
public readonly ref struct ReadOnlyRow<T1, T2, T3, T4>(ReadOnlyRow<T1, T2, T3> row, ref readonly T4 fourth)
{
    private readonly ReadOnlyRow<T1, T2, T3> _row = row;
    private readonly ref readonly T4 _fourth = ref fourth;

    public Entity Entity => _row.Entity;

    public ref readonly T1 First => ref _row.First;

    public ref readonly T2 Second => ref _row.Second;

    public ref readonly T3 Third => ref _row.Third;

    public ref readonly T4 Fourth => ref _fourth;
}

public readonly ref struct ReadOnlyQuery<T1, T2, T3, T4>(World world)
    where T1 : struct
    where T2 : struct
    where T3 : struct
    where T4 : struct
{
    public Enumerator GetEnumerator() => new(world.Query<T1, T2, T3, T4>().GetEnumerator());

    public ref struct Enumerator(Query<T1, T2, T3, T4>.Enumerator rows)
    {
        private Query<T1, T2, T3, T4>.Enumerator _rows = rows;

        public readonly ReadOnlyRow<T1, T2, T3, T4> Current
        {
            get
            {
                var row = _rows.Current;
                return new(new(row.Entity, in row.First, in row.Second, in row.Third), in row.Fourth);
            }
        }

        public bool MoveNext() => _rows.MoveNext();

        public void Dispose() => _rows.Dispose();
    }
}

/// <summary>Entities with the same mix of components. Index i of each span belongs to entity i.</summary>
public readonly ref struct ReadOnlyChunk
{
    private readonly World _world;

    internal ReadOnlyChunk(World world, Archetype archetype)
    {
        _world = world;
        Archetype = archetype;
    }

    public ReadOnlySpan<Entity> Entities => Archetype.Entities.AsSpan(0, Archetype.Count);

    internal Archetype Archetype { get; }

    /// <summary>These entities' values of a component. Throws when they don't have it.</summary>
    public ReadOnlySpan<T> Read<T>()
        where T : struct =>
        Archetype.ColumnOrNull<T>(_world.TypeId<T>()) is { } column
            ? column.Values.AsSpan(0, Archetype.Count)
            : throw new InvalidOperationException($"These entities have no {typeof(T).Name}. Ask for it in Chunks.");
}

public readonly ref struct ReadOnlyChunks
{
    private readonly World _world;
    private readonly ComponentMask _mask;

    internal ReadOnlyChunks(World world, ComponentMask mask)
    {
        _world = world;
        _mask = mask;
    }

    public Enumerator GetEnumerator() => new(_world, _mask);

    public ref struct Enumerator
    {
        private readonly World _world;
        private ChunkCursor _cursor;

        internal Enumerator(World world, ComponentMask mask)
        {
            _world = world;
            _cursor = new ChunkCursor(world, mask);
        }

        public readonly ReadOnlyChunk Current => new(_world, _cursor.Archetype);

        public bool MoveNext() => _cursor.MoveNext();

        public readonly void Dispose() => _cursor.Dispose();
    }
}
