namespace Super.Tests;

public class ChunksTests
{
    private readonly World _world = new();

    private record struct Position(int Value);

    private record struct Speed(int Value);

    private record struct Colour(int Value);

    private record struct Weight(int Value);

    [Fact]
    public void Chunks_hold_every_entity_that_has_the_components_and_no_other()
    {
        var plain = _world.Spawn(new Position(1), new Speed(10));
        var coloured = _world.Spawn(new Position(2), new Speed(20), new Colour(0));
        _world.Spawn(new Position(3));

        var found = new List<(Entity, int, int)>();
        int chunks = 0;
        foreach (var chunk in _world.Chunks<Position, Speed>())
        {
            chunks++;
            for (int i = 0; i < chunk.Entities.Length; i++)
            {
                found.Add((chunk.Entities[i], chunk.First[i].Value, chunk.Second[i].Value));
            }
        }

        Assert.Equal([(plain, 1, 10), (coloured, 2, 20)], found);
        Assert.Equal(2, chunks);
    }

    [Fact]
    public void Spans_end_at_the_last_entity()
    {
        _world.Spawn(new Position(1), new Speed(2), new Colour(3), new Weight(4));

        foreach (var chunk in _world.Chunks<Position, Speed, Colour, Weight>())
        {
            Assert.Equal([new Position(1)], chunk.First.ToArray());
            Assert.Equal([new Speed(2)], chunk.Second.ToArray());
            Assert.Equal([new Colour(3)], chunk.Third.ToArray());
            Assert.Equal([new Weight(4)], chunk.Fourth.ToArray());
            Assert.Equal(1, chunk.Entities.Length);
        }

        Assert.Equal(1, _world.Count<Weight>());
    }

    [Fact]
    public void Writing_a_span_changes_the_entities()
    {
        var entity = _world.Spawn(new Position(1), new Speed(5), new Colour(0));

        foreach (var chunk in _world.Chunks<Position, Speed, Colour>())
        {
            chunk.First[0].Value += chunk.Second[0].Value;
        }

        Assert.Equal(6, _world.Get<Position>(entity).Value);
    }

    [Fact]
    public void Destroying_and_spawning_wait_for_the_loop_to_end()
    {
        var first = _world.Spawn(new Position(1));
        _world.Spawn(new Position(2));

        int seen = 0;
        foreach (var chunk in _world.Chunks<Position>())
        {
            _world.Destroy(first);
            _world.Spawn(new Position(3));
            Assert.True(_world.IsAlive(first));
            Assert.Equal([new Position(1), new Position(2)], chunk.First.ToArray());
            seen += chunk.First.Length;
        }

        Assert.Equal(2, seen);
        Assert.False(_world.IsAlive(first));
        Assert.Equal(2, _world.Count<Position>());
        Assert.False(_world.IsQuerying);
    }

    [Fact]
    public void A_parent_written_through_a_span_takes_its_child_along()
    {
        var old = _world.Spawn(new Position(1));
        var next = _world.Spawn(new Position(2));
        var child = _world.Spawn(new Position(3), new Parent(old));

        foreach (var chunk in _world.Chunks<Parent>())
        {
            chunk.First[0] = new Parent(next);
        }

        _world.Destroy(old);
        Assert.True(_world.IsAlive(child));
        _world.Destroy(next);
        Assert.False(_world.IsAlive(child));
    }

    [Fact]
    public void Walking_chunks_allocates_nothing()
    {
        _world.Spawn(new Position(1), new Speed(1));
        Move();

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++)
        {
            Move();
        }

        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    private void Move()
    {
        foreach (var chunk in _world.Chunks<Position, Speed>())
        {
            for (int i = 0; i < chunk.First.Length; i++)
            {
                chunk.First[i].Value += chunk.Second[i].Value;
            }
        }
    }
}
