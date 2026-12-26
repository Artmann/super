using System.Numerics;
using Rendition;
using Super;

namespace Terrain;

/// <summary>What a player can do: fly around.</summary>
public enum Control
{
    /// <summary>Move along the ground plane, forward being positive y.</summary>
    Move,

    /// <summary>Turn the camera, in radians.</summary>
    Look,

    /// <summary>Climb or sink.</summary>
    Rise,

    /// <summary>Plays a flyover that rides a rail above the road, watching the cart.</summary>
    Flyover,
}

/// <summary>
/// Endless hills made from noise, textured by height and slope. Chunks appear around the
/// camera as it flies and are unloaded behind it. A road made from a spline loops round
/// the start, and F plays a flyover along it.
/// </summary>
public sealed class TerrainGame(World world, GameRandom random, Actions<Control> actions, Input input, Content content, Director director) : IGame
{
    private const float FlyoverSeconds = 8f;

    internal const int ChunkQuads = TerrainChunks.ChunkQuads;
    internal const float Spacing = Hills.Spacing;
    internal const float ChunkSize = TerrainChunks.ChunkSize;
    internal const int LoadRadius = TerrainChunks.LoadRadius;
    internal const int UnloadRadius = TerrainChunks.UnloadRadius;
    private const float Speed = 24f;
    private const float TurnPerPixel = 0.0025f;
    private const float TurnPerSecond = 2.5f;

    private Hills _hills = null!;
    private TerrainChunks _chunks = null!;
    private Road _road = null!;
    private readonly FlyCamera _fly = new() { Pitch = -0.25f, FieldOfView = 60f * MathF.PI / 180f, LooksAhead = 1f };
    private Entity _camera;

    /// <summary>The camera's place in the world.</summary>
    internal Vector3 Position => _fly.Position;

    /// <summary>Which chunks are loaded right now, by chunk coordinates.</summary>
    internal IReadOnlyCollection<(int X, int Z)> LoadedChunks => _chunks.Loaded;

    /// <summary>How high the ground is anywhere.</summary>
    internal float GroundHeight(float x, float z) => _hills.Field.Height(x, z);

    /// <summary>The road round the start, and the cart on it.</summary>
    internal Road Road => _road;

    /// <summary>A flyover: press F, then wait for the camera to ride the rail.</summary>
    public IReadOnlyDictionary<string, InputScript> Scripts => new Dictionary<string, InputScript>
    {
        ["flyover"] = new InputScript().Press(Key.F).Wait(120),
    };

    public void Load()
    {
        actions.Bind(Control.Move, Keys.WASD, Keys.Arrows, GamepadStick.Left);
        actions.Bind(Control.Look, Binding.MouseDelta.Scaled(TurnPerPixel), ((Binding)GamepadStick.Right).Scaled(TurnPerSecond / 30f));
        actions.Bind(Control.Rise, Binding.Axis((Binding)Key.LeftShift, (Binding)Key.Space), Binding.Axis((Binding)GamepadTrigger.Left, (Binding)GamepadTrigger.Right));
        actions.Bind(Control.Flyover, Key.F, GamepadButton.North);

        var ground = new ValueNoise(random.Stream("ground"));
        var moisture = new ValueNoise(random.Stream("moisture"));
        _hills = new Hills(ground);
        var shader = content.Shader("terrain");
        var layers = GroundLayers.Make(content, random.Stream("looks"));
        _chunks = new TerrainChunks(world, content, _hills, moisture, shader, layers);

        _fly.Position = new Vector3(0f, _hills.Height(0f, 0f) + 14f, 0f);
        _fly.Update();
        _road = new Road(world, content, _hills.Height);
        _chunks.Update(_fly.Position);
        _camera = world.Spawn(_fly.Current);
        world.Spawn(
            // A low evening sun ahead of the camera, so the grass glows where it lights the blades from behind.
            new Sun(Vector3.Normalize(new Vector3(0.35f, 0.2f, -0.9f)), new Vector3(9f, 6.8f, 4.6f)),
            new Sky(new SkySettings { Brightness = 0.8f, Turbidity = 3.5f, HazeStart = 80f, HazeEnd = 260f }),
            new Wind(new Vector3(0.8f, 0f, -0.6f), 0.45f),
            new Shadows(40f, 3),
            new Finish(new PostSettings { Contrast = 0.08f, Saturation = 0.08f, Vignette = 0.25f }),
            // The far hills turn to paint, while the road near the camera stays sharp.
            new PaintSettings { Amount = 1f, Near = 40f, Far = 150f });
    }

    public void Update(GameTime time)
    {
        input.Mouse.Locked = true;

        _fly.Turn(actions.Vector(Control.Look));
        var move = actions.Vector(Control.Move);
        _fly.Move(new Vector3(move.X, actions.Value(Control.Rise) * 0.6f, move.Y) * Speed, time.TickSeconds);

        // Stay a little above the ground even when diving.
        float floor = _hills.Height(_fly.Position.X, _fly.Position.Z) + 2f;
        if (_fly.Position.Y < floor)
        {
            _fly.Position = _fly.Position with { Y = floor };
        }

        _fly.Update();
        world.Get<Camera>(_camera) = _fly.Current;
        _chunks.Update(_fly.Position);
        _road.Update(time);
        if (actions.Pressed(Control.Flyover))
        {
            director.Play(new Cutscene().Then(Shot.Along(FlyoverSeconds, Rail(), () => _road.Cart, look: new Vector3(0f, 1f, 0f))));
        }
    }

    /// <summary>
    /// A rail for the flyover camera: it starts high and wide behind the cart, then swoops
    /// down beside the road ahead of it, so the cart drives through the shot.
    /// </summary>
    private Spline Rail()
    {
        var path = _road.Path;
        float start = _road.CartDistance;
        var points = new Vector3[6];
        for (int i = 0; i < points.Length; i++)
        {
            float share = i / (points.Length - 1f);
            var pose = path.FrameAtDistance(start + (share * 1.2f - 0.1f) * Road.CartSpeed * FlyoverSeconds);
            float outwards = float.Lerp(30f, 9f, share);
            float above = float.Lerp(28f, 3f, share * share);
            points[i] = pose.Position + pose.Right * outwards + new Vector3(0f, above, 0f);
        }

        return Spline.Through(points);
    }
}
