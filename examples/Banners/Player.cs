using System.Numerics;
using Super;
using Super.Physics;
using Super.Ui;

namespace BannersExample;

/// <summary>
/// You, walking round the room in first person and throwing tennis balls. A click in the room takes the mouse, so moving
/// it looks round, and Esc gives it back for the sliders. WASD walks, Space jumps, and while the mouse is taken a left
/// click throws a ball where you look, a little upwards so it flies in an arc. The oldest balls go once there are too many.
/// A ray from the eyes finds the model you look at, by its own shape, so you see past the stairs' rail between its posts.
/// </summary>
internal sealed class Player
{
    // The player is on a layer of its own and the balls on another, so a ball thrown from the eyes doesn't hit the
    // player's own body and the player doesn't stand on the balls at their feet.
    private const uint PlayerLayer = 1u << 1;
    private const uint BallLayer = 1u << 2;

    private const float WalkSpeed = 3.5f;
    private const float TurnPerPixel = 0.0025f;

    // A tennis ball is 6.7 cm across and weighs 58 g, and keeps about three quarters of its speed in a bounce. Thrown
    // underarm, it leaves the hand at about 11 m/s, and the extra speed upwards gives it its arc.
    private const float BallRadius = 0.0335f;
    private const float BallMass = 0.058f;
    private const float ThrowSpeed = 11f;
    private const float ThrowLift = 2.5f;
    private const int MostBalls = 40;

    /// <summary>How far away a model can be and still be named, in metres.</summary>
    private const float SightReach = 15f;

    private readonly World _world;
    private readonly Physics _physics;
    private readonly Input _input;
    private readonly Entity _body;
    private readonly ModelRef _ball;
    private readonly Queue<Entity> _thrown = new();
    private string? _seen;

    // Stood near the front of the room, looking a little down at the three pieces.
    private readonly FirstPersonCamera _eyes = new() { Pitch = -0.06f, FieldOfView = 1f };

    /// <summary>Stands the player at <paramref name="feet"/> and makes the ball they throw.</summary>
    public Player(World world, Physics physics, Input input, Content content, Vector3 feet)
    {
        _world = world;
        _physics = physics;
        _input = input;
        _body = world.Spawn(
            Transform.At(feet),
            Collider.Capsule(1.8f, 0.3f, layers: PlayerLayer),
            new Character(CollidesWith: Physics.AllLayers & ~BallLayer),
            new Jumper());
        world.Spawn(new OnRig(_eyes));
        _eyes.Update(feet);

        var felt = new Surface { ColorTexture = content.Texture("textures/tennis-ball-color.png"), Roughness = 0.95f };
        _ball = content.Mesh(Shapes.Sphere(BallRadius, 24, 12, felt));
    }

    /// <summary>Looks, walks, jumps and throws for one tick.</summary>
    public void Update(GameTime time)
    {
        var mouse = _input.Mouse;
        if (_input.Pressed(Key.Escape))
        {
            mouse.Locked = false;
        }
        else if (_input.Pressed(MouseButton.Left))
        {
            // A click on a slider never gets here, as the interface takes it.
            if (mouse.Locked)
            {
                Throw();
            }
            else
            {
                mouse.Locked = true;
            }
        }

        if (mouse.Locked)
        {
            _eyes.Turn(mouse.Delta * TurnPerPixel);
        }

        var stick = new Vector2(Axis(Key.D, Key.A), Axis(Key.W, Key.S));
        if (stick.LengthSquared() > 1f)
        {
            stick = Vector2.Normalize(stick);
        }

        var move = _physics.Characters.Walk(_body, _eyes.Walk(stick) * WalkSpeed, _input.Down(Key.Space), time.DeltaSeconds);
        _eyes.Update(move.Position);

        var eye = _eyes.Current.Position;
        var look = new Ray(eye, Vector3.Normalize(_eyes.Current.Target - eye));
        _seen = _physics.Queries.Raycast(look, SightReach, BannersGame.ModelLayer) is { } hit
            ? FormattableString.Invariant($"{_world.Get<Named>(hit.Entity).Name}, {hit.Distance:0.0} m")
            : null;
    }

    /// <summary>The name of the model you look at and how far away it is, at the bottom of the screen, or nothing.</summary>
    public UiView? LookingAt() => _seen is null ? null : new Text(_seen)
        .Id("seen")
        .Padding(12f)
        .Background(Color.Hex("#1E2228", 0.85f))
        .CornerRadius(8f)
        .FixedSize()
        .Padding(16f)
        .Frame(maxWidth: UiExtensions.Infinity, maxHeight: UiExtensions.Infinity, alignment: Alignment.Bottom);

    /// <summary>Throws a ball from just below and right of the eyes, where they look and a little upwards.</summary>
    private void Throw()
    {
        var eye = _eyes.Current.Position;
        var look = Vector3.Normalize(_eyes.Current.Target - eye);
        var right = Vector3.Normalize(Vector3.Cross(look, Vector3.UnitY));
        var reach = (look * 0.3f) + (right * 0.15f) - (Vector3.UnitY * 0.15f);

        // The arm stops at whatever is in its way, so a ball thrown close to a wall doesn't start inside it.
        var arm = _physics.Queries.ShapeCast(
            Collider.Ball(BallRadius), eye, reach, reach.Length(), layers: Physics.AllLayers & ~(PlayerLayer | BallLayer));
        var hand = eye + (Vector3.Normalize(reach) * (arm?.Distance ?? reach.Length()));

        var ball = _world.Spawn(
            Transform.At(hand),
            Collider.Ball(BallRadius, layers: BallLayer),
            Body.Dynamic(BallMass, friction: 0.6f, bounciness: 0.75f, drag: 0.1f, angularDrag: 0.3f, continuous: true, collidesWith: Physics.AllLayers & ~PlayerLayer),
            new Model(_ball));
        _physics.Bodies.SetVelocity(ball, (look * ThrowSpeed) + (Vector3.UnitY * ThrowLift));

        _thrown.Enqueue(ball);
        if (_thrown.Count > MostBalls)
        {
            _world.Destroy(_thrown.Dequeue());
        }
    }

    private float Axis(Key positive, Key negative) =>
        (_input.Down(positive) ? 1f : 0f) - (_input.Down(negative) ? 1f : 0f);
}
