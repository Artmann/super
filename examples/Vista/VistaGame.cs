using System.Numerics;
using Rendition;
using Super;
using Super.Ui;

namespace Vista;

/// <summary>
/// A wide field of fifty thousand small props with ten towns on the horizon, to show what visibility ranges and merged
/// models save. Each prop is left out once it's a few pixels across and loses its shadow sooner, and each far town is
/// one merged mesh in place of its hundreds of parts. The camera flies from the field into a town and back, so the
/// town swaps on the way. V switches the props' ranges and M the merged towns, to compare.
/// </summary>
public sealed class VistaGame(World world, GameRandom random, Input input, Content content, Graphics graphics) : IGame
{
    private const float FlightSeconds = 40f;

    private static readonly Color PanelColor = new(0.06f, 0.07f, 0.09f, 0.72f);
    private static readonly Color Muted = new(0.8f, 0.82f, 0.86f);

    private Towns _towns = null!;
    private Entity _camera;

    /// <summary>How many models the towns' parts are, all together.</summary>
    internal int TownParts => _towns.Parts;

    /// <summary>
    /// Scripts for <c>--script</c>: <c>no-ranges</c> presses V, <c>no-merged</c> presses M and <c>plain</c> presses
    /// both, so a shot or a profile shows the scene without them.
    /// </summary>
    public IReadOnlyDictionary<string, InputScript> Scripts => new Dictionary<string, InputScript>
    {
        ["no-ranges"] = new InputScript().Press(Key.V).Wait(1),
        ["no-merged"] = new InputScript().Press(Key.M).Wait(1),
        ["plain"] = new InputScript().Press(Key.V).Wait(1).Press(Key.M).Wait(1),
    };

    public void Load()
    {
        var grass = new Surface { Color = new Vector3(0.2f, 0.34f, 0.12f), Roughness = 0.95f };
        world.Spawn(Transform.Identity, new Model(content.Mesh(Shapes.Plane(new Vector2(3000f, 3000f), surface: grass))));
        Props.Scatter(world, content, random.Stream("props"));
        _towns = new Towns(world, content, random.Stream("towns"));

        _camera = world.Spawn(Pose(0f));
        world.Spawn(
            new Sun(Vector3.Normalize(new Vector3(0.5f, 0.55f, 0.6f)), new Vector3(6f, 5.6f, 5f)),
            new Sky(new SkySettings { Brightness = 0.9f, Turbidity = 3f, HazeStart = 300f, HazeEnd = 1400f }),
            new Shadows(120f, 3),
            new Finish(new PostSettings { Contrast = 0.06f, Saturation = 0.06f }));
    }

    public void Update(GameTime time)
    {
        if (input.Pressed(Key.V))
        {
            graphics.Drawing.VisibilityRanges = !graphics.Drawing.VisibilityRanges;
        }

        if (input.Pressed(Key.M))
        {
            graphics.Drawing.MergedModels = !graphics.Drawing.MergedModels;
        }

        world.Get<Camera>(_camera) = Pose(time.Tick * time.TickSeconds);
    }

    /// <summary>The two switches in the bottom-left corner, in bold while they're on.</summary>
    public UiView? Ui
    {
        get
        {
            var lines = new VStack(HorizontalAlignment.Leading, 4f);
            var ranges = new Text($"V  Visibility ranges on {Props.Count:N0} props");
            lines.Add(graphics.Drawing.VisibilityRanges ? ranges.Bold() : ranges.Foreground(Muted));
            var merged = new Text($"M  Merged towns in place of {_towns.Parts:N0} parts");
            lines.Add(graphics.Drawing.MergedModels ? merged.Bold() : merged.Foreground(Muted));
            return lines
                .Padding(12f)
                .Background(PanelColor)
                .CornerRadius(8f)
                .Padding(20f)
                .Frame(maxWidth: UiExtensions.Infinity, maxHeight: UiExtensions.Infinity, alignment: Alignment.BottomLeading);
        }
    }

    /// <summary>
    /// The camera <paramref name="seconds"/> in: it flies from the middle of the field into the first town, then back,
    /// easing at each end.
    /// </summary>
    internal static Camera Pose(float seconds)
    {
        float lap = seconds / FlightSeconds % 2f;
        float along = lap <= 1f ? lap : 2f - lap;
        float eased = along * along * (3f - 2f * along);
        var town = Towns.Middle(0);
        var position = Vector3.Lerp(new Vector3(0f, 2.2f, 0f), town + new Vector3(0f, 16f, 95f), eased);
        return new Camera(position, town + new Vector3(0f, 8f, 0f), 60f * MathF.PI / 180f);
    }
}
