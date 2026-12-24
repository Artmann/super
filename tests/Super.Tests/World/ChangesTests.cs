using Super.Testing;

namespace Super.Tests;

public class ChangesTests
{
    private record struct Health(int Left);

    private record struct Burning(int Seconds);

    private record struct Name(string Text);

    private readonly World _world = new();
    private int _read;

    private static Health Hurt(in Health health, int damage) => new(health.Left - damage);

    private int Left(Entity entity) => _world.Get<Health>(entity).Left;

    [Fact]
    public void Nothing_happens_until_the_changes_are_applied()
    {
        var hurt = _world.Spawn(new Health(5));
        var dying = _world.Spawn(new Health(1));
        var burning = _world.Spawn(new Health(9), new Burning(3));
        var changes = _world.ReadOnly.Changes();

        changes.Set(hurt, new Health(4));
        changes.Destroy(dying);
        changes.Add(hurt, new Burning(2));
        changes.Remove<Burning>(burning);
        var born = changes.Spawn(null, new Health(7), new Name("new"));

        Assert.Equal(5, Left(hurt));
        Assert.True(_world.IsAlive(dying));
        Assert.False(_world.Has<Burning>(hurt));
        Assert.True(_world.Has<Burning>(burning));
        Assert.Equal(3, _world.Count<Health>());

        changes.Apply();

        Assert.Equal(4, Left(hurt));
        Assert.False(_world.IsAlive(dying));
        Assert.Equal(new Burning(2), _world.Get<Burning>(hurt));
        Assert.False(_world.Has<Burning>(burning));
        Assert.Equal(7, Left(born));
        Assert.Equal("new", _world.Get<Name>(born).Text);
    }

    [Fact]
    public void Two_updates_of_one_entity_both_count()
    {
        var entity = _world.Spawn(new Health(10));
        var changes = _world.ReadOnly.Changes();

        changes.Update<Health, int>(entity, 3, Hurt);
        Assert.Equal(new Health(5), changes.Update<Health, int>(entity, 2, Hurt));
        changes.Apply();

        Assert.Equal(5, Left(entity));
    }

    [Fact]
    public void Setting_twice_throws_instead_of_losing_one()
    {
        var entity = _world.Spawn(new Health(10));
        var changes = _world.ReadOnly.Changes();
        changes.Set(entity, new Health(9));

        var error = Assert.Throws<InvalidOperationException>(() => changes.Set(entity, new Health(8)));

        Assert.Equal($"Entity {entity.Id} already has a new Health here, which would be lost. Use Update to build on it.", error.Message);
    }

    [Fact]
    public void Setting_what_an_entity_lacks_throws_at_once()
    {
        var entity = _world.Spawn(new Health(10));

        var error = Assert.Throws<InvalidOperationException>(() => _world.ReadOnly.Changes().Set(entity, new Burning(1)));

        Assert.Equal($"Entity {entity.Id} has no Burning.", error.Message);
    }

    [Fact]
    public void Editing_changes_every_entity_of_every_mix()
    {
        var plain = _world.Spawn(new Health(1));
        var burning = _world.Spawn(new Health(2), new Burning(0));
        var changes = _world.ReadOnly.Changes();
        foreach (var chunk in _world.ReadOnly.Chunks<Health>())
        {
            foreach (ref var health in changes.Edit<Health>(chunk))
            {
                health.Left += 10;
            }
        }

        Assert.Equal((1, 2), (Left(plain), Left(burning)));
        changes.Apply();
        Assert.Equal((11, 12), (Left(plain), Left(burning)));
    }

    [Fact]
    public void Editing_after_setting_one_of_the_same_entities_throws()
    {
        var entity = _world.Spawn(new Health(1));
        var changes = _world.ReadOnly.Changes();
        changes.Set(entity, new Health(2));

        var error = Assert.Throws<InvalidOperationException>(() => EditAll(changes));

        Assert.Equal("These changes already have new Health values for the same entities, and one would be lost.", error.Message);
    }

    [Fact]
    public void Setting_after_editing_throws_and_updating_builds_on_the_edit()
    {
        var entity = _world.Spawn(new Health(10));
        var changes = _world.ReadOnly.Changes();
        changes.Each<Health, int>(3, Hurt);

        var error = Assert.Throws<InvalidOperationException>(() => changes.Set(entity, new Health(2)));
        Assert.Equal($"Entity {entity.Id} already has a new Health here, which would be lost. Use Update to build on it.", error.Message);

        Assert.Equal(new Health(5), changes.Update<Health, int>(entity, 2, Hurt));
        changes.Apply();
        Assert.Equal(5, Left(entity));
    }

    [Fact]
    public void Entities_of_another_mix_than_the_edited_one_can_still_be_set()
    {
        var plain = _world.Spawn(new Health(1));
        var burning = _world.Spawn(new Health(2), new Burning(0));
        var changes = _world.ReadOnly.Changes();
        foreach (var chunk in _world.ReadOnly.Chunks<Health, Burning>())
        {
            changes.Edit<Health>(chunk).Fill(new Health(20));
        }

        changes.Set(plain, new Health(10));
        changes.Apply();

        Assert.Equal((10, 20), (Left(plain), Left(burning)));
    }

    [Fact]
    public void Each_and_SetAll_change_every_entity_that_has_the_component()
    {
        var plain = _world.Spawn(new Health(5));
        var burning = _world.Spawn(new Health(9), new Burning(4));
        var other = _world.Spawn(new Name("no health"));
        var changes = _world.ReadOnly.Changes();

        changes.Each<Health, int>(2, Hurt);
        changes.SetAll(new Burning(0));
        changes.Apply();

        Assert.Equal((3, 7), (Left(plain), Left(burning)));
        Assert.Equal(new Burning(0), _world.Get<Burning>(burning));
        Assert.Equal("no health", _world.Get<Name>(other).Text);
    }

    [Fact]
    public void Get_gives_a_component_as_it_will_be()
    {
        var untouched = _world.Spawn(new Health(1));
        var set = _world.Spawn(new Health(2));
        var edited = _world.Spawn(new Health(3), new Burning(0));
        var changes = _world.ReadOnly.Changes();
        changes.Set(set, new Health(20));
        foreach (var chunk in _world.ReadOnly.Chunks<Health, Burning>())
        {
            changes.Edit<Health>(chunk).Fill(new Health(30));
        }

        var first = changes.Spawn(null, new Health(40));
        var second = changes.Spawn(null, new Name("second"), new Health(50));

        Assert.Equal(new Health(1), changes.Get<Health>(untouched));
        Assert.Equal(new Health(20), changes.Get<Health>(set));
        Assert.Equal(new Health(30), changes.Get<Health>(edited));
        Assert.Equal(new Health(40), changes.Get<Health>(first));
        Assert.Equal(new Health(50), changes.Get<Health>(second));
        Assert.Equal("second", changes.Get<Name>(second).Text);
        Assert.Equal($"Entity {first.Id} has no Name.", Assert.Throws<InvalidOperationException>(() => changes.Get<Name>(first)).Message);
    }

    [Fact]
    public void The_changes_say_what_they_spawn_and_destroy()
    {
        var dying = _world.Spawn(new Health(1));
        var changes = _world.ReadOnly.Changes();
        Assert.Empty(changes.Spawned);
        Assert.Empty(changes.Destroyed);

        var first = changes.Spawn(null, new Health(2));
        var second = changes.Spawn(null, new Health(3), new Burning(1), new Name("x"), new Parent(first));
        changes.Destroy(dying);

        Assert.Equal([first, second], changes.Spawned);
        Assert.Equal([dying], changes.Destroyed);
        changes.Apply();
        Assert.Equal(first, _world.Get<Parent>(second).Value);
    }

    [Fact]
    public void Rows_of_three_and_four_components_can_be_read()
    {
        var entity = _world.Spawn(new Health(1), new Burning(2), new Name("three"), new Parent(default));
        var seen = new List<string>();
        foreach (var row in _world.ReadOnly.Query<Health, Burning, Name>())
        {
            seen.Add($"{row.Entity.Id} {row.First.Left} {row.Second.Seconds} {row.Third.Text}");
        }

        foreach (var row in _world.ReadOnly.Query<Health, Burning, Name, Parent>())
        {
            seen.Add($"{row.Entity.Id} {row.First.Left} {row.Second.Seconds} {row.Third.Text} {row.Fourth.Value.Id}");
        }

        Assert.Equal([$"{entity.Id} 1 2 three", $"{entity.Id} 1 2 three 0"], seen);
    }

    [Fact]
    public void Going_to_a_state_needs_systems_to_apply_it()
    {
        var changes = _world.ReadOnly.Changes();
        changes.Go(DayOfWeek.Friday);

        Assert.Equal($"Go to Friday{Environment.NewLine}", changes.ToString());
        var error = Assert.Throws<InvalidOperationException>(changes.Apply);
        Assert.Equal("These changes go to another game state, which only Systems can do. Return them from a system it runs.", error.Message);
    }

    [Fact]
    public void Editing_the_same_chunk_twice_throws()
    {
        _world.Spawn(new Health(1));
        var changes = _world.ReadOnly.Changes();
        EditAll(changes);

        Assert.StartsWith("These changes already have new Health", Assert.Throws<InvalidOperationException>(() => EditAll(changes)).Message);
    }

    [Fact]
    public void Edited_values_never_land_on_another_entity()
    {
        // The last entity moves into the first one's row, so the count is right but the rows aren't.
        var first = _world.Spawn(new Health(1));
        _world.Spawn(new Health(2));
        _world.Spawn(new Health(3));
        var changes = _world.ReadOnly.Changes();
        EditAll(changes);
        _world.Destroy(first);
        _world.Spawn(new Health(4));

        var error = Assert.Throws<InvalidOperationException>(changes.Apply);

        Assert.StartsWith("Entities came or went after their Health values were edited.", error.Message);
    }

    [Fact]
    public void A_spawned_entity_can_be_a_parent_in_the_same_changes()
    {
        var changes = _world.ReadOnly.Changes();
        var parent = changes.Spawn(null, new Health(1));
        var child = changes.Spawn(null, new Health(2), new Parent(parent));
        changes.Apply();

        Assert.Equal(parent, _world.Get<Parent>(child).Value);
        _world.Destroy(parent);
        Assert.False(_world.IsAlive(child));
    }

    [Fact]
    public void An_entity_being_destroyed_is_not_alive_in_the_changes()
    {
        var entity = _world.Spawn(new Health(1));
        var other = _world.Spawn(new Health(1));
        var changes = _world.ReadOnly.Changes();

        changes.Destroy(entity);
        changes.Destroy(entity);

        Assert.False(changes.IsAlive(entity));
        Assert.True(changes.IsAlive(other));
        changes.Apply();
        Assert.Equal(1, _world.Count<Health>());
    }

    [Fact]
    public void Handlers_run_once_every_change_is_made()
    {
        var watched = _world.Spawn(new Health(1));
        var seen = new List<int>();
        _world.OnAdded<Burning>(_ => seen.Add(_world.Count<Name>()));
        var changes = _world.ReadOnly.Changes();
        changes.Add(watched, new Burning(1));
        changes.Spawn(null, new Name("later"));
        changes.Apply();

        Assert.Equal([1], seen);
    }

    [Fact]
    public void Applying_twice_or_inside_a_query_throws()
    {
        _world.Spawn(new Health(1));
        var changes = _world.ReadOnly.Changes();
        var inside = Assert.Throws<InvalidOperationException>(() =>
        {
            foreach (var _ in _world.Query<Health>())
            {
                changes.Apply();
            }
        });
        Assert.Equal("Changes can't be applied inside a query. Apply them after it.", inside.Message);

        changes.Apply();
        Assert.Equal("These changes were applied already. Ask the world for new ones.", Assert.Throws<InvalidOperationException>(changes.Apply).Message);
    }

    [Fact]
    public void The_changes_say_what_they_are()
    {
        var hurt = _world.Spawn(new Health(5));
        var dying = _world.Spawn(new Burning(1));
        var changes = _world.ReadOnly.Changes();
        changes.Set(hurt, new Health(4));
        changes.Add(hurt, new Burning(2));
        changes.Destroy(dying);

        Assert.Equal(
            [$"Entity {hurt.Id}: Health {{ Left = 5 }} -> Health {{ Left = 4 }}", $"Entity {hurt.Id}: add Burning", $"Entity {dying.Id}: destroy"],
            changes.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries));
    }

    [Fact]
    public void Changes_allocate_nothing_once_they_have_run()
    {
        for (int i = 0; i < 50; i++)
        {
            _world.Spawn(new Health(i), new Burning(i));
        }

        _world.Spawn(new Health(7), new Burning(0), new Name("one"));
        Tick();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++)
        {
            Tick();
        }

        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.Equal(51 * 101 + 49 * 25, Total());
        Assert.Equal(7, Left(_world.Single<Name>()));
        Assert.Equal(51 * 101, _read);
    }

    private int Total()
    {
        int total = 0;
        foreach (var row in _world.Query<Burning>())
        {
            total += row.First.Seconds;
        }

        return total;
    }

    /// <summary>Sets one component of every entity, edits another, and reads and builds on both.</summary>
    private void Tick()
    {
        var changes = _world.ReadOnly.Changes();
        foreach (var row in _world.ReadOnly.Query<Health, Burning>())
        {
            changes.Set(row.Entity, new Burning(row.Second.Seconds + 1));
            _read += changes.Get<Burning>(row.Entity).Seconds - row.Second.Seconds;
        }

        changes.Each<Health, int>(1, Hurt);
        changes.Update<Health, int>(_world.Single<Name>(), -1, Hurt);
        changes.Apply();
    }

    private void EditAll(Changes changes)
    {
        foreach (var chunk in _world.ReadOnly.Chunks<Health>())
        {
            changes.Edit<Health>(chunk);
        }
    }
}
