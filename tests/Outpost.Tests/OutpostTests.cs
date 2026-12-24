using System.Numerics;
using OutpostExample;
using Super;
using Super.Testing;
using Shot = OutpostExample.Shot;

namespace Outpost.Tests;

public class OutpostTests
{
    /// <summary>A game on its title screen.</summary>
    private static HeadlessRun<OutpostGame> Open(int seed = 1) => HeadlessGame.Create<OutpostGame>(seed, services => services.AddOutpost());

    /// <summary>A game past the title screen, playing.</summary>
    private static HeadlessRun<OutpostGame> Start(int seed = 1)
    {
        var run = Open(seed);

        // Every system is asked twice a tick, so one that decides from anything but the world fails the test.
        run.Service<Systems>().Strict = true;
        run.States<Screen>().Set(Screen.Playing);
        run.Ticks(1);
        return run;
    }

    /// <summary>Holds the waves back, so a test has the road to itself.</summary>
    private static void QuietRoad(HeadlessRun<OutpostGame> run) => run.World.Only<Wave>().Wait = float.MaxValue;

    /// <summary>Makes the changes a test asks for at once.</summary>
    private static T Now<T>(HeadlessRun<OutpostGame> run, Func<Changes, T> change)
    {
        var changes = run.World.ReadOnly.Changes();
        var result = change(changes);
        changes.Apply();
        return result;
    }

    private static Entity Spawn(HeadlessRun<OutpostGame> run, EnemyKind kind) =>
        Now(run, changes => run.Service<Enemies>().Spawn(run.World.ReadOnly, changes, kind));

    private static bool TryBuild(HeadlessRun<OutpostGame> run, int x, int z) =>
        Now(run, changes => run.Service<Building>().TryBuild(run.World.ReadOnly, changes, x, z));

    private static void Fire(HeadlessRun<OutpostGame> run, Vector3 from, Entity target)
    {
        var changes = run.World.ReadOnly.Changes();
        run.Service<Shots>().Fire(changes, from, target);
        changes.Apply();
    }

    private static void Hit(HeadlessRun<OutpostGame> run, Entity target, int damage)
    {
        var changes = run.World.ReadOnly.Changes();
        Enemies.Hit(run.World.ReadOnly, changes, target, damage);
        changes.Apply();
    }

    /// <summary>Takes every enemy off the road, as if the towers had got them all.</summary>
    private static void Clear(World world)
    {
        // Destroying inside a query is fine: the world waits until the loop ends.
        foreach (var row in world.Query<Enemy>())
        {
            world.Destroy(row.Entity);
        }
    }

    [Fact]
    public void The_middle_tile_sits_at_the_origin()
    {
        var field = new Field();

        Assert.Equal(Vector3.Zero, field.Center(7, 4));
        Assert.Equal(new Vector3(-14, 0, -8), field.Center(0, 0));
    }

    [Fact]
    public void A_point_finds_its_tile()
    {
        var field = new Field();

        Assert.Equal<(int, int)?>((7, 4), field.TileAt(new Vector3(0.9f, 0, -0.9f)));
        Assert.Equal<(int, int)?>((0, 8), field.TileAt(new Vector3(-14.9f, 0, 8.9f)));
        Assert.Null(field.TileAt(new Vector3(-15.1f, 0, 0)));
        Assert.Null(field.TileAt(new Vector3(0, 0, 9.1f)));
    }

    [Fact]
    public void The_road_runs_from_the_left_edge_to_the_base()
    {
        var field = new Field();

        Assert.True(field.IsRoad(0, 1));
        Assert.True(field.IsRoad(4, 3));
        Assert.True(field.IsRoad(7, 6));
        Assert.True(field.IsRoad(10, 4));
        Assert.True(field.IsRoad(14, 2));
        Assert.False(field.IsRoad(7, 4));
        Assert.False(field.IsRoad(3, 2));

        var end = field.Road.PointAtDistance(field.Road.Length);
        Assert.Equal(field.Center(14, 2).X, end.X, 0.01f);
        Assert.Equal(field.Center(14, 2).Y, end.Y, 0.01f);
        Assert.Equal(field.Center(14, 2).Z, end.Z, 0.01f);
    }

    [Fact]
    public void Enemies_stay_on_the_road_round_the_corners()
    {
        var field = new Field();

        // An enemy walks up to 0.3 metres to the side, and its body is about 0.2 wide on top of that.
        for (float distance = 0f; distance <= field.Road.Length; distance += 0.1f)
        {
            var pose = field.Road.FrameAtDistance(distance);
            foreach (float side in new[] { -0.5f, 0f, 0.5f })
            {
                var point = pose.Position + pose.Right * side;
                var tile = field.TileAt(point);
                Assert.True(tile is { } t && field.IsRoad(t.X, t.Z), $"At {distance:0.0} m, {side} m to the side, {point} is off the road.");
            }
        }
    }

    [Fact]
    public void The_road_is_46_metres_long()
    {
        var field = new Field();

        // 8 + 10 + 12 + 8 + 8 metres between the corners, a little less where the curve cuts them.
        Assert.InRange(field.Road.Length, 44f, 48f);
    }

    [Fact]
    public void A_walker_reaching_the_base_costs_a_life()
    {
        using var run = Start();
        QuietRoad(run);

        Spawn(run, EnemyKind.Walker);
        // The road is about 46 metres and a walker does 2 metres a second, so 25 seconds is plenty.
        run.Ticks(30 * 25);

        Assert.Equal(9, run.World.Only<Player>().Lives);
        Assert.Equal(0, run.World.Count<Enemy>());
    }

    [Fact]
    public void A_runner_gets_there_first()
    {
        using var run = Start();
        QuietRoad(run);

        var walker = Spawn(run, EnemyKind.Walker);
        var runner = Spawn(run, EnemyKind.Runner);
        run.Ticks(30 * 13);

        Assert.False(run.World.IsAlive(runner));
        Assert.True(run.World.IsAlive(walker));
    }

    [Fact]
    public void Hitting_to_zero_pays_the_reward()
    {
        using var run = Start();
        QuietRoad(run);

        var walker = Spawn(run, EnemyKind.Walker);
        Hit(run, walker, 1);
        Hit(run, walker, 1);
        Assert.Equal(100, run.World.Only<Player>().Gold);
        Hit(run, walker, 1);

        Assert.Equal(110, run.World.Only<Player>().Gold);
        Assert.Equal(1, run.World.Only<Player>().Killed);
        Assert.Equal(0, run.World.Count<Enemy>());
    }

    [Fact]
    public void A_kill_pays_its_reward_and_leaves_the_lives_alone() =>
        Assert.Equal(new Player(Gold: 30, Lives: 3, Killed: 2), Player.Kill(new Player(Gold: 5, Lives: 3, Killed: 1), EnemyKind.Brute));

    [Fact]
    public void Walking_needs_no_world() =>
        Assert.Equal(4.2f, new Enemy(EnemyKind.Walker, 3, Distance: 4f, Offset: 0f).Walk(0.1f).Distance, 0.001f);

    [Fact]
    public void A_shot_flies_a_step_or_lands()
    {
        var shot = Transform.At(Vector3.Zero);

        Assert.Equal(new Vector3(2f, 0f, 0f), Shots.Fly(shot, new Vector3(5f, 0f, 0f), step: 2f)?.Position);
        Assert.Null(Shots.Fly(shot, new Vector3(0f, 0f, 1f), step: 2f));
    }

    [Fact]
    public void The_waves_can_be_asked_about_with_no_world()
    {
        var waves = new Waves(null!);

        // The first wave is five walkers. The next begins with the enemy after its last.
        Assert.Equal((new Wave(1, 0, 1f), null), waves.Next(new Wave(1, 0, Wait: 3f), seconds: 2f));
        Assert.Equal((new Wave(1, 4, 0.8f), EnemyKind.Walker), waves.Next(new Wave(1, 3, Wait: 1f), seconds: 2f));
        Assert.Equal((new Wave(1, 5, 5f), EnemyKind.Walker), waves.Next(new Wave(1, 4, Wait: 1f), seconds: 2f));
        Assert.Equal((new Wave(2, 1, 0.8f), EnemyKind.Walker), waves.Next(new Wave(1, 5, Wait: 1f), seconds: 2f));
    }

    [Fact]
    public void A_tower_aims_at_the_enemy_in_range_nearest_the_base()
    {
        using var run = Start();
        QuietRoad(run);
        TryBuild(run, 3, 2);
        var behind = Spawn(run, EnemyKind.Walker);
        var ahead = Spawn(run, EnemyKind.Walker);
        var far = Spawn(run, EnemyKind.Walker);
        run.World.Get<Enemy>(behind).Distance = 7f;
        run.World.Get<Enemy>(ahead).Distance = 9f;
        run.World.Get<Enemy>(far).Distance = 30f;
        run.World.Only<Tower>().Reload = 1f;

        run.Ticks(1);

        // The one 30 metres along is nearer the base, but out of range. Reloading, the tower aims without shooting.
        Assert.Equal(ahead, run.World.Only<Aim>().Enemy);
        Assert.Equal(0, run.World.Count<Shot>());
    }

    [Fact]
    public void Each_system_says_what_it_may_change()
    {
        using var run = Start();

        Assert.Equal("sets Player; spawns Tower, Model", run.Service<Building>().Effects.ToString());
        Assert.Equal("sets Wave, Dice; spawns Enemy", run.Service<Waves>().Effects.ToString());
        Assert.Equal("sets Enemy, Transform, Player; destroys Enemy", run.Service<Enemies>().Effects.ToString());
        Assert.Equal("sets Tower, Aim; spawns Shot", run.Service<Towers>().Effects.ToString());
        Assert.Equal("sets Transform, Enemy, Player; destroys Shot, Enemy", run.Service<Shots>().Effects.ToString());
    }

    [Fact]
    public void The_same_world_always_spawns_the_same_enemy()
    {
        using var run = Start();
        var dice = run.World.Only<Dice>();
        var first = run.World.Get<Enemy>(Spawn(run, EnemyKind.Walker));
        var second = run.World.Get<Enemy>(Spawn(run, EnemyKind.Walker));
        Assert.NotEqual(first.Offset, second.Offset);

        run.World.Only<Dice>() = dice;

        Assert.Equal(first, run.World.Get<Enemy>(Spawn(run, EnemyKind.Walker)));
    }

    [Fact]
    public void A_system_says_what_it_will_do_before_it_happens()
    {
        using var run = Start();
        QuietRoad(run);
        TryBuild(run, 3, 2);
        Spawn(run, EnemyKind.Walker);
        run.World.Only<Enemy>().Distance = 8f;
        run.Service<Enemies>().Update(run.World.ReadOnly, run.Time).Apply();

        var changes = run.Service<Towers>().Update(run.World.ReadOnly, run.Time);

        Assert.Contains(": spawn", changes.ToString());
        Assert.Equal(0, run.World.Count<Shot>());
        changes.Apply();
        Assert.Equal(1, run.World.Count<Shot>());
    }

    [Fact]
    public void Clicking_grass_builds_a_tower()
    {
        using var run = Start();
        run.Ticks(1);

        // The camera looks at the middle tile, so the middle of the screen is on it.
        run.Input.Click(MouseButton.Left, at: run.ScreenSize / 2);
        run.Ticks(1);

        var tower = run.World.Only<Tower>();
        Assert.Equal((7, 4), (tower.X, tower.Z));
        Assert.Equal(50, run.World.Only<Player>().Gold);
    }

    [Fact]
    public void Building_needs_grass_and_gold()
    {
        using var run = Start();

        Assert.False(TryBuild(run, 4, 3));
        Assert.True(TryBuild(run, 7, 4));
        Assert.False(TryBuild(run, 7, 4));
        Assert.False(TryBuild(run, -1, 0));
        Assert.True(TryBuild(run, 3, 2));
        Assert.False(TryBuild(run, 8, 4));

        Assert.Equal(0, run.World.Only<Player>().Gold);
        Assert.Equal(2, run.World.Count<Tower>());
    }

    [Fact]
    public void A_tower_by_the_road_kills_enemies()
    {
        using var run = Start();
        QuietRoad(run);

        TryBuild(run, 3, 2);
        for (int i = 0; i < 3; i++)
        {
            Spawn(run, EnemyKind.Walker);
            run.Ticks(30);
        }

        run.Ticks(30 * 30);

        Assert.Equal(3, run.World.Only<Player>().Killed);
        Assert.Equal(10, run.World.Only<Player>().Lives);
    }

    [Fact]
    public void Hitting_a_dead_enemy_again_pays_nothing()
    {
        using var run = Start();
        QuietRoad(run);

        var walker = Spawn(run, EnemyKind.Walker);
        Hit(run, walker, 3);
        Hit(run, walker, 1);

        Assert.Equal(110, run.World.Only<Player>().Gold);
        Assert.Equal(1, run.World.Only<Player>().Killed);
    }

    [Fact]
    public void A_shot_whose_target_died_vanishes()
    {
        using var run = Start();
        QuietRoad(run);

        var walker = Spawn(run, EnemyKind.Walker);
        Hit(run, walker, 1);
        Hit(run, walker, 1);
        // The near shot lands in a few ticks. The far one would take most of a second.
        var at = run.World.Get<Transform>(walker).Position;
        Fire(run, at + new Vector3(1, 0, 0), walker);
        Fire(run, at + new Vector3(10, 0, 0), walker);
        run.Ticks(5);

        Assert.Equal(1, run.World.Only<Player>().Killed);
        Assert.Equal(0, run.World.Count<Shot>());
    }

    [Fact]
    public void Two_shots_landing_together_pay_one_reward()
    {
        using var run = Start();
        QuietRoad(run);

        var runner = Spawn(run, EnemyKind.Runner);
        Hit(run, runner, 1);
        // Both land on the next tick, while the runner is still in the world until the shots are done.
        var at = run.World.Get<Transform>(runner).Position;
        Fire(run, at, runner);
        Fire(run, at, runner);
        run.Ticks(1);

        Assert.Equal(1, run.World.Only<Player>().Killed);
        Assert.Equal(106, run.World.Only<Player>().Gold);
        Assert.False(run.World.IsAlive(runner));
    }

    [Fact]
    public void A_tower_ignores_enemies_out_of_range()
    {
        using var run = Start();
        QuietRoad(run);

        // The middle tile is about 15 metres from where the road starts.
        TryBuild(run, 7, 4);
        Spawn(run, EnemyKind.Walker);
        run.Ticks(1);

        Assert.Equal(0, run.World.Count<Shot>());
    }

    [Fact]
    public void Every_tile_is_drawn()
    {
        using var run = Start();

        run.Ticks(1);

        Assert.Equal(15 * 9, run.Drawn.Count(draw => draw.Model == run.Service<Look>().Tile));
    }

    [Fact]
    public void Wave_makeup_follows_the_table()
    {
        Assert.Equal(Enumerable.Repeat(EnemyKind.Walker, 5), Waves.Makeup(1));

        var fifth = Waves.Makeup(5);
        Assert.Equal(9, fifth.Count(kind => kind == EnemyKind.Walker));
        Assert.Equal(3, fifth.Count(kind => kind == EnemyKind.Runner));
        Assert.Equal(1, fifth.Count(kind => kind == EnemyKind.Brute));

        var tenth = Waves.Makeup(10);
        Assert.Equal(14, tenth.Count(kind => kind == EnemyKind.Walker));
        Assert.Equal(8, tenth.Count(kind => kind == EnemyKind.Runner));
        Assert.Equal(3, tenth.Count(kind => kind == EnemyKind.Brute));
    }

    [Fact]
    public void A_wave_with_no_towers_costs_lives()
    {
        using var run = Start();

        // 3 seconds before the first walker, and about 23 seconds for it to walk the road.
        run.Ticks(30 * 40);

        Assert.True(run.World.Only<Player>().Lives < 10, $"Lives are still {run.World.Only<Player>().Lives}.");
    }

    [Fact]
    public void The_hud_shows_gold_lives_and_wave()
    {
        using var run = Start();

        run.Ticks(1);

        var shown = run.ShownText.Select(text => text.Text).ToList();
        Assert.Contains("Gold 100", shown);
        Assert.Contains("Lives 10", shown);
        Assert.Contains("Wave 1/10", shown);
    }

    [Fact]
    public void A_hit_enemy_shows_a_health_bar_over_its_head()
    {
        using var run = Start();
        QuietRoad(run);
        var brute = Spawn(run, EnemyKind.Brute);
        run.Ticks(30);

        // Each bar has its enemy as its id, so it stays with that enemy when another one dies.
        var unhurt = Assert.Throws<InvalidOperationException>(() => run.FrameOf(brute));
        Assert.StartsWith($"No view on screen has the id '{brute}'", unhurt.Message);

        Hit(run, brute, 4);
        run.Ticks(1);

        // Its bottom middle sits on the spot over the brute's head, as the camera sees it.
        var head = run.World.Get<Transform>(brute).Position + new Vector3(0f, 0.65f + 0.25f, 0f);
        var spot = run.Game.Camera.Pixel(head, run.ScreenSize)!.Value / run.UiScale;
        var bar = run.FrameOf(brute);
        Assert.Equal(spot.X, bar.X + bar.Width / 2f, 0.5f);
        Assert.Equal(spot.Y, bar.Y + bar.Height, 0.5f);
    }

    [Fact]
    public void A_click_on_the_hud_builds_nothing()
    {
        using var run = Start();
        // At the usual size the panel sits over the sky. Blown up, as a player might set it, it covers grass.
        run.UiScale = 5f;
        run.Ticks(1);

        var hud = run.FrameOf("hud");
        var middle = new Vector2(hud.X + hud.Width / 2, hud.Y + hud.Height / 2) * run.UiScale;
        var ground = run.Game.Camera.Ray(middle, run.ScreenSize).Ground();
        Assert.True(ground is { } spot && new Field().TileAt(spot) is { } tile && !new Field().IsRoad(tile.X, tile.Z), "The panel should cover grass.");

        run.Input.Click(MouseButton.Left, at: middle);
        run.Ticks(1);

        Assert.Equal(0, run.World.Count<Tower>());
        Assert.Equal(100, run.World.Only<Player>().Gold);
    }

    [Fact]
    public void The_game_opens_on_the_title()
    {
        using var run = Open();

        run.Ticks(1);
        Assert.Equal(Screen.Title, run.States<Screen>().Current);
        Assert.Contains(run.ShownText, text => text.Text == "Outpost");

        run.Ticks(30 * 10);
        Assert.Equal(0, run.World.Count<Enemy>());
    }

    [Fact]
    public void Starting_with_a_click_builds_nothing()
    {
        using var run = Open();
        run.Ticks(1);

        // The middle of the screen is grass, so a click there while playing would build.
        run.Input.Click(MouseButton.Left, at: run.ScreenSize / 2);
        run.Ticks(1);

        Assert.Equal(Screen.Playing, run.States<Screen>().Current);
        Assert.Equal(0, run.World.Count<Tower>());
    }

    [Fact]
    public void Losing_every_life_ends_the_game()
    {
        using var run = Start();

        run.World.Only<Player>().Lives = 1;
        run.Ticks(30 * 40);

        Assert.Equal(Screen.Lost, run.States<Screen>().Current);
        Assert.Contains(run.ShownText, text => text.Text == "The outpost fell");
    }

    [Fact]
    public void Restarting_mid_wave_starts_clean()
    {
        using var run = Start();
        Assert.True(TryBuild(run, 3, 2));
        run.Ticks(30 * 20);
        Assert.NotEqual(0, run.World.Count<Enemy>());
        Assert.NotEqual(0, run.World.Count<Shot>());

        run.World.Only<Player>().Lives = 0;
        run.Ticks(1);
        Assert.Equal(Screen.Lost, run.States<Screen>().Current);

        run.Input.Press(Control.Restart);
        run.Ticks(1);

        Assert.Equal(Screen.Playing, run.States<Screen>().Current);
        Assert.Equal(Player.Start, run.World.Only<Player>());
        Assert.Equal(0, run.World.Count<Tower>());
        Assert.Equal(0, run.World.Count<Enemy>());
        Assert.Equal(0, run.World.Count<Shot>());
        Assert.Equal(1, run.World.Only<Wave>().Number);
    }

    [Fact]
    public void Winning_needs_every_enemy_gone()
    {
        using var run = Start();
        var waves = run.Service<Waves>();
        waves.Gap = 1f / 30f;
        waves.Pause = 1f / 30f;

        for (int tick = 0; tick < 30 * 60 && !run.World.Only<Wave>().AllSent; tick++)
        {
            run.Ticks(1);
        }

        Assert.True(run.World.Only<Wave>().AllSent);
        Assert.NotEqual(0, run.World.Count<Enemy>());
        run.Ticks(1);
        Assert.Equal(Screen.Playing, run.States<Screen>().Current);

        Clear(run.World);
        run.Ticks(1);

        Assert.Equal(Screen.Won, run.States<Screen>().Current);
        Assert.Contains(run.ShownText, text => text.Text == "You held the outpost!");
    }

    [Fact]
    public void Winning_needs_the_last_wave_fully_spawned()
    {
        using var run = Start();
        var waves = run.Service<Waves>();
        waves.Gap = 1f / 30f;
        waves.Pause = 1f / 30f;

        for (int tick = 0; tick < 30 * 60 && run.World.Only<Wave>().Number < Waves.Count; tick++)
        {
            run.Ticks(1);
        }

        // The last wave has begun, but most of it is still waiting to come out.
        Assert.Equal(Waves.Count, run.World.Only<Wave>().Number);
        Assert.False(run.World.Only<Wave>().AllSent);

        Clear(run.World);
        run.Ticks(1);

        Assert.Equal(Screen.Playing, run.States<Screen>().Current);
    }

    [Theory, Seeds(10)]
    public void Gold_never_goes_negative(int seed)
    {
        using var run = Start(seed);
        run.Invariant("gold never goes below zero", _ => run.World.Only<Player>().Gold >= 0);

        // Click somewhere new on the field every second, far more often than the player can pay.
        for (int second = 0; second < 120; second++)
        {
            var spot = new Vector2(250 + second % 9 * 100, 250 + second / 9 % 4 * 100);
            run.Input.Click(MouseButton.Left, at: spot);
            run.Ticks(30);
        }

        Assert.NotEqual(0, run.World.Count<Tower>());
    }
}
