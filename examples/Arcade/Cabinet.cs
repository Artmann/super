using System.Numerics;
using Super;
using Super.Ui;

namespace Arcade;

/// <summary>
/// The game on the cabinet's screen: a cube spins under a noon sun, and a button in its interface gives it the next
/// colour and counts the hits. Nobody plays it but its own script.
/// </summary>
public sealed class Cabinet(World world) : IGame
{
    private static readonly Vector3[] Colours =
    [
        new(0.9f, 0.25f, 0.2f), new(0.95f, 0.75f, 0.15f), new(0.25f, 0.75f, 0.35f), new(0.2f, 0.5f, 0.95f),
    ];

    private Entity _cube;
    private float _angle;

    /// <summary>How many times the button was pressed.</summary>
    public int Hits { get; private set; }

    /// <summary>Presses the button every second and a half, as a player would.</summary>
    public static InputScript Demo() => new InputScript()
        .Wait(30).Click("hit")
        .Wait(45).Click("hit")
        .Wait(45).Click("hit")
        .Wait(45).Click("hit");

    public void Load()
    {
        world.Spawn(new Camera(new Vector3(0f, 1.6f, 4f), new Vector3(0f, 0.5f, 0f)));
        world.Spawn(new Sun(new Vector3(1f, 2f, 1f), new Vector3(3.2f, 3f, 2.6f)));
        world.Spawn(Transform.From(Matrix4x4.CreateScale(6f, 0.1f, 6f) * Matrix4x4.CreateTranslation(0f, -0.55f, 0f)),
            new Model(ModelRef.Cube, new Vector3(0.75f, 0.75f, 0.7f)));
        _cube = world.Spawn(Transform.At(Vector3.Zero), new Model(ModelRef.Cube, Colours[0]));
    }

    public void Update(GameTime time)
    {
        _angle += MathF.Tau * 0.25f * time.TickSeconds;
        world.Get<Transform>(_cube) = Transform.From(Matrix4x4.CreateRotationY(_angle) * Matrix4x4.CreateTranslation(0f, 0.5f, 0f));
        world.Get<Model>(_cube) = new Model(ModelRef.Cube, Colours[Hits % Colours.Length]);
    }

    public UiView Ui => new VStack(HorizontalAlignment.Leading, Spacing: 8f)
        {
            new Text($"Hits {Hits}").Bold().FontSize(22f),
            new Button("Next colour", () => Hits++).Id("hit"),
        }
        .Padding(14f)
        .Frame(maxWidth: UiExtensions.Infinity, maxHeight: UiExtensions.Infinity, alignment: Alignment.BottomLeading);
}
