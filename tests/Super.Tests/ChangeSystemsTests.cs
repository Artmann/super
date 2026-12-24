using Microsoft.Extensions.DependencyInjection;
using Super.Testing;

namespace Super.Tests;

public class ChangeSystemsTests
{
    private record struct Health(int Left);

    private record struct Burning(int Seconds);

    private enum Mode
    {
        Day,
        Night,
    }

    /// <summary>What the one system does each tick, set by the test.</summary>
    private sealed class Script
    {
        public Action<ReadOnlyWorld, Changes> Do { get; set; } = (_, _) => { };

        public Effects? Effects { get; set; }

        public int Asked { get; set; }
    }

    private sealed class Scripted(Script script) : IChangeSystem
    {
        public Effects? Effects => script.Effects;

        public Changes Update(ReadOnlyWorld world, GameTime time)
        {
            script.Asked++;
            var changes = world.Changes();
            script.Do(world, changes);
            return changes;
        }
    }

    /// <summary>Runs after the scripted system, and writes straight to the world.</summary>
    private sealed class Doubling(World world) : ISystem
    {
        public void Update(GameTime time)
        {
            foreach (var row in world.Query<Health>())
            {
                row.First.Left = row.First.Left * 2 + 1;
            }
        }
    }

    private sealed class TakesTheWorld(World world) : IChangeSystem
    {
        public Changes Update(ReadOnlyWorld readOnly, GameTime time) => world.ReadOnly.Changes();
    }

    private sealed class Game(Systems systems, States<Mode> mode) : IGame
    {
        public Systems Systems { get; } = systems.Add<Scripted>();

        public States<Mode> Mode => mode;

        public void Update(GameTime time) => Systems.Update(time);
    }

    private static HeadlessRun<Game> Start(Action<ReadOnlyWorld, Changes> script, Effects? effects = null)
    {
        var run = HeadlessGame.Create<Game>(1, services => services.AddSingleton<Script>());
        run.Service<Script>().Do = script;
        run.Service<Script>().Effects = effects;
        return run;
    }

    private static void Halve(ReadOnlyWorld world, Changes changes)
    {
        foreach (var row in world.Query<Health>())
        {
            changes.Set(row.Entity, new Health(row.First.Left / 2));
        }
    }

    private static string Failure(HeadlessRun<Game> run) => Assert.Throws<InvalidOperationException>(() => run.Ticks(1)).Message;

    [Fact]
    public void Systems_apply_each_systems_changes_before_the_next_runs()
    {
        using var run = Start(Halve);
        run.Game.Systems.Add<Doubling>();
        var entity = run.World.Spawn(new Health(8));

        run.Ticks(1);

        // Halved to 4, then doubled and one more. The other way round would give 8.
        Assert.Equal(9, run.World.Get<Health>(entity).Left);
    }

    [Fact]
    public void A_system_that_returns_changes_cannot_be_run_as_one_that_does_not()
    {
        ISystem system = new Scripted(new Script());
        using var run = Start(Halve);

        var error = Assert.Throws<InvalidOperationException>(() => system.Update(run.Time));

        Assert.Equal("Scripted returns its changes. Run it with Systems, or apply them yourself.", error.Message);
    }

    [Fact]
    public void A_system_that_returns_changes_cannot_ask_for_the_world()
    {
        using var run = Start(Halve);

        var error = Assert.Throws<InvalidOperationException>(() => run.Game.Systems.Add<TakesTheWorld>());

        Assert.Equal("TakesTheWorld returns its changes, so it can't ask for the World. Its Update is given one to read.", error.Message);
    }

    [Fact]
    public void A_system_that_keeps_to_its_effects_runs()
    {
        var effects = new Effects().Sets<Health>().Spawns<Burning>().Adds<Burning>().Removes<Burning>().Destroys<Burning>().Goes<Mode>();
        Entity lit = default;
        Entity doused = default;
        Entity dying = default;
        using var run = Start(
            (world, changes) =>
            {
                Halve(world, changes);
                changes.Spawn(null, new Burning(1), new Health(3));
                changes.Add(lit, new Burning(2));
                changes.Remove<Burning>(doused);
                changes.Destroy(dying);
                changes.Destroy(changes.Spawn(null, new Health(1), new Burning(1)));
                changes.Go(Mode.Night);
            },
            effects);
        lit = run.World.Spawn(new Health(8));
        doused = run.World.Spawn(new Health(8), new Burning(5));
        dying = run.World.Spawn(new Burning(9));
        run.Service<Script>().Do += (_, _) => run.Service<Script>().Do = (_, _) => { };

        run.Ticks(1);

        Assert.Equal("sets Health; spawns Burning; adds Burning; removes Burning; destroys Burning; goes to Mode", effects.ToString());
        Assert.Equal(4, run.World.Get<Health>(lit).Left);
        Assert.True(run.World.Has<Burning>(lit));
        Assert.False(run.World.Has<Burning>(doused));
        Assert.False(run.World.IsAlive(dying));
        Assert.Equal(3, run.World.Count<Health>());
        Assert.Equal(Mode.Night, run.Game.Mode.Current);
    }

    public static TheoryData<string, string> Strays => new()
    {
        { "set", "sets Burning" },
        { "spawn", "spawns an entity with Burning" },
        { "add", "adds Burning" },
        { "remove", "removes Burning" },
        { "destroy", "destroys entity #, which has Health, Burning" },
        { "go", "goes to Mode.Night" },
    };

    [Theory]
    [MemberData(nameof(Strays))]
    public void A_system_that_does_more_than_its_effects_say_throws_and_changes_nothing(string stray, string expected)
    {
        Entity entity = default;
        using var run = Start(
            (_, changes) =>
            {
                changes.Set(entity, new Health(1));
                switch (stray)
                {
                    case "set": changes.Set(entity, new Burning(1)); break;
                    case "spawn": changes.Spawn(null, new Burning(1)); break;
                    case "add": changes.Add(entity, new Burning(1)); break;
                    case "remove": changes.Remove<Burning>(entity); break;
                    case "destroy": changes.Destroy(entity); break;
                    default: changes.Go(Mode.Night); break;
                }
            },
            new Effects().Sets<Health>().Spawns<Health>().Destroys<Mode>());
        entity = run.World.Spawn(new Health(8), new Burning(8));
        int alive = run.World.Count;

        string message = Failure(run);

        Assert.Equal($"Scripted {expected.Replace("#", $"{entity.Id}")}, which its effects leave out. It may only do this: sets Health; spawns Health; destroys Mode.", message);
        Assert.Equal(new Health(8), run.World.Get<Health>(entity));
        Assert.Equal(alive, run.World.Count);
        Assert.Equal(Mode.Day, run.Game.Mode.Current);
    }

    [Fact]
    public void Effects_with_nothing_in_them_allow_nothing()
    {
        using var run = Start(Halve, new Effects());
        run.World.Spawn(new Health(8));

        Assert.Equal("Scripted sets Health, which its effects leave out. It may only do this: nothing.", Failure(run));
    }

    [Fact]
    public void A_broken_rule_names_the_system_and_the_value_and_changes_nothing()
    {
        using var run = Start(Halve);
        run.Game.Systems.Always<Health>("health stays above 3", health => health.Left > 3);
        var healthy = run.World.Spawn(new Health(8));
        var weak = run.World.Spawn(new Health(6));

        Assert.Equal($"Scripted would make entity {weak.Id}'s Health {{ Left = 3 }}, which breaks the rule: health stays above 3.", Failure(run));
        Assert.Equal((8, 6), (run.World.Get<Health>(healthy).Left, run.World.Get<Health>(weak).Left));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_rule_covers_edited_spawned_and_added_values(bool spawn)
    {
        Entity bare = default;
        using var run = Start((_, changes) =>
        {
            changes.SetAll(new Burning(1));
            if (spawn)
            {
                changes.Spawn(null, new Health(0));
            }
            else
            {
                changes.Add(bare, new Health(0));
            }
        });
        run.Game.Systems.Always<Health>("nothing is born dead", health => health.Left > 0);
        bare = run.World.Spawn(new Burning(5));

        Assert.Equal("Scripted would give an entity the Health { Left = 0 }, which breaks the rule: nothing is born dead.", Failure(run));
        Assert.Equal(1, run.World.Count<Burning>());
        Assert.Equal(0, run.World.Count<Health>());

        run.Game.Systems.Always<Burning>("nothing burns", burning => burning.Seconds == 0);
        run.Service<Script>().Do = (_, changes) => changes.SetAll(new Burning(1));
        Assert.Equal($"Scripted would make entity {bare.Id}'s Burning {{ Seconds = 1 }}, which breaks the rule: nothing burns.", Failure(run));
    }

    [Fact]
    public void Strict_asks_twice_and_applies_once()
    {
        using var run = Start((world, changes) =>
        {
            Halve(world, changes);
            var parent = changes.Spawn(null, new Burning(1));
            changes.Spawn(null, new Burning(2), new Parent(parent));
            changes.Add(world.Single<Health>(), new Burning(3));
        });
        run.Game.Systems.Strict = true;
        var entity = run.World.Spawn(new Health(8));
        int asked = run.Service<Script>().Asked;

        run.Ticks(1);

        Assert.Equal(2, run.Service<Script>().Asked - asked);
        Assert.Equal(4, run.World.Get<Health>(entity).Left);
        Assert.Equal(3, run.World.Count<Burning>());
        Assert.Equal(3, run.World.Count);
    }

    public static TheoryData<string, string> HiddenState => new()
    {
        { "set", "First \"Entity #: Health { Left = 8 } -> Health { Left = 1 }\", then \"Entity #: Health { Left = 8 } -> Health { Left = 2 }\"." },
        { "edit", "First \"1 entities: Health #*\", then \"1 entities: Health #*\"." },
        { "spawn", "First \"New entity 0: spawn Burning { Seconds = 1 }\", then \"New entity 0: spawn Burning { Seconds = 2 }\"." },
        { "add", "First \"Entity #: add Burning { Seconds = 1 }\", then \"Entity #: add Burning { Seconds = 2 }\"." },
        { "less", "First \"Entity #: destroy\", then \"\"." },
    };

    [Theory]
    [MemberData(nameof(HiddenState))]
    public void Strict_catches_a_system_that_decides_from_something_outside_the_world(string how, string expected)
    {
        Entity entity = default;
        int calls = 0;
        using var run = Start((_, changes) =>
        {
            calls++;
            switch (how)
            {
                case "set": changes.Set(entity, new Health(calls)); break;
                case "edit": changes.SetAll(new Health(calls)); break;
                case "spawn": changes.Spawn(null, new Burning(calls)); break;
                case "add": changes.Add(entity, new Burning(calls)); break;
                default:
                    if (calls == 1)
                    {
                        changes.Destroy(entity);
                    }

                    break;
            }
        });
        run.Game.Systems.Strict = true;
        entity = run.World.Spawn(new Health(8));

        string message = Failure(run);

        const string start = "Scripted gave different changes when asked twice about the same world, so it decides from something outside the world. ";
        Assert.StartsWith(start, message);
        string[] parts = expected.Replace("Entity #", $"Entity {entity.Id}").Split('*');
        Assert.StartsWith(parts[0], message[start.Length..]);
        Assert.EndsWith(parts[^1], message);
        Assert.Equal(new Health(8), run.World.Get<Health>(entity));
        Assert.Equal(1, run.World.Count);
    }
}
