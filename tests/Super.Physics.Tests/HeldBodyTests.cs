using System.Numerics;

namespace Super.Physics.Tests;

/// <summary>Dynamic bodies that a program on the game's link has hold of.</summary>
public sealed class HeldBodyTests : IDisposable
{
    private const float Tick = 1f / 60f;

    private readonly World _world = new();
    private readonly Physics _physics;

    public HeldBodyTests() => _physics = new Physics(_world);

    public void Dispose() => _physics.Dispose();

    private Entity Place(Vector3 position, Collider collider, Body? body = null) =>
        _world.Spawn(Transform.At(position), collider, body ?? Body.Dynamic(drag: 0f, angularDrag: 0f));

    private Vector3 At(Entity entity) => _world.Get<Transform>(entity).Position;

    private void Run(int ticks)
    {
        for (int i = 0; i < ticks; i++)
        {
            _physics.Step(Tick);
        }
    }

    [Fact]
    public void Stays_in_the_air_where_it_is_put_and_falls_from_rest_once_let_go()
    {
        var ball = Place(new Vector3(0f, 50f, 0f), Collider.Ball(0.5f));
        _physics.Bodies.SetVelocity(ball, new Vector3(8f, 0f, 0f));
        _physics.Bodies.SetAngularVelocity(ball, new Vector3(0f, 5f, 0f));
        Run(10);

        _world.Add(ball, new Held());
        _world.Get<Transform>(ball).Position = new Vector3(3f, 20f, 0f);
        Run(60);
        Assert.Equal(new Vector3(3f, 20f, 0f), At(ball));

        _world.Add(ball, new Held(LetGo: true));
        Run(60);

        // Half of g times t squared: 4.905 m in one second, give or take the steps, and nothing sideways.
        Assert.Equal(20f - 4.905f, At(ball).Y, 0.15f);
        Assert.Equal((3f, 0f), (At(ball).X, At(ball).Z));
        Assert.Equal(Vector3.Zero, _physics.Bodies.AngularVelocity(ball));
        Assert.False(_world.Has<Held>(ball));
    }

    [Fact]
    public void Flies_off_with_the_speed_and_spin_it_is_let_go_with()
    {
        _physics.Gravity = Vector3.Zero;
        var ball = Place(Vector3.Zero, Collider.Ball(0.5f));
        _world.Add(ball, new Held());
        Run(5);

        _world.Add(ball, new Held(LetGo: true, new Vector3(3f, 4f, 0f), new Vector3(0f, 2f, 0f)));
        Run(60);

        Assert.True(Vector3.Distance(new Vector3(3f, 4f, 0f), At(ball)) < 0.01f, $"The ball is at {At(ball)}.");
        Assert.True(Vector3.Distance(new Vector3(0f, 2f, 0f), _physics.Bodies.AngularVelocity(ball)) < 0.01f);
    }

    [Fact]
    public void Is_held_and_thrown_by_what_a_program_asks_over_the_link()
    {
        _physics.Gravity = Vector3.Zero;
        var ball = Place(Vector3.Zero, Collider.Ball(0.5f));
        _physics.Bodies.SetVelocity(ball, new Vector3(0f, 9f, 0f));
        var link = new LinkHolding(_world);

        Assert.Null(link.Hold(LinkLines.Id(ball)));
        Run(30);
        Assert.Equal(Vector3.Zero, At(ball));

        Assert.Null(link.Release($"release {LinkLines.Id(ball)} {{\"velocity\":[2,0,0]}}"));
        Run(60);
        Assert.True(Vector3.Distance(new Vector3(2f, 0f, 0f), At(ball)) < 0.01f, $"The ball is at {At(ball)}.");
    }

    [Fact]
    public void Loses_its_speed_when_it_is_held_moved_and_let_go_between_two_ticks()
    {
        _physics.Gravity = Vector3.Zero;
        var ball = Place(Vector3.Zero, Collider.Ball(0.5f));
        _physics.Bodies.SetVelocity(ball, new Vector3(6f, 0f, 0f));
        Run(1);

        _world.Add(ball, new Held());
        _world.Get<Transform>(ball).Position = new Vector3(0f, 7f, 0f);
        _world.Add(ball, new Held(LetGo: true));
        Run(30);

        Assert.Equal(new Vector3(0f, 7f, 0f), At(ball));
    }

    [Fact]
    public void Takes_no_push_and_no_speed_from_the_game_while_held()
    {
        var ball = Place(new Vector3(0f, 5f, 0f), Collider.Ball(0.5f));
        _world.Add(ball, new Held());
        Run(1);

        _physics.Bodies.Push(ball, Vector3.UnitX);
        _physics.Bodies.Push(ball, Vector3.UnitX, new Vector3(0f, 5.5f, 0f));
        _physics.Bodies.AddForce(ball, new Vector3(100f, 0f, 0f));
        _physics.Bodies.AddTorque(ball, new Vector3(100f, 0f, 0f));
        _physics.Bodies.SetVelocity(ball, Vector3.UnitX);
        _physics.Bodies.SetAngularVelocity(ball, Vector3.UnitX);
        Run(10);

        Assert.Equal(new Vector3(0f, 5f, 0f), At(ball));
        Assert.Equal((Vector3.Zero, Vector3.Zero), (_physics.Bodies.Velocity(ball), _physics.Bodies.AngularVelocity(ball)));
    }

    [Fact]
    public void Flings_nothing_that_it_is_moved_past()
    {
        _physics.Gravity = Vector3.Zero;
        var crate = Place(Vector3.Zero, Collider.Box(Vector3.One));
        // It all but touches the crate, so it would hit it at 240 m/s if it went there and didn't jump.
        var ball = Place(new Vector3(-1.01f, 0f, 0f), Collider.Ball(0.5f));
        _world.Add(ball, new Held());
        Run(1);

        _world.Get<Transform>(ball).Position = new Vector3(3f, 0f, 0f);
        Run(30);

        Assert.Equal(new Vector3(3f, 0f, 0f), At(ball));
        Assert.Equal(Vector3.Zero, At(crate));
    }

    [Fact]
    public void What_slept_on_it_falls_when_it_is_moved_away()
    {
        Place(new Vector3(0f, -0.5f, 0f), Collider.Box(new Vector3(40f, 1f, 40f)), Body.Static);
        var low = Place(new Vector3(0f, 0.5f, 0f), Collider.Box(Vector3.One));
        var high = Place(new Vector3(0f, 1.5f, 0f), Collider.Box(Vector3.One));
        Run(180);
        Assert.Equal(1.5f, At(high).Y, 0.05f);

        _world.Add(low, new Held());
        _world.Get<Transform>(low).Position = new Vector3(5f, 0.5f, 0f);
        Run(120);

        Assert.Equal(0.5f, At(high).Y, 0.05f);
    }

    [Fact]
    public void Is_pulled_back_by_its_joint_once_let_go()
    {
        var lamp = Place(new Vector3(0f, 5f, 0f), Collider.Ball(0.25f));
        _world.Add(lamp, Joint.Ball(Vector3.UnitY));
        Run(5);

        _world.Add(lamp, new Held());
        Run(1);
        _world.Get<Transform>(lamp).Position = new Vector3(4f, 5f, 0f);
        Run(30);
        Assert.Equal(new Vector3(4f, 5f, 0f), At(lamp));

        _world.Add(lamp, new Held(LetGo: true));
        Run(60);

        // It hangs on 1 m from (0, 6, 0), where it was joined to the world.
        Assert.Equal(1f, Vector3.Distance(At(lamp), new Vector3(0f, 6f, 0f)), 0.1f);
    }

    [Fact]
    public void Stays_held_when_the_game_gives_it_another_shape()
    {
        var ball = Place(new Vector3(0f, 5f, 0f), Collider.Ball(0.5f));
        _world.Add(ball, new Held());
        Run(1);

        _world.Add(ball, Collider.Ball(1f));
        Run(30);

        Assert.Equal(new Vector3(0f, 5f, 0f), At(ball));
    }

    [Fact]
    public void Something_physics_does_not_move_can_be_held_and_let_go_too()
    {
        var wall = Place(Vector3.Zero, Collider.Box(Vector3.One), Body.Static);
        var bare = _world.Spawn(Transform.Identity);
        _world.Add(wall, new Held());
        _world.Add(bare, new Held());
        Run(1);
        Assert.True(_world.Has<Held>(wall) && _world.Has<Held>(bare));

        _world.Add(wall, new Held(LetGo: true, Vector3.UnitX));
        _world.Add(bare, new Held(LetGo: true, Vector3.UnitX));
        Run(1);

        Assert.False(_world.Has<Held>(wall) || _world.Has<Held>(bare));
        Assert.Equal(Vector3.Zero, At(wall));
    }
}
