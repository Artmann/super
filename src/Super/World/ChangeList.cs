namespace Super;

/// <summary>
/// The changes waiting in <see cref="PendingChanges"/>, in call order. Each entity's changes are linked, newest to
/// oldest, so finding what waits for one entity never walks the others'.
/// </summary>
internal sealed class ChangeList
{
    private readonly List<Change> _changes = [];

    // By entity ID: where its newest change is, plus one, so 0 means it has none.
    private int[] _newest = new int[64];

    public enum Kind
    {
        Add,
        Remove,
        Destroy,
        Added,
        Done, // An Added entry already run, before a removal of its component.
        Spawn, // A whole spawn, made in one move when the query ends.
    }

    public int Count => _changes.Count;

    public Change this[int index] => _changes[index];

    public void Append(Kind kind, Entity entity, int type, int index)
    {
        if (entity.Id >= _newest.Length)
        {
            Array.Resize(ref _newest, Math.Max(entity.Id + 1, _newest.Length * 2));
        }

        _changes.Add(new Change(kind, entity, type, index, NewestOf(entity)));
        _newest[entity.Id] = _changes.Count;
    }

    /// <summary>
    /// Where the newest change to an entity with this ID waits, or -1. An ID used again while the changes are made
    /// shares its links with the entity that had it before, so compare each change's entity too.
    /// </summary>
    public int NewestOf(Entity entity) => entity.Id < _newest.Length ? _newest[entity.Id] - 1 : -1;

    public void MarkDone(int index) => _changes[index] = _changes[index] with { Kind = Kind.Done };

    public void Clear()
    {
        foreach (var change in _changes)
        {
            _newest[change.Entity.Id] = 0;
        }

        _changes.Clear();
    }

    /// <summary>
    /// One waiting change. <paramref name="Index"/> is where its value waits, and <paramref name="Previous"/> where the
    /// change before it with the same entity ID does, or -1.
    /// </summary>
    public readonly record struct Change(Kind Kind, Entity Entity, int Type, int Index, int Previous);
}
