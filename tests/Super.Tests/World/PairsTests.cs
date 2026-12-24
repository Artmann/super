using System.Numerics;
using Super.Testing;

namespace Super.Tests;

public class PairsTests
{
    private readonly World _world = new();

    private record struct Spot(int X);

    private record struct Door(int X);

    private record struct Cat;

    private record struct Mouse;

    private readonly record struct Within(int Reach) : IRelation<Spot, Spot>
    {
        public bool Holds(in Spot first, in Spot second) => Math.Abs(first.X - second.X) <= Reach;
    }

    private record struct Place(Vector3 At);

    private record struct Named(string Name);

    private readonly record struct Close(float Reach) : IRelation<Place, Place>
    {
        public bool Holds(in Place first, in Place second) => Vector3.Distance(first.At, second.At) < Reach;
    }

    /// <summary>The same as <see cref="Close"/>, with cells narrower than its reach, and every key named twice.</summary>
    private readonly record struct KeyedClose(float Reach) : IKeyedRelation<Place, Place>
    {
        public bool Holds(in Place first, in Place second) => new Close(Reach).Holds(first, second);

        public long KeyOf(in Place second) => Cells.Key(second.At, Reach * 0.7f);

        public void KeysFor(in Place first, List<long> keys)
        {
            Cells.Around(first.At, Reach, Reach * 0.7f, keys);
            Cells.Around(first.At, Reach, Reach * 0.7f, keys);
        }
    }

    private record struct Ghost(int House);

    private readonly record struct Haunts : IKeyedRelation<Named, Ghost>
    {
        public bool Holds(in Named first, in Ghost second) => first.Name.Length == second.House;

        public long KeyOf(in Ghost second) => second.House;

        public void KeysFor(in Named first, List<long> keys) => keys.Add(first.Name.Length);
    }

    private readonly record struct SameName : IKeyedRelation<Named, Named>
    {
        public bool Holds(in Named first, in Named second) => first.Name == second.Name;

        public long KeyOf(in Named second) => second.Name.Length;

        public void KeysFor(in Named first, List<long> keys) => keys.Add(first.Name.Length);
    }

    private readonly record struct AtDoor : IRelation<Spot, Door>
    {
        public bool Holds(in Spot first, in Door second) => first.X == second.X;
    }

    [Fact]
    public void Each_pair_comes_once_across_every_mix_of_components()
    {
        var one = _world.Spawn(new Spot(1));
        var two = _world.Spawn(new Spot(2));
        var cat = _world.Spawn(new Spot(3), new Cat());
        var mouse = _world.Spawn(new Spot(2), new Mouse());
        _world.Spawn(new Spot(50));

        // 1 and 3 are too far apart.
        Assert.Equal([(one, two), (one, mouse), (two, cat), (two, mouse), (cat, mouse)], Found(_world.Pairs(new Within(1))));
    }

    [Fact]
    public void Two_kinds_of_component_pair_every_first_with_every_second()
    {
        var spot = _world.Spawn(new Spot(4));
        var left = _world.Spawn(new Door(4));
        var right = _world.Spawn(new Door(4), new Cat());
        _world.Spawn(new Door(5));

        var found = new List<(Entity, Entity, int, int)>();
        foreach (var pair in _world.Pairs(new AtDoor()))
        {
            found.Add((pair.A, pair.B, pair.First.X, pair.Second.X));
        }

        Assert.Equal([(spot, left, 4, 4), (spot, right, 4, 4)], found);
    }

    [Fact]
    public void An_entity_is_never_paired_with_itself()
    {
        var both = _world.Spawn(new Spot(4), new Door(4));
        var other = _world.Spawn(new Spot(4), new Door(4));

        Assert.Equal([(both, other), (other, both)], Found(_world.Pairs(new AtDoor())));
    }

    [Fact]
    public void Between_keeps_to_the_kinds_it_names_in_that_order()
    {
        _world.Spawn(new Spot(1));
        var mouse = _world.Spawn(new Spot(1), new Mouse());
        var cat = _world.Spawn(new Spot(1), new Cat());
        var second = _world.Spawn(new Spot(1), new Cat());

        Assert.Equal([(cat, mouse), (second, mouse)], Found(_world.Pairs(new Within(0)).Between<Cat, Mouse>()));
        Assert.Equal([(cat, second)], Found(_world.Pairs(new Within(0)).Between<Cat, Cat>()));
    }

    [Fact]
    public void Destroying_waits_for_the_loop_to_end()
    {
        for (int i = 0; i < 3; i++)
        {
            _world.Spawn(new Spot(0));
        }

        int pairs = 0;
        foreach (var (a, b) in _world.Pairs(new Within(0)))
        {
            pairs++;
            _world.Destroy(a);
            Assert.True(_world.IsAlive(a) && _world.IsAlive(b));
        }

        Assert.Equal(3, pairs);
        Assert.Equal(1, _world.Count<Spot>());
        Assert.False(_world.IsQuerying);
    }

    [Fact]
    public void A_world_with_nobody_to_pair_gives_nothing()
    {
        Assert.Empty(Found(_world.Pairs(new Within(1))));
        _world.Spawn(new Spot(1));
        Assert.Empty(Found(_world.Pairs(new Within(1))));
        Assert.Empty(Found(_world.Pairs(new AtDoor())));
    }

    [Theory]
    [Seeds(10)]
    public void Keys_find_the_same_pairs_in_the_same_order(int seed)
    {
        // Round the origin, so cells on both sides of zero are in it, and in four mixes of components.
        var random = new GameRandom(seed).Stream("places");
        for (int i = 0; i < 200; i++)
        {
            var place = new Place(random.InsideSphere(6f));
            var entity = _world.Spawn(place);
            if (random.Bool())
            {
                _world.Add(entity, new Cat());
            }

            if (random.Bool())
            {
                _world.Add(entity, new Mouse());
            }
        }

        var all = Found(_world.Pairs(new Close(1.5f)));
        Assert.NotEmpty(all);
        Assert.Equal(all, Found(_world.Pairs(new KeyedClose(1.5f))));

        var hunts = Found(_world.Pairs(new Close(1.5f)).Between<Cat, Mouse>());
        Assert.NotEmpty(hunts);
        Assert.Equal(hunts, Found(_world.Pairs(new KeyedClose(1.5f)).Between<Cat, Mouse>()));
    }

    [Fact]
    public void Keys_need_not_be_about_space()
    {
        var first = _world.Spawn(new Named("Ada"));
        _world.Spawn(new Named("Bo"));
        _world.Spawn(new Named("Eve"));
        var last = _world.Spawn(new Named("Ada"));

        Assert.Equal([(first, last)], Found(_world.Pairs(new SameName())));
    }

    [Fact]
    public void A_keyed_loop_finds_nothing_until_there_is_a_second_entity()
    {
        // No other test uses Ghost, so this starts with a search that has never held anything.
        var named = _world.Spawn(new Named("Ada"));
        Assert.Empty(Found(_world.Pairs(new Haunts())));

        var ghost = _world.Spawn(new Ghost(3));
        Assert.Equal([(named, ghost)], Found(_world.Pairs(new Haunts())));
    }

    [Fact]
    public void Keyed_loops_can_nest_and_each_sees_its_own_entities()
    {
        _world.Spawn(new Named("Ada"));
        _world.Spawn(new Named("Ada"));
        var other = new World();
        other.Spawn(new Named("Bo"));
        other.Spawn(new Named("Bo"));
        other.Spawn(new Named("Bo"));

        var seen = new List<string>();
        foreach (var outer in _world.Pairs(new SameName()))
        {
            foreach (var inner in other.Pairs(new SameName()))
            {
                seen.Add(outer.First.Name + inner.Second.Name);
            }

            seen.Add(outer.Second.Name);
        }

        Assert.Equal(["AdaBo", "AdaBo", "AdaBo", "Ada"], seen);
    }

    [Fact]
    public void A_keyed_loop_allocates_nothing_once_it_has_run()
    {
        for (int i = 0; i < 50; i++)
        {
            _world.Spawn(new Place(new Vector3(i * 0.5f, 0f, 0f)));
        }

        IRelation<Place, Place> close = new KeyedClose(1f);
        int pairs = Count(close);

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++)
        {
            pairs = Count(close);
        }

        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.Equal(49, pairs);
    }

    private int Count(IRelation<Place, Place> relation)
    {
        int pairs = 0;
        foreach (var _ in _world.Pairs(relation))
        {
            pairs++;
        }

        return pairs;
    }

    private static List<(Entity, Entity)> Found<TFirst, TSecond>(Pairs<TFirst, TSecond> pairs)
        where TFirst : struct
        where TSecond : struct
    {
        var found = new List<(Entity, Entity)>();
        foreach (var (a, b) in pairs)
        {
            found.Add((a, b));
        }

        return found;
    }
}
