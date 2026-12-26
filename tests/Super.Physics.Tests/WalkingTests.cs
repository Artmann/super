using System.Numerics;
using Microsoft.Extensions.DependencyInjection;
using Super.Testing;

namespace Super.Physics.Tests;

public class WalkingTests
{
    /// <summary>A game that does only what a test tells it to each tick.</summary>
    private sealed class Scripted : IGame
    {
        public Action<GameTime>? Each { get; set; }

        public void Load()
        {
        }

        public void Update(GameTime time) => Each?.Invoke(time);
    }

    private static HeadlessRun<Scripted> Start() => HeadlessGame.Create<Scripted>(1, services => services.AddSuperPhysics());

    private static Entity Floor(HeadlessRun<Scripted> run) =>
        run.World.Spawn(Transform.At(new Vector3(0f, -0.5f, 0f)), Collider.Box(new Vector3(40f, 1f, 40f)));

    /// <summary>A hero that has had a third of a second to land on the floor.</summary>
    private static Entity Hero(HeadlessRun<Scripted> run)
    {
        var hero = run.World.Spawn(Transform.At(new Vector3(0f, 0.05f, 0f)), Collider.Capsule(1.8f, 0.4f), new Character(), new Jumper(), new Walking());
        run.Ticks(10);
        return hero;
    }

    private static Vector3 Position(HeadlessRun<Scripted> run, Entity entity) => run.World.Get<Transform>(entity).Position;

    private static void Play(HeadlessRun<Scripted> run, float seconds) => run.Ticks((long)MathF.Round(seconds * run.Time.TicksPerSecond));

    [Fact]
    public void A_walking_entity_moves_by_its_velocity_each_tick_with_no_call()
    {
        using var run = Start();
        Floor(run);
        var hero = Hero(run);
        run.World.Get<Walking>(hero).Velocity = new Vector3(2f, 0f, 0f);

        Play(run, 1f);

        Assert.Equal(2f, Position(run, hero).X, 0.05f);
        Assert.Equal(0f, Position(run, hero).Z, 0.01f);
    }

    [Fact]
    public void Holding_jump_takes_it_off_the_ground_and_Last_says_so()
    {
        using var run = Start();
        Floor(run);
        var hero = Hero(run);
        float standing = Position(run, hero).Y;
        run.World.Get<Walking>(hero).Jump = true;

        Play(run, 0.2f);

        Assert.True(Position(run, hero).Y > standing + 0.3f, $"It only rose to {Position(run, hero).Y} from {standing}.");
        Assert.False(run.World.Get<Walking>(hero).Last.Grounded);
    }

    [Fact]
    public void Last_says_it_stands_on_the_floor()
    {
        using var run = Start();
        var floor = Floor(run);
        var hero = Hero(run);

        var last = run.World.Get<Walking>(hero).Last;

        Assert.True(last.Grounded);
        Assert.Equal(floor, last.Ground);
    }

    [Fact]
    public void A_hand_call_to_Walk_wins()
    {
        using var run = Start();
        Floor(run);
        var hero = Hero(run);
        run.World.Get<Walking>(hero).Velocity = new Vector3(2f, 0f, 0f);
        var physics = run.Service<Physics>();
        run.Game.Each = time => physics.Characters.Walk(hero, new Vector3(-2f, 0f, 0f), jump: false, time.DeltaSeconds);

        Play(run, 1f);

        // Walked both ways it would have stayed where it was.
        Assert.Equal(-2f, Position(run, hero).X, 0.05f);

        // Once the game stops, what the component says takes over again.
        run.Game.Each = null;
        Play(run, 1f);
        Assert.Equal(0f, Position(run, hero).X, 0.05f);
    }

    [Fact]
    public void ByHand_leaves_it_to_the_game()
    {
        using var run = Start();
        Floor(run);
        var hero = Hero(run);
        run.World.Get<Walking>(hero).Velocity = new Vector3(2f, 0f, 0f);
        run.World.Add(hero, new ByHand());

        Play(run, 1f);

        Assert.Equal(0f, Position(run, hero).X, 0.001f);
    }

    [Fact]
    public void It_holds_at_scale_zero()
    {
        using var run = Start();
        Floor(run);
        var hero = Hero(run);
        run.World.Get<Walking>(hero).Velocity = new Vector3(2f, 0f, 0f);
        run.Time.Scale = 0f;

        Play(run, 1f);

        Assert.Equal(0f, Position(run, hero).X, 0.001f);
    }

    [Fact]
    public void A_walking_character_with_no_jumper_says_what_it_needs()
    {
        using var run = Start();
        Floor(run);
        run.World.Spawn(Transform.At(new Vector3(0f, 0.05f, 0f)), Collider.Capsule(1.8f, 0.4f), new Character(), new Walking());

        var error = Assert.Throws<InvalidOperationException>(() => run.Ticks(1));

        Assert.Contains("it needs a Jumper", error.Message);
    }
}
