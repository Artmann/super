namespace Super;

/// <summary>
/// Finds what changed in a world since a program on the link was last told, and writes that down: the entities that came
/// and went, and the components that are new, another value or gone. The first world is all new, and so is one that the
/// program asked for afresh, before which it's told that all it knew of is gone. It works on copies, so a
/// world that was never copied, as the program was slow, only makes the next difference bigger.
/// </summary>
internal sealed class LinkEntities(LinkComponents components)
{
    private readonly List<Entity> _new = [];
    private readonly Dictionary<Entity, (SceneOrigin Scene, int Place)> _origins = [];
    private Known[] _known = [];
    private long _round;

    /// <summary>What the program was told of the entity with an ID.</summary>
    private struct Known
    {
        public bool Alive;
        public int Generation;
        public ComponentMask Mask;

        /// <summary>The last round it was in the world.</summary>
        public long Seen;
    }

    /// <summary>Writes what changed, and then the tick it's from, which says that the lines before it are whole.</summary>
    public void Write(WorldCopy world, LinkLines lines)
    {
        _round++;
        _new.Clear();
        if (world.Afresh)
        {
            // Every entity it knew of wasn't seen this round yet.
            WriteGone(lines);
            components.ForgetAll();
        }

        foreach (var table in world.Tables)
        {
            foreach (var entity in table.Entities)
            {
                See(entity, table.Mask, lines);
            }
        }

        WriteGone(lines);
        WriteNew(world, lines);
        foreach (var table in world.Tables)
        {
            for (int i = 0; i < table.Types.Length; i++)
            {
                components.Of(table.Types[i])!.Write(table.Rows(i), table.Entities, lines);
            }
        }

        lines.Add($"tick {world.Tick}");
    }

    /// <summary>Notes that an entity is there, and writes which components were taken from it.</summary>
    private void See(Entity entity, in ComponentMask mask, LinkLines lines)
    {
        if (entity.Id >= _known.Length)
        {
            Array.Resize(ref _known, Math.Max(entity.Id + 1, _known.Length * 2));
        }

        ref var known = ref _known[entity.Id];
        if (!known.Alive || known.Generation != entity.Generation)
        {
            if (known.Alive)
            {
                lines.Add("destroy ", new Entity(entity.Id, known.Generation));
            }

            _new.Add(entity);
        }
        else if (!known.Mask.Equals(mask))
        {
            for (int type = known.Mask.Next(-1); type >= 0; type = known.Mask.Next(type))
            {
                if (!mask.Has(type) && components.Of(type) is { } gone)
                {
                    gone.Forget(entity);
                    lines.Add("unset ", entity, $" {gone.Name}");
                }
            }
        }

        known = new Known { Alive = true, Generation = entity.Generation, Mask = mask, Seen = _round };
    }

    private void WriteGone(LinkLines lines)
    {
        for (int id = 0; id < _known.Length; id++)
        {
            ref var known = ref _known[id];
            if (known.Alive && known.Seen != _round)
            {
                known.Alive = false;
                lines.Add("destroy ", new Entity(id, known.Generation));
            }
        }
    }

    /// <summary>Writes the entities that came, each with the scene file it's from and its path there, if it's from one.</summary>
    private void WriteNew(WorldCopy world, LinkLines lines)
    {
        if (_new.Count == 0)
        {
            return;
        }

        _origins.Clear();
        foreach (var origin in world.Scenes)
        {
            for (int i = 0; i < origin.Made.Length; i++)
            {
                _origins[origin.Made[i]] = (origin, i);
            }
        }

        foreach (var entity in _new)
        {
            lines.Add("spawn ", entity, _origins.TryGetValue(entity, out var from)
                ? $" {LinkLines.Word(from.Scene.Name)} {LinkLines.Word(from.Scene.Plan.Entities[from.Place].Path)} {(from.Scene.Placed ? "placed" : "opened")}"
                : "");
        }
    }
}
