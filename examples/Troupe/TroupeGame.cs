using System.Numerics;
using Super;
using Super.Ui;

namespace Troupe;

/// <summary>The moves the troupe can make together, each a clip from the Universal Animation Library.</summary>
public enum Move
{
    Idle,
    Walk,
    Jog,
    Dance,
    Punch,
    Sword,
    Spell,
    Sit,
}

/// <summary>Nothing plays over a move.</summary>
public enum Overlay
{
}

/// <summary>
/// Three characters with three different skeletons, side by side, playing the same clip.
/// The mannequin in the middle is the animation library's own; the knight on the left and
/// the person on the right list the library in their sidecars, and the cook retargets
/// every clip to their skeletons. Space, or the arrow keys, change what they all do.
/// </summary>
public sealed class TroupeGame(World world, Content content, Input input) : IGame
{
    /// <summary>The model, where it stands, and the prefix its sidecar gives the library's clips.</summary>
    public static readonly (string Model, float X, string Prefix)[] Cast =
    [
        ("knight/knight.glb", -1.4f, "ual/"),
        ("ual/ual.glb", 0f, ""),
        ("xcvg/person.fbx", 1.4f, "ual/"),
    ];

    private static readonly Dictionary<Move, string> Clips = new()
    {
        [Move.Idle] = "Idle_Loop",
        [Move.Walk] = "Walk_Loop",
        [Move.Jog] = "Jog_Fwd_Loop",
        [Move.Dance] = "Dance_Loop",
        [Move.Punch] = "Punch_Cross",
        [Move.Sword] = "Sword_Attack",
        [Move.Spell] = "Spell_Simple_Shoot",
        [Move.Sit] = "Sitting_Idle_Loop",
    };

    private readonly List<Animator> _animators = [];

    /// <summary>What the troupe is doing now.</summary>
    public Move Move { get; private set; } = Move.Walk;

    public IReadOnlyList<Animator> Animators => _animators;

    public IReadOnlyDictionary<string, InputScript> Scripts => new Dictionary<string, InputScript>
    {
        ["dance"] = new InputScript().Press(Key.Right).Press(Key.Right),
        ["punch"] = new InputScript().Press(Key.Right).Press(Key.Right).Press(Key.Right),
        ["sit"] = new InputScript().Press(Key.Left).Press(Key.Left),
    };

    public UiView? Ui => new VStack(HorizontalAlignment.Leading, Spacing: 4f)
    {
        new Text($"{Move}: {Clips[Move]}"),
        new Text("Space or the arrow keys change the move"),
    }
    .Padding(16f)
    .Frame(maxWidth: UiExtensions.Infinity, maxHeight: UiExtensions.Infinity, alignment: Alignment.TopLeading);

    public void Load()
    {
        world.Spawn(
            new Sun(new Vector3(0.4f, 0.9f, 0.6f), new Vector3(4.2f, 3.9f, 3.5f), CastsShadows: true),
            new Sky(new SkySettings
            {
                Zenith = new Vector3(0.2f, 0.4f, 0.8f),
                Horizon = new Vector3(0.78f, 0.84f, 0.9f),
                Ground = new Vector3(0.3f, 0.3f, 0.28f),
                Brightness = 1f,
            }),
            new Shadows(6f));
        world.Spawn(new Transform(new Vector3(0f, -0.05f, 0f), Quaternion.Identity, new Vector3(12f, 0.1f, 6f)), new Model(ModelRef.Cube, new Vector3(0.55f, 0.55f, 0.52f)));

        foreach (var (model, x, prefix) in Cast)
        {
            var rig = content.Rig(model);
            var controller = new AnimationController<Move, Overlay>(rig) { CrossFadeSeconds = 0.25f };
            foreach (var (move, clip) in Clips)
            {
                controller.State(move, rig.Clip(prefix + clip));
            }

            var animator = controller.Start(Move);
            _animators.Add(animator);
            world.Spawn(Transform.At(new Vector3(x, 0f, 0f)), new Animated(animator));
        }

        world.Spawn(new Camera(new Vector3(0f, 1.5f, 4.6f), new Vector3(0f, 0.85f, 0f), MathF.PI / 4.5f));
    }

    public void Update(GameTime time)
    {
        int step = input.Pressed(Key.Right) || input.Pressed(Key.Space) ? 1 : input.Pressed(Key.Left) ? -1 : 0;
        if (step == 0)
        {
            return;
        }

        int count = Enum.GetValues<Move>().Length;
        Move = (Move)(((int)Move + step + count) % count);
        foreach (var animator in _animators)
        {
            animator.Set(Move);
        }
    }
}
