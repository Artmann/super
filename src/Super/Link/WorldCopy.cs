namespace Super;

/// <summary>The entities of one archetype as they were at the end of a tick.</summary>
internal sealed class TableCopy
{
    private readonly Archetype _archetype;
    private readonly int[] _types;
    private readonly ComponentColumn?[] _columns;
    private Entity[] _entities = [];
    private int _count;

    public TableCopy(Archetype archetype, LinkComponents components)
    {
        _archetype = archetype;
        var types = new List<int>();
        for (int type = Mask.Next(-1); type >= 0; type = Mask.Next(type))
        {
            if (components.Shows(type, archetype))
            {
                types.Add(type);
            }
        }

        _types = [.. types];
        _columns = new ComponentColumn?[_types.Length];
    }

    public ComponentMask Mask => _archetype.Mask;

    public ReadOnlySpan<Entity> Entities => _entities.AsSpan(0, _count);

    /// <summary>The IDs of the component types that are copied.</summary>
    public ReadOnlySpan<int> Types => _types;

    /// <summary>The components of the type at this place in <see cref="Types"/>.</summary>
    public ComponentColumn Rows(int place) => _columns[place]!;

    /// <summary>Copies the archetype as it is now, on the game's thread.</summary>
    public void Take()
    {
        _count = _archetype.Count;
        if (_entities.Length < _count)
        {
            _entities = new Entity[_archetype.Entities.Length];
        }

        Array.Copy(_archetype.Entities, _entities, _count);
        for (int i = 0; i < _types.Length; i++)
        {
            _columns[i] = _archetype.ColumnOf(_types[i]).CopyRows(_columns[i], _count);
        }
    }
}

/// <summary>A copy of a scene file in the world: its name, what's in it, and the entity each of those became.</summary>
internal readonly record struct SceneOrigin(string Name, ScenePlan Plan, Entity[] Made);

/// <summary>
/// The world at the end of a tick, copied on the game's thread so that another can look through it while the game goes
/// on. Copying packed arrays is quick, and finding what changed and writing it out are not. The two threads take turns
/// with it: the game fills it only while <see cref="Filled"/> is false, and the other reads it only while it's true.
/// </summary>
internal sealed class WorldCopy(LinkComponents components)
{
    private readonly Dictionary<Archetype, TableCopy> _tables = [];
    private volatile bool _filled;

    /// <summary>Whether it holds a world that hasn't been read yet.</summary>
    public bool Filled => _filled;

    public long Tick { get; private set; }

    /// <summary>Whether whoever reads it should count everything in it as new.</summary>
    public bool Afresh { get; private set; }

    /// <summary>The archetypes that had entities.</summary>
    public List<TableCopy> Tables { get; } = [];

    /// <summary>The copies of scene files there were, for which entity has which name.</summary>
    public List<SceneOrigin> Scenes { get; } = [];

    /// <summary>Fills it with the world as it is, on the game's thread.</summary>
    public void Fill(World world, Scene? open, long tick, bool afresh)
    {
        Tick = tick;
        Afresh = afresh;
        Tables.Clear();
        int index = -1;
        while (world.Archetypes.NextMatching(ref index, default) is { } archetype)
        {
            if (!_tables.TryGetValue(archetype, out var table))
            {
                _tables.Add(archetype, table = new TableCopy(archetype, components));
            }

            table.Take();
            Tables.Add(table);
        }

        FillScenes(world, open);
        _filled = true;
    }

    /// <summary>Gives it back to the game's thread, once it's been read.</summary>
    public void Release() => _filled = false;

    private void FillScenes(World world, Scene? open)
    {
        Scenes.Clear();
        if (open?.Opened is { } opened)
        {
            Scenes.Add(new SceneOrigin(opened.Name, opened.Plan, opened.Made));
        }

        int placed = world.Archetypes.TypeIdOrMissing<PlacedCopy>();
        if (placed < 0)
        {
            return;
        }

        int index = -1;
        while (world.Archetypes.NextMatching(ref index, default(ComponentMask).With(placed)) is { } archetype)
        {
            foreach (var mark in archetype.Column<PlacedCopy>(placed).Values.AsSpan(0, archetype.Count))
            {
                var copy = mark.Copy;
                Scenes.Add(new SceneOrigin(copy.Name, copy.Plan, copy.Made));
            }
        }
    }
}

/// <summary>
/// The component types a program on the link is told of, by their ID in the world. The game's thread finds each the
/// first time a world with it is copied, before the other thread sees that copy.
/// </summary>
internal sealed class LinkComponents(System.Text.Json.JsonSerializerOptions values)
{
    private readonly LinkComponent?[] _byType = new LinkComponent?[ComponentMask.MaxTypes];
    private readonly bool[] _known = new bool[ComponentMask.MaxTypes];

    /// <summary>Whether the type is one a program is told of. Asked on the game's thread.</summary>
    public bool Shows(int type, Archetype archetype)
    {
        if (!_known[type])
        {
            _known[type] = true;
            _byType[type] = archetype.ColumnOf(type).ForLink(values);
        }

        return _byType[type] is not null;
    }

    /// <summary>What's known of a type, or null for one that isn't told of.</summary>
    public LinkComponent? Of(int type) => _byType[type];

    /// <summary>Forgets every value that was sent, for a program that's told of everything anew.</summary>
    public void ForgetAll()
    {
        foreach (var component in _byType)
        {
            component?.ForgetAll();
        }
    }
}
