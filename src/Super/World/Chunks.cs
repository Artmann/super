namespace Super;

/// <summary>Walks entities a whole array at a time, where a <c>Query</c> gives one row at a time.</summary>
public static class WorldChunks
{
    /// <summary>
    /// The entities that have these components, in chunks: one for each mix of components they come in, with each
    /// component's values side by side as a span. Pass the spans to a static method, as a <c>ReadOnlySpan</c> for what it
    /// only reads, and its signature says what it can change. Like a query, it allocates nothing, visits entities in a
    /// repeatable order, and holds changes to the world's shape until the loop ends.
    /// </summary>
    public static Chunks<T1> Chunks<T1>(this World world)
        where T1 : struct =>
        new(world);

    /// <inheritdoc cref="Chunks{T1}(World)"/>
    public static Chunks<T1, T2> Chunks<T1, T2>(this World world)
        where T1 : struct
        where T2 : struct =>
        new(world);

    /// <inheritdoc cref="Chunks{T1}(World)"/>
    public static Chunks<T1, T2, T3> Chunks<T1, T2, T3>(this World world)
        where T1 : struct
        where T2 : struct
        where T3 : struct =>
        new(world);

    /// <inheritdoc cref="Chunks{T1}(World)"/>
    public static Chunks<T1, T2, T3, T4> Chunks<T1, T2, T3, T4>(this World world)
        where T1 : struct
        where T2 : struct
        where T3 : struct
        where T4 : struct =>
        new(world);
}

/// <summary>Moves from one matching archetype to the next, and has the world wait with changes to its shape meanwhile.</summary>
internal ref struct ChunkCursor
{
    private readonly World _world;
    private ArchetypeCursor _cursor;

    public ChunkCursor(World world, ComponentMask mask)
    {
        _world = world;
        _cursor = new ArchetypeCursor(world, mask);
        world.BeginIteration();
    }

    public readonly Archetype Archetype => _cursor.Archetype!;

    public bool MoveNext() => _cursor.MoveNextArchetype();

    public readonly void Dispose() => _world.EndIteration();
}

/// <summary>Entities with the same mix of components. Index i of each span belongs to entity i.</summary>
public readonly ref struct Chunk<T1>
    where T1 : struct
{
    internal Chunk(World world, Archetype archetype)
    {
        Entities = archetype.Entities.AsSpan(0, archetype.Count);
        First = archetype.Column<T1>(world.TypeId<T1>()).Values.AsSpan(0, archetype.Count);
    }

    public ReadOnlySpan<Entity> Entities { get; }

    public Span<T1> First { get; }
}

public readonly ref struct Chunks<T1>(World world)
    where T1 : struct
{
    public Enumerator GetEnumerator() => new(world);

    public ref struct Enumerator
    {
        private readonly World _world;
        private ChunkCursor _cursor;

        internal Enumerator(World world)
        {
            _world = world;
            _cursor = new ChunkCursor(world, default(ComponentMask).With(world.TypeId<T1>()));
        }

        public readonly Chunk<T1> Current => new(_world, _cursor.Archetype);

        public bool MoveNext() => _cursor.MoveNext();

        public readonly void Dispose() => _cursor.Dispose();
    }
}

/// <summary>Entities with the same mix of components. Index i of each span belongs to entity i.</summary>
public readonly ref struct Chunk<T1, T2>
    where T1 : struct
    where T2 : struct
{
    internal Chunk(World world, Archetype archetype)
    {
        Entities = archetype.Entities.AsSpan(0, archetype.Count);
        First = archetype.Column<T1>(world.TypeId<T1>()).Values.AsSpan(0, archetype.Count);
        Second = archetype.Column<T2>(world.TypeId<T2>()).Values.AsSpan(0, archetype.Count);
    }

    public ReadOnlySpan<Entity> Entities { get; }

    public Span<T1> First { get; }

    public Span<T2> Second { get; }
}

public readonly ref struct Chunks<T1, T2>(World world)
    where T1 : struct
    where T2 : struct
{
    public Enumerator GetEnumerator() => new(world);

    public ref struct Enumerator
    {
        private readonly World _world;
        private ChunkCursor _cursor;

        internal Enumerator(World world)
        {
            _world = world;
            _cursor = new ChunkCursor(world, default(ComponentMask).With(world.TypeId<T1>()).With(world.TypeId<T2>()));
        }

        public readonly Chunk<T1, T2> Current => new(_world, _cursor.Archetype);

        public bool MoveNext() => _cursor.MoveNext();

        public readonly void Dispose() => _cursor.Dispose();
    }
}

/// <summary>Entities with the same mix of components. Index i of each span belongs to entity i.</summary>
public readonly ref struct Chunk<T1, T2, T3>
    where T1 : struct
    where T2 : struct
    where T3 : struct
{
    internal Chunk(World world, Archetype archetype)
    {
        Entities = archetype.Entities.AsSpan(0, archetype.Count);
        First = archetype.Column<T1>(world.TypeId<T1>()).Values.AsSpan(0, archetype.Count);
        Second = archetype.Column<T2>(world.TypeId<T2>()).Values.AsSpan(0, archetype.Count);
        Third = archetype.Column<T3>(world.TypeId<T3>()).Values.AsSpan(0, archetype.Count);
    }

    public ReadOnlySpan<Entity> Entities { get; }

    public Span<T1> First { get; }

    public Span<T2> Second { get; }

    public Span<T3> Third { get; }
}

public readonly ref struct Chunks<T1, T2, T3>(World world)
    where T1 : struct
    where T2 : struct
    where T3 : struct
{
    public Enumerator GetEnumerator() => new(world);

    public ref struct Enumerator
    {
        private readonly World _world;
        private ChunkCursor _cursor;

        internal Enumerator(World world)
        {
            _world = world;
            _cursor = new ChunkCursor(world, default(ComponentMask).With(world.TypeId<T1>()).With(world.TypeId<T2>()).With(world.TypeId<T3>()));
        }

        public readonly Chunk<T1, T2, T3> Current => new(_world, _cursor.Archetype);

        public bool MoveNext() => _cursor.MoveNext();

        public readonly void Dispose() => _cursor.Dispose();
    }
}

/// <summary>Entities with the same mix of components. Index i of each span belongs to entity i.</summary>
public readonly ref struct Chunk<T1, T2, T3, T4>
    where T1 : struct
    where T2 : struct
    where T3 : struct
    where T4 : struct
{
    internal Chunk(World world, Archetype archetype)
    {
        Entities = archetype.Entities.AsSpan(0, archetype.Count);
        First = archetype.Column<T1>(world.TypeId<T1>()).Values.AsSpan(0, archetype.Count);
        Second = archetype.Column<T2>(world.TypeId<T2>()).Values.AsSpan(0, archetype.Count);
        Third = archetype.Column<T3>(world.TypeId<T3>()).Values.AsSpan(0, archetype.Count);
        Fourth = archetype.Column<T4>(world.TypeId<T4>()).Values.AsSpan(0, archetype.Count);
    }

    public ReadOnlySpan<Entity> Entities { get; }

    public Span<T1> First { get; }

    public Span<T2> Second { get; }

    public Span<T3> Third { get; }

    public Span<T4> Fourth { get; }
}

public readonly ref struct Chunks<T1, T2, T3, T4>(World world)
    where T1 : struct
    where T2 : struct
    where T3 : struct
    where T4 : struct
{
    public Enumerator GetEnumerator() => new(world);

    public ref struct Enumerator
    {
        private readonly World _world;
        private ChunkCursor _cursor;

        internal Enumerator(World world)
        {
            _world = world;
            _cursor = new ChunkCursor(world, default(ComponentMask).With(world.TypeId<T1>()).With(world.TypeId<T2>()).With(world.TypeId<T3>()).With(world.TypeId<T4>()));
        }

        public readonly Chunk<T1, T2, T3, T4> Current => new(_world, _cursor.Archetype);

        public bool MoveNext() => _cursor.MoveNext();

        public readonly void Dispose() => _cursor.Dispose();
    }
}
