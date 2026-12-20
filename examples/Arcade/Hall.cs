using System.Numerics;
using Super;
using Super.Ui;

namespace Arcade;

/// <summary>
/// A dim hall with an arcade cabinet. Its screen, and a panel in the corner of the interface, show another game
/// playing itself: <see cref="Cabinet"/>, an inner game with a world, a sun and an interface of its own.
/// </summary>
public sealed class Hall(World world, Content content, InnerGames inner) : IGame
{
    private const int PictureWidth = 640;
    private const int PictureHeight = 360;

    /// <summary>How many ticks the demo runs before its script starts again.</summary>
    private const int LoopTicks = 240;

    private InnerGame<Cabinet> _cabinet = null!;

    public void Load()
    {
        _cabinet = inner.Start<Cabinet>(new InnerGameOptions(PictureWidth, PictureHeight));
        _cabinet.Script = Cabinet.Demo();

        world.Spawn(new Camera(new Vector3(1.6f, 1.5f, 3.2f), new Vector3(0f, 1.1f, 0f)));
        // Dusk in the hall: the cabinet's game has a noon sun of its own.
        world.Spawn(new Sun(new Vector3(-1f, 1.5f, 1f), new Vector3(0.35f, 0.4f, 0.6f)));
        world.Spawn(Transform.From(Matrix4x4.CreateScale(8f, 0.1f, 8f) * Matrix4x4.CreateTranslation(0f, -0.05f, 0f)),
            new Model(ModelRef.Cube, new Vector3(0.25f, 0.24f, 0.28f)));
        world.Spawn(Transform.From(Matrix4x4.CreateScale(1.1f, 2f, 0.8f) * Matrix4x4.CreateTranslation(0f, 1f, -0.45f)),
            new Model(ModelRef.Cube, new Vector3(0.12f, 0.1f, 0.2f)));

        var screen = new Surface { Color = Vector3.Zero, Roughness = 0.3f, EmissiveTexture = _cabinet.Texture };
        world.Spawn(Transform.At(new Vector3(0f, 1.35f, -0.04f)), new Model(content.Mesh(Shapes.Quad(new Vector2(0.96f, 0.54f), screen))));
    }

    public void Update(GameTime time)
    {
        if (time.Tick % LoopTicks == 0)
        {
            _cabinet.Script = Cabinet.Demo();
        }
    }

    public UiView Ui => new VStack(HorizontalAlignment.Leading, Spacing: 6f)
        {
            new Text("Now playing").Bold(),
            new Image(_cabinet.Image, ImageFit.Contain).Frame(PictureWidth / 2f, PictureHeight / 2f),
        }
        .Padding(10f)
        .Background(Color.Hex("#101018", 0.85f))
        .Padding(16f)
        .Frame(maxWidth: UiExtensions.Infinity, maxHeight: UiExtensions.Infinity, alignment: Alignment.TopLeading);
}
