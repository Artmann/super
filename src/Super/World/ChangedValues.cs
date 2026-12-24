using System.Text;

namespace Super;

/// <summary>The new values <see cref="Changes"/> holds for one component type.</summary>
internal abstract class ChangedValues
{
    /// <summary>The component type's name.</summary>
    public abstract string Name { get; }

    public abstract bool IsEmpty { get; }

    /// <summary>Writes the values to the world, and forgets them.</summary>
    public abstract void Apply();

    public abstract void Forget();

    /// <summary>A line for each new value. When <paramref name="exact"/>, whole archetypes add a hash of theirs.</summary>
    public abstract void Describe(StringBuilder text, bool exact);
}

/// <summary>
/// New values for single entities and for every entity of whole archetypes. An entity's value is in one or the other,
/// so none is written twice. Its arrays grow to the most it has held and are used again.
/// </summary>
internal sealed class ChangedValues<T>(World world) : ChangedValues
    where T : struct
{
    private readonly int _type = world.TypeId<T>();
    private readonly ChangedSingles<T> _singles = new();
    private readonly List<ChangedArchetype<T>> _wholes = [];
    private int _wholeCount;

    public override string Name => typeof(T).Name;

    public override bool IsEmpty => _singles.Count == 0 && _wholeCount == 0;

    public bool Has(Entity entity) => _singles.Has(entity) || WholeOf(entity, out _) is not null;

    public ref readonly T Of(Entity entity)
    {
        if (WholeOf(entity, out int row) is { } whole)
        {
            return ref whole.Values[row];
        }

        return ref _singles.Of(entity);
    }

    public void Put(Entity entity, in T value)
    {
        if (WholeOf(entity, out int row) is { } whole)
        {
            whole.Values[row] = value;
            return;
        }

        _singles.Put(entity, in value);
    }

    /// <summary>A copy of the archetype's values, to change.</summary>
    public Span<T> Edit(Archetype archetype)
    {
        bool taken = _singles.AnyIn(world, archetype);
        for (int i = 0; i < _wholeCount; i++)
        {
            taken |= _wholes[i].Archetype == archetype;
        }

        if (taken)
        {
            throw new InvalidOperationException(
                $"These changes already have new {Name} values for the same entities, and one would be lost.");
        }

        if (_wholeCount == _wholes.Count)
        {
            _wholes.Add(new ChangedArchetype<T>());
        }

        return _wholes[_wholeCount++].Copy(archetype, archetype.Column<T>(_type).Values);
    }

    /// <summary>The first new value that <paramref name="isIt"/> picks, and whose it is.</summary>
    public bool TryFind(Func<T, bool> isIt, out Entity entity, out T value)
    {
        if (_singles.TryFind(isIt, out entity, out value))
        {
            return true;
        }

        for (int i = 0; i < _wholeCount; i++)
        {
            if (_wholes[i].TryFind(isIt, out entity, out value))
            {
                return true;
            }
        }

        return false;
    }

    public override void Apply()
    {
        _singles.Apply(world);
        for (int i = 0; i < _wholeCount; i++)
        {
            _wholes[i].WriteTo(_wholes[i].Archetype!.Column<T>(_type).Values);
        }

        _wholeCount = 0;
    }

    public override void Forget()
    {
        _singles.Forget();
        _wholeCount = 0;
    }

    public override void Describe(StringBuilder text, bool exact)
    {
        _singles.Describe(world, text);
        for (int i = 0; i < _wholeCount; i++)
        {
            text.Append($"{_wholes[i].Values.Length} entities: {Name}");
            text.AppendLine(exact ? $" #{_wholes[i].Hash()}" : "");
        }
    }

    // The whole archetype the entity's value is in, and its row there, if its archetype was edited.
    private ChangedArchetype<T>? WholeOf(Entity entity, out int row)
    {
        row = -1;
        if (_wholeCount == 0)
        {
            return null;
        }

        ref var slot = ref world.Entities.Of(entity);
        row = slot.Row;
        for (int i = 0; i < _wholeCount; i++)
        {
            if (_wholes[i].Archetype == slot.Archetype)
            {
                return _wholes[i];
            }
        }

        return null;
    }
}

/// <summary>New values for single entities.</summary>
internal sealed class ChangedSingles<T>
    where T : struct
{
    // Where each entity's value is, plus one, by the entity's ID. 0 is none.
    private int[] _place = [];
    private Entity[] _entities = new Entity[16];
    private T[] _values = new T[16];

    public int Count { get; private set; }

    public bool Has(Entity entity) => entity.Id < _place.Length && _place[entity.Id] != 0;

    public ref readonly T Of(Entity entity) => ref _values[_place[entity.Id] - 1];

    public void Put(Entity entity, in T value)
    {
        if (entity.Id >= _place.Length)
        {
            Array.Resize(ref _place, Math.Max(entity.Id + 1, _place.Length * 2));
        }

        ref int place = ref _place[entity.Id];
        if (place == 0)
        {
            if (Count == _values.Length)
            {
                Array.Resize(ref _values, Count * 2);
                Array.Resize(ref _entities, Count * 2);
            }

            _entities[Count] = entity;
            place = ++Count;
        }

        _values[place - 1] = value;
    }

    public bool AnyIn(World world, Archetype archetype)
    {
        for (int i = 0; i < Count; i++)
        {
            if (world.Entities.Of(_entities[i]).Archetype == archetype)
            {
                return true;
            }
        }

        return false;
    }

    public bool TryFind(Func<T, bool> isIt, out Entity entity, out T value)
    {
        for (int i = 0; i < Count; i++)
        {
            if (isIt(_values[i]))
            {
                (entity, value) = (_entities[i], _values[i]);
                return true;
            }
        }

        (entity, value) = (default, default);
        return false;
    }

    public void Apply(World world)
    {
        for (int i = 0; i < Count; i++)
        {
            world.Get<T>(_entities[i]) = _values[i];
        }

        Forget();
    }

    public void Forget()
    {
        for (int i = 0; i < Count; i++)
        {
            _place[_entities[i].Id] = 0;
        }

        Count = 0;
    }

    public void Describe(World world, StringBuilder text)
    {
        for (int i = 0; i < Count; i++)
        {
            text.AppendLine($"Entity {_entities[i].Id}: {world.Get<T>(_entities[i])} -> {_values[i]}");
        }
    }
}

/// <summary>New values for every entity of one archetype, and whose they were when copied.</summary>
internal sealed class ChangedArchetype<T>
    where T : struct
{
    private Entity[] _entities = [];
    private T[] _values = [];
    private int _count;

    public Archetype? Archetype { get; private set; }

    public Span<T> Values => _values.AsSpan(0, _count);

    public Span<T> Copy(Archetype archetype, T[] column)
    {
        Archetype = archetype;
        _count = archetype.Count;
        if (_values.Length < _count)
        {
            _entities = new Entity[archetype.Entities.Length];
            _values = new T[archetype.Entities.Length];
        }

        archetype.Entities.AsSpan(0, _count).CopyTo(_entities);
        column.AsSpan(0, _count).CopyTo(_values);
        return Values;
    }

    public bool TryFind(Func<T, bool> isIt, out Entity entity, out T value)
    {
        for (int i = 0; i < _count; i++)
        {
            if (isIt(_values[i]))
            {
                (entity, value) = (_entities[i], _values[i]);
                return true;
            }
        }

        (entity, value) = (default, default);
        return false;
    }

    public int Hash()
    {
        var hash = new HashCode();
        foreach (ref readonly var value in Values)
        {
            hash.Add(value);
        }

        return hash.ToHashCode();
    }

    public void WriteTo(T[] column)
    {
        // Rows move when entities come and go, and a value must not land on another entity.
        if (!Archetype!.Entities.AsSpan(0, Archetype.Count).SequenceEqual(_entities.AsSpan(0, _count)))
        {
            throw new InvalidOperationException(
                $"Entities came or went after their {typeof(T).Name} values were edited. Apply changes before the world changes in other ways.");
        }

        Values.CopyTo(column);
    }
}
