using System.Numerics;

namespace Super.Physics.Tests;

public class JumperTests
{
    private const float Tick = 1f / 60f;

    private readonly World _world = new();

    private Entity Place(Vector3 position, Vector3 size)
    {
        var entity = _world.Create();
        _world.Add(entity, Transform.At(position));
        _world.Add(entity, Collider.Box(size));
        return entity;
    }

    /// <summary>A hero standing on a floor whose top is at 0, after enough ticks to have landed.</summary>
    private Entity Hero(Physics physics, Jumper jumper, bool floor = true)
    {
        if (floor)
        {
            Place(new Vector3(0f, -0.5f, 0f), new Vector3(40f, 1f, 40f));
        }

        var hero = _world.Create();
        _world.Add(hero, Transform.At(new Vector3(0f, 0.05f, 0f)));
        _world.Add(hero, Collider.Capsule(1.8f, 0.4f));
        _world.Add(hero, new Character());
        _world.Add(hero, jumper);
        Walk(physics, hero, Vector3.Zero, jump: false, ticks: 20);
        return hero;
    }

    private CharacterMove Walk(Physics physics, Entity hero, Vector3 velocity, bool jump, int ticks)
    {
        CharacterMove move = default;
        for (int i = 0; i < ticks; i++)
        {
            physics.Step(Tick);
            move = physics.Characters.Walk(hero, velocity, jump, Tick);
        }

        return move;
    }

    /// <summary>Walks until the hero is back on the ground, and gives the highest it got.</summary>
    private float Peak(Physics physics, Entity hero, Func<int, bool> jump)
    {
        float peak = 0f;
        for (int tick = 0; tick < 120; tick++)
        {
            physics.Step(Tick);
            physics.Characters.Walk(hero, Vector3.Zero, jump(tick), Tick);
            peak = MathF.Max(peak, _world.Get<Transform>(hero).Position.Y);
        }

        return peak;
    }

    [Fact]
    public void A_jumper_falls_to_the_ground_and_stands_there()
    {
        using var physics = new Physics(_world);
        var hero = Hero(physics, new Jumper());

        var move = Walk(physics, hero, Vector3.Zero, jump: false, ticks: 1);

        Assert.True(move.Grounded);
        Assert.Equal(0f, _world.Get<Transform>(hero).Position.Y, 0.02f);
        Assert.Equal(0f, _world.Get<Jumper>(hero).Rise);
        Assert.Equal(0f, _world.Get<Jumper>(hero).AirTime);
    }

    [Fact]
    public void A_held_jump_rises_as_high_as_its_speed_and_gravity_give()
    {
        using var physics = new Physics(_world);
        var hero = Hero(physics, new Jumper(JumpSpeed: 6f, Gravity: 12f));

        float peak = Peak(physics, hero, _ => true);

        // Speed squared over twice the gravity: 36 / 24 is 1.5 m.
        Assert.Equal(1.5f, peak, 0.1f);
        Assert.True(Walk(physics, hero, Vector3.Zero, jump: true, ticks: 1).Grounded);
    }

    [Fact]
    public void Holding_the_button_after_landing_doesnt_jump_again()
    {
        using var physics = new Physics(_world);
        var hero = Hero(physics, new Jumper(JumpSpeed: 6f, Gravity: 12f));
        Peak(physics, hero, _ => true);

        float second = Peak(physics, hero, _ => true);

        Assert.Equal(0f, second, 0.02f);
    }

    [Fact]
    public void Letting_go_on_the_way_up_makes_a_lower_hop()
    {
        using var physics = new Physics(_world);
        var hero = Hero(physics, new Jumper(JumpSpeed: 6f, Gravity: 12f, ShortHop: 0.5f));

        // Held for six ticks, a tenth of a second: it has risen 0.54 m and still rises at 4.8 m/s. Letting go
        // halves that to 2.4 m/s, which is worth 0.24 m more.
        float peak = Peak(physics, hero, tick => tick < 6);

        Assert.Equal(0.78f, peak, 0.1f);
    }

    [Fact]
    public void A_jump_still_works_just_after_walking_off_an_edge_but_not_long_after()
    {
        using var physics = new Physics(_world);
        var hero = Hero(physics, new Jumper(JumpSpeed: 6f, Gravity: 12f, Forgiveness: 0.1f), floor: false);
        _world.Teleport(hero, Transform.At(new Vector3(0f, 10f, 0f)));
        _world.Get<Jumper>(hero) = new Jumper(JumpSpeed: 6f, Gravity: 12f, Forgiveness: 0.1f);

        // Three ticks in the air is 0.05 s, inside the 0.1 s it forgives.
        Walk(physics, hero, Vector3.Zero, jump: false, ticks: 3);
        Walk(physics, hero, Vector3.Zero, jump: true, ticks: 1);
        Assert.Equal(6f, _world.Get<Jumper>(hero).Rise, 0.01f);

        // Dropped again with no jump behind it, half a second in the air is too late.
        _world.Get<Jumper>(hero) = new Jumper(JumpSpeed: 6f, Gravity: 12f, Forgiveness: 0.1f);
        Walk(physics, hero, Vector3.Zero, jump: false, ticks: 30);
        Walk(physics, hero, Vector3.Zero, jump: true, ticks: 1);
        Assert.True(_world.Get<Jumper>(hero).Rise < 0f);
        Assert.Equal(31f / 60f, _world.Get<Jumper>(hero).AirTime, 0.001f);
    }

    [Fact]
    public void A_button_already_down_at_the_first_walk_doesnt_jump()
    {
        using var physics = new Physics(_world);
        var hero = Hero(physics, new Jumper(JumpSpeed: 6f, Gravity: 12f));
        _world.Get<Jumper>(hero) = new Jumper(JumpSpeed: 6f, Gravity: 12f);

        // Held from before the jumper ever walked: it stays on the ground.
        Walk(physics, hero, Vector3.Zero, jump: true, ticks: 5);
        Assert.Equal(0f, _world.Get<Jumper>(hero).Rise);

        // Let go and pressed again, it jumps.
        Walk(physics, hero, Vector3.Zero, jump: false, ticks: 1);
        Walk(physics, hero, Vector3.Zero, jump: true, ticks: 1);
        Assert.Equal(6f, _world.Get<Jumper>(hero).Rise, 0.01f);
    }

    [Fact]
    public void A_second_press_in_the_air_doesnt_jump_again()
    {
        using var physics = new Physics(_world);
        var hero = Hero(physics, new Jumper(JumpSpeed: 6f, Gravity: 12f, Forgiveness: 0.5f, ShortHop: 1f));

        // Pressed, let go, and pressed again three ticks on, well inside the half second it forgives.
        Walk(physics, hero, Vector3.Zero, jump: true, ticks: 1);
        Walk(physics, hero, Vector3.Zero, jump: false, ticks: 1);
        Walk(physics, hero, Vector3.Zero, jump: true, ticks: 1);

        // Still slowing from the first jump: 6 m/s less two ticks of gravity is 5.6 m/s.
        Assert.Equal(5.6f, _world.Get<Jumper>(hero).Rise, 0.01f);
    }

    [Fact]
    public void Rearm_in_the_air_allows_one_more_jump()
    {
        using var physics = new Physics(_world);
        // No short hop, so letting go doesn't cut the jump: 0.6 seconds in the air, 36 ticks.
        var hero = Hero(physics, new Jumper(JumpSpeed: 6f, Gravity: 20f, ShortHop: 1f));
        Walk(physics, hero, Vector3.Zero, jump: true, ticks: 1);
        Walk(physics, hero, Vector3.Zero, jump: false, ticks: 20);
        ref var jumper = ref _world.Get<Jumper>(hero);
        Assert.True(jumper.Jumped);
        Assert.False(jumper.CanJump);
        Assert.True(jumper.Rise < 0f);

        jumper.Rearm();
        Assert.True(_world.Get<Jumper>(hero).CanJump);
        Walk(physics, hero, Vector3.Zero, jump: true, ticks: 1);

        // It rises again at about its jump speed, less one tick of gravity and the walk's own rounding.
        Assert.Equal(6f, _world.Get<Jumper>(hero).Rise, 0.5f);
        Assert.True(_world.Get<Jumper>(hero).Jumped);

        // One more only: a third press does nothing.
        Walk(physics, hero, Vector3.Zero, jump: false, ticks: 20);
        float falling = _world.Get<Jumper>(hero).Rise;
        Walk(physics, hero, Vector3.Zero, jump: true, ticks: 1);
        Assert.True(_world.Get<Jumper>(hero).Rise < falling);
    }

    [Fact]
    public void A_rearm_that_was_not_used_is_gone_once_it_lands()
    {
        using var physics = new Physics(_world);
        var floor = Place(new Vector3(0f, -0.5f, 0f), new Vector3(40f, 1f, 40f));
        // No short hop, so letting go doesn't cut the jump: 0.6 seconds in the air, 36 ticks.
        var hero = Hero(physics, new Jumper(JumpSpeed: 6f, Gravity: 20f, ShortHop: 1f), floor: false);
        Walk(physics, hero, Vector3.Zero, jump: true, ticks: 1);
        _world.Get<Jumper>(hero).Rearm();
        Assert.True(Walk(physics, hero, Vector3.Zero, jump: false, ticks: 90).Grounded);

        // The floor goes, and half a second into the fall is long past what's forgiven.
        _world.Destroy(floor);
        Walk(physics, hero, Vector3.Zero, jump: false, ticks: 30);

        Assert.False(_world.Get<Jumper>(hero).Jumped);
        Assert.False(_world.Get<Jumper>(hero).CanJump);
    }

    [Fact]
    public void The_press_it_is_waiting_on_can_be_read()
    {
        using var physics = new Physics(_world);
        var hero = Hero(physics, new Jumper(Buffer: 0.5f), floor: false);
        Assert.Equal(float.PositiveInfinity, _world.Get<Jumper>(hero).PressedAgo);

        Walk(physics, hero, Vector3.Zero, jump: true, ticks: 3);

        // Pressed on the first of three ticks, so two ticks ago.
        Assert.Equal(2f * Tick, _world.Get<Jumper>(hero).PressedAgo, 0.0001f);
    }

    [Fact]
    public void A_press_just_before_landing_jumps_on_landing()
    {
        using var physics = new Physics(_world);
        var jumper = new Jumper(JumpSpeed: 6f, Gravity: 12f, Buffer: 0.1f);
        var hero = Hero(physics, jumper);
        Walk(physics, hero, Vector3.Zero, jump: true, ticks: 1);
        Walk(physics, hero, Vector3.Zero, jump: false, ticks: 1);

        // A few ticks short of the ground, well inside the tenth of a second.
        FallUntil(physics, hero, 0.15f);
        Walk(physics, hero, Vector3.Zero, jump: true, ticks: 1);
        Assert.True(_world.Get<Jumper>(hero).Rise < 0f, "It jumped again in the air.");
        bool jumped = false;
        for (int i = 0; i < 6 && !jumped; i++)
        {
            Walk(physics, hero, Vector3.Zero, jump: true, ticks: 1);
            jumped = _world.Get<Jumper>(hero).Rise > 5f;
        }

        Assert.True(jumped, "The press just before landing was lost.");
    }

    [Fact]
    public void A_press_long_before_landing_is_forgotten()
    {
        using var physics = new Physics(_world);
        var hero = Hero(physics, new Jumper(JumpSpeed: 6f, Gravity: 12f, Buffer: 0.1f));
        Walk(physics, hero, Vector3.Zero, jump: true, ticks: 30);
        Walk(physics, hero, Vector3.Zero, jump: false, ticks: 1);

        // Pressed at the top, half a second before landing, and let go.
        Walk(physics, hero, Vector3.Zero, jump: true, ticks: 1);
        Walk(physics, hero, Vector3.Zero, jump: false, ticks: 1);
        FallUntil(physics, hero, 0f);

        for (int i = 0; i < 30; i++)
        {
            Walk(physics, hero, Vector3.Zero, jump: false, ticks: 1);
            Assert.False(_world.Get<Jumper>(hero).Rise > 0f, "A press long before landing still jumped.");
        }
    }

    [Fact]
    public void A_buffered_tap_already_let_go_makes_a_short_hop()
    {
        using var physics = new Physics(_world);
        var hero = Hero(physics, new Jumper(JumpSpeed: 6f, Gravity: 12f, Buffer: 0.1f, ShortHop: 0.5f));
        Walk(physics, hero, Vector3.Zero, jump: true, ticks: 1);
        Walk(physics, hero, Vector3.Zero, jump: false, ticks: 1);

        // Tapped just before the feet touch, and let go again before they do.
        FallUntil(physics, hero, 0.1f);
        Walk(physics, hero, Vector3.Zero, jump: true, ticks: 1);
        float rise = 0f;
        for (int i = 0; i < 6 && rise <= 0f; i++)
        {
            Walk(physics, hero, Vector3.Zero, jump: false, ticks: 1);
            rise = _world.Get<Jumper>(hero).Rise;
        }

        // Half the 6 m/s, less a tick of gravity.
        Assert.Equal(2.8f, rise, 0.25f);
    }

    /// <summary>Walks without jumping until the hero is falling and its feet are this low, or it has landed.</summary>
    private void FallUntil(Physics physics, Entity hero, float height)
    {
        for (int i = 0; i < 240; i++)
        {
            var jumper = _world.Get<Jumper>(hero);
            if (jumper.Rise < 0f && _world.Get<Transform>(hero).Position.Y <= height)
                return;
            if (jumper.AirTime == 0f && i > 0)
                return;
            Walk(physics, hero, Vector3.Zero, jump: false, ticks: 1);
        }
    }

    [Fact]
    public void A_heavier_fall_lands_sooner_from_the_same_height()
    {
        using var physics = new Physics(_world);
        var hero = Hero(physics, new Jumper(JumpSpeed: 6f, Gravity: 12f, FallScale: 2f));

        int ticks = 0;
        bool left = false;
        float peak = 0f;
        for (; ticks < 120; ticks++)
        {
            Walk(physics, hero, Vector3.Zero, jump: true, ticks: 1);
            peak = MathF.Max(peak, _world.Get<Transform>(hero).Position.Y);
            left |= _world.Get<Jumper>(hero).AirTime > 0f;
            if (left && _world.Get<Jumper>(hero).AirTime == 0f)
                break;
        }

        // It rises as before, 1.5 m in half a second, but falls back in 0.35 s, not 0.5 s.
        Assert.Equal(1.5f, peak, 0.1f);
        Assert.InRange(ticks / 60f, 0.8f, 0.9f);
    }

    [Fact]
    public void A_jumper_rides_the_platform_it_stands_on()
    {
        using var physics = new Physics(_world);
        var lift = Place(new Vector3(0f, -0.5f, 0f), new Vector3(6f, 1f, 6f));
        var hero = Hero(physics, new Jumper(), floor: false);
        float from = _world.Get<Transform>(hero).Position.X;

        // The lift slides 0.05 m a tick, and the first tick is spent learning its speed.
        for (int i = 0; i < 31; i++)
        {
            _world.Get<Transform>(lift).Position += new Vector3(0.05f, 0f, 0f);
            Walk(physics, hero, Vector3.Zero, jump: false, ticks: 1);
        }

        Assert.Equal(1.5f, _world.Get<Transform>(hero).Position.X - from, 0.06f);
        Assert.Equal(0f, _world.Get<Jumper>(hero).Rise);
    }

    [Fact]
    public void Walking_an_entity_with_no_jumper_says_what_it_needs()
    {
        using var physics = new Physics(_world);
        var hero = _world.Create();
        _world.Add(hero, new Character());

        var error = Assert.Throws<InvalidOperationException>(() => physics.Characters.Walk(hero, Vector3.Zero, false, Tick));

        Assert.Equal($"Entity {hero.Id} can't Walk: it needs a Jumper. Use Move for a Character without one.", error.Message);
    }
}
