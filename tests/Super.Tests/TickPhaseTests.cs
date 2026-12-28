using Microsoft.Extensions.DependencyInjection;
using Super.Testing;

namespace Super.Tests;

public class TickPhaseTests
{
    private sealed class Log
    {
        public List<string> Heard { get; } = [];
    }

    private sealed class Listens(Log log, World world) : ITickHook
    {
        public void BeforeUpdate() => log.Heard.Add("before");

        public void AfterUpdate(TickPhase phase) => log.Heard.Add($"{phase} animators {(AnimatorsWent(world) ? "went" : "wait")}");

        // An entity's burst is stamped by the loop after the phases, which stands for everything that runs after them.
        private static bool AnimatorsWent(World world)
        {
            foreach (var row in world.Query<Burst>())
            {
                if (row.First.Started is not null)
                {
                    return true;
                }
            }

            return false;
        }
    }

    private sealed class OnlyBefore(Log log) : ITickHook
    {
        public void BeforeUpdate() => log.Heard.Add("old hook");
    }

    private sealed class Game(Log log, World world) : IGame
    {
        public void Load() => world.Spawn(Transform.At(default), new Burst(new ParticleEffect().Add(new ParticleEmitter(count: 1, lifetime: 1f))));

        public void Update(GameTime time) => log.Heard.Add("update");
    }

    private static HeadlessRun<Game> Run() => HeadlessGame.Create<Game>(1, services =>
    {
        services.AddSingleton<Log>();
        services.AddSingleton<ITickHook, Listens>();
        services.AddSingleton<ITickHook, OnlyBefore>();
    });

    [Fact]
    public void Hooks_hear_the_phases_in_order_after_Update_and_before_what_the_loop_runs_last()
    {
        using var run = Run();

        run.Ticks(1);

        Assert.Equal(
            ["before", "old hook", "update", "Movers animators wait", "Characters animators wait", "Rigs animators wait"],
            run.Service<Log>().Heard);
    }

    [Fact]
    public void Every_tick_hears_them_again()
    {
        using var run = Run();

        run.Ticks(3);

        Assert.Equal(3, run.Service<Log>().Heard.Count(heard => heard.StartsWith("Rigs", StringComparison.Ordinal)));
    }

    [Fact]
    public void ByHand_is_a_component_a_scene_file_can_hold()
    {
        using var stage = new SceneFiles.SceneStage(new MemoryContent
        {
            ["scenes/room.scene"] = """{ "entities": { "cart": { "tag": "cart", "transform": {}, "byHand": {} }, "crate": { "tag": "crate", "transform": {} } } }""",
        });
        stage.Open("room");

        Assert.True(stage.World.Has<ByHand>(stage["cart"]));
        Assert.False(stage.World.Has<ByHand>(stage["crate"]));
    }
}
