using System.Numerics;
using Super;
using Super.Ui;

namespace Faces;

/// <summary>The face's own clip, which nods and blinks.</summary>
public enum State
{
    Idle,
}

/// <summary>What it does over that.</summary>
public enum Doing
{
    Talk,
}

/// <summary>
/// A bust with morph targets. Its idle clip blinks and its talking clip moves its lips, both with weight curves from the
/// model file, while the game itself sets the smile and the frown, which ease in and out with the keys.
/// </summary>
public sealed class FacesGame(World world, Content content, Input input) : IGame
{
    /// <summary>How much of the way to its mood the face goes in a second.</summary>
    private const float Ease = 5f;

    private Animator? _face;
    private float _smile;
    private float _frown;

    /// <summary>The bust, once it's loaded.</summary>
    public Animator Face => _face ?? throw new InvalidOperationException("The face hasn't been loaded.");

    public IReadOnlyDictionary<string, InputScript> Scripts => new Dictionary<string, InputScript>
    {
        ["smile"] = new InputScript().Hold(Key.S),
        ["frown"] = new InputScript().Hold(Key.F),
        ["talk"] = new InputScript().Press(Key.T),
    };

    public UiView? Ui => new Text("Hold S to smile and F to frown, and press T to talk")
        .Padding(16f)
        .Frame(maxWidth: UiExtensions.Infinity, maxHeight: UiExtensions.Infinity, alignment: Alignment.TopLeading);

    public void Load()
    {
        world.Spawn(
            new Sun(new Vector3(-0.5f, 0.7f, 0.9f), new Vector3(3.6f, 3.3f, 3f), CastsShadows: true),
            new Sky(new SkySettings
            {
                Zenith = new Vector3(0.25f, 0.42f, 0.7f),
                Horizon = new Vector3(0.75f, 0.8f, 0.85f),
                Ground = new Vector3(0.35f, 0.32f, 0.3f),
                Brightness = 1f,
            }),
            new Shadows(5f));
        world.Spawn(new Transform(new Vector3(0f, 0f, -1.1f), Quaternion.Identity, new Vector3(6f, 5f, 0.1f)), new Model(ModelRef.Cube, new Vector3(0.42f, 0.5f, 0.55f)));

        var rig = content.Rig("face.glb");
        _face = new AnimationController<State, Doing>(rig)
            .State(State.Idle, rig.Clip("idle"))
            .Action(Doing.Talk, rig.Clip("talk"), rig.Mask("skull"))
            .Start(State.Idle);
        world.Spawn(Transform.At(Vector3.Zero), new Animated(_face));
        world.Spawn(new Camera(new Vector3(0.45f, 0.05f, 2.6f), new Vector3(0f, -0.12f, 0f), MathF.PI / 5f));
    }

    public void Update(GameTime time)
    {
        float step = Ease * time.DeltaSeconds;
        _smile = Towards(_smile, input.Down(Key.S) ? 1f : 0f, step);
        _frown = Towards(_frown, input.Down(Key.F) ? 1f : 0f, step);
        Face.Morph("smile", _smile);
        Face.Morph("frown", _frown);
        if (input.Pressed(Key.T))
        {
            Face.Moves.Play(Doing.Talk);
        }
    }

    private static float Towards(float from, float to, float step) => from + Math.Clamp(to - from, -step, step);
}
