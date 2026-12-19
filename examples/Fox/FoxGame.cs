using System.Numerics;
using Super;

namespace Fox;

/// <summary>What the player can ask of the fox.</summary>
public enum Control
{
    /// <summary>Faster or slower: W and S, or up and down.</summary>
    Pace,

    /// <summary>Look around without stopping.</summary>
    Look,

    /// <summary>Swap the fox's coat for a silver one, and back: C.</summary>
    Coat,
}

/// <summary>The fox's base states. Each loops until the game picks another.</summary>
public enum FoxState
{
    Idle,
    Moving,
}

/// <summary>What the fox can do over its base state.</summary>
public enum FoxAction
{
    Look,
}

/// <summary>
/// A fox trotting round a meadow. Its pace blends walk into run, it stands and looks
/// about when it stops, and Look turns its head without breaking stride. Each paw kicks up
/// a little dust as it lands, from the clips' <c>step</c> events. C swaps its coat for a silver one, drawn from the
/// same model with another texture.
/// </summary>
public sealed class FoxGame(World world, Content content, Actions<Control> actions) : IGame
{
    public const float WalkSpeed = 0.6f;
    public const float RunSpeed = 2.4f;
    private const float StartSpeed = 1.2f;
    private const float Acceleration = 1.5f; // Metres per second, per second.
    private const float PathRadius = 4f;
    private const float StopSpeed = 0.05f;
    private const float DustSeconds = 1f;

    /// <summary>A small puff of dry earth where a paw lands, settling as it drifts out.</summary>
    public static readonly ParticleEffect StepDust = new ParticleEffect().Add(new ParticleEmitter(count: 8, lifetime: DustSeconds)
        .FromDisc(0.05f)
        .Outward(0.45f)
        .Velocity(new Vector3(0f, 0.12f, 0f))
        .Drag(3f)
        .Gravity(new Vector3(0f, 0.08f, 0f))
        .Color(new Vector3(0.62f, 0.52f, 0.38f), new Vector3(0.55f, 0.5f, 0.42f))
        .Opacity(0.4f)
        .Fade(0.1f, 0.6f)
        .Size(0.06f, 0.26f));

    private readonly Meadow _meadow = new(world, content);
    private Animator _animator = null!;
    private Butterfly _butterfly = null!;
    private float _angle;
    private Entity _fox;
    private Entity _camera;
    private TextureRef _silverCoat;

    /// <summary>How fast the fox wants to go, in metres per second.</summary>
    public float TargetSpeed { get; private set; } = StartSpeed;

    public float Speed { get; private set; } = StartSpeed;

    public Animator Animator => _animator;

    /// <summary>The plants from the meadow bundle, which arrive a few ticks after the game loads.</summary>
    public Meadow Meadow => _meadow;

    /// <summary>Done once the meadow is planted, or failed with why it couldn't be.</summary>
    public Task Planted { get; private set; } = Task.CompletedTask;

    /// <summary>How many paws have landed so far.</summary>
    public int Steps { get; private set; }

    public IReadOnlyDictionary<string, InputScript> Scripts => new Dictionary<string, InputScript>
    {
        ["look"] = new InputScript().Click(new Vector2(800f, 450f)).Wait(25),
        ["run"] = new InputScript().Hold(Control.Pace).Wait(600),
        ["silver"] = new InputScript().Press(Key.C),
    };

    public void Load()
    {
        actions.Bind(Control.Pace, Binding.Axis(Key.S, Key.W), Binding.Axis(Key.Down, Key.Up));
        actions.Bind(Control.Look, Key.Space, MouseButton.Left);
        actions.Bind(Control.Coat, Key.C);

        var rig = content.Rig("fox/fox.glb");
        _silverCoat = content.Texture("textures/silver-coat.png");
        var controller = new AnimationController<FoxState, FoxAction>(rig) { CrossFadeSeconds = 0.3f }
            .State(FoxState.Idle, rig.Clip("Survey"))
            .State(FoxState.Moving, rig.Blend((rig.Clip("Walk"), WalkSpeed), (rig.Clip("Run"), RunSpeed)))
            .Action(FoxAction.Look, rig.Clip("Survey"), rig.Mask("b_Neck_04"), fadeSeconds: 0.4f);
        _animator = controller.Start(FoxState.Moving);
        _animator.Parameter = Speed;

        world.Spawn(new Sun(new Vector3(0.4f, 1f, 0.3f), new Vector3(4f, 3.8f, 3.4f)), new Shadows(4f));
        world.Spawn(new Transform(new Vector3(0f, -0.05f, 0f), Quaternion.Identity, new Vector3(40f, 0.1f, 40f)), new Model(ModelRef.Cube, new Vector3(0.33f, 0.45f, 0.22f)));
        _fox = world.Spawn(Transform.From(FoxTransform(_angle)), new Animated(_animator), new Model(rig.Model!.Value));

        // A stick across the jaws, on the mouth socket the fox's sidecar sets, so it follows the head as the fox trots.
        world.Spawn(new Transform(Vector3.Zero, Quaternion.Identity, new Vector3(0.03f, 0.03f, 0.45f)), new Model(ModelRef.Cube, new Vector3(0.3f, 0.19f, 0.1f)), new Parent(_fox, "mouth"));
        _butterfly = new Butterfly(world, rig);
        _butterfly.Fly(_animator, FoxTransform(_angle), 0f);
        _camera = world.Spawn(Camera(_angle));
        Planted = _meadow.Plant();
    }

    public void Update(GameTime time)
    {
        float dt = time.TickSeconds;
        KickUpDust();

        TargetSpeed = Math.Clamp(TargetSpeed + actions.Value(Control.Pace) * Acceleration * dt, 0f, RunSpeed);
        Speed = Speed < TargetSpeed
            ? MathF.Min(Speed + Acceleration * dt, TargetSpeed)
            : MathF.Max(Speed - Acceleration * dt, TargetSpeed);

        _angle += Speed / PathRadius * dt;
        world.Get<Transform>(_fox) = Transform.From(FoxTransform(_angle));
        world.Get<Camera>(_camera) = Camera(_angle);
        _butterfly.Fly(_animator, FoxTransform(_angle), dt);

        _animator.Set(Speed < StopSpeed ? FoxState.Idle : FoxState.Moving);
        _animator.Parameter = Speed;
        if (actions.Pressed(Control.Look))
        {
            _animator.Moves.Play(FoxAction.Look);
        }

        if (actions.Pressed(Control.Coat))
        {
            ref var model = ref world.Get<Model>(_fox);
            model = model with { Texture = model.Texture is null ? _silverCoat : null };
        }
    }

    /// <summary>
    /// Puts dust where each paw landed on the last tick. The events come from the tick after
    /// the last Update, so the fox still stands where that Update left it. Each puff is a burst:
    /// it plays once and then takes its entity away.
    /// </summary>
    private void KickUpDust()
    {
        foreach (var step in _animator.Events)
        {
            if (step is { Name: "step", Kind: AnimationEventKind.Moment, Joint: { } paw })
            {
                var landed = (paw * FoxTransform(_angle)).Translation;
                world.Spawn(Transform.At(new Vector3(landed.X, 0f, landed.Z)), new Burst(StepDust));
                Steps++;
            }
        }
    }

    private static Matrix4x4 FoxTransform(float angle)
    {
        var position = new Vector3(MathF.Cos(angle), 0f, MathF.Sin(angle)) * PathRadius;
        var heading = new Vector3(-MathF.Sin(angle), 0f, MathF.Cos(angle));
        return Matrix4x4.CreateRotationY(MathF.Atan2(heading.X, heading.Z)) * Matrix4x4.CreateTranslation(position);
    }

    // Beside the fox and a little behind, looking down at it.
    private static Camera Camera(float angle)
    {
        var position = FoxTransform(angle).Translation;
        var heading = new Vector3(-MathF.Sin(angle), 0f, MathF.Cos(angle));
        var side = Vector3.Normalize(position) * 2.6f;
        return new Camera(position + side + new Vector3(0f, 1.1f, 0f) - heading * 0.8f, position + new Vector3(0f, 0.35f, 0f), MathF.PI / 5f);
    }
}
