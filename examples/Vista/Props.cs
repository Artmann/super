using System.Numerics;
using Rendition;
using Super;

namespace Vista;

/// <summary>
/// The field's small props: pebbles, crates, posts, tufts and mushrooms, tens of thousands of them. Each has a
/// visibility range of its own, so it's left out once it covers only a few pixels, and its shadow goes long before that.
/// </summary>
internal static class Props
{
    /// <summary>How many props are scattered over the field.</summary>
    public const int Count = 50_000;

    /// <summary>How far from the middle the props reach, in metres.</summary>
    public const float Radius = 220f;

    /// <summary>
    /// A small prop's range: gone below 6 pixels across, where nobody misses it, and without a shadow past 30 metres.
    /// </summary>
    public static readonly VisibilityRange Range = new() { SmallestPixels = 6f, Shadows = new DistanceFade(22f, 30f) };

    private static readonly Vector3[] Stone = [new(0.5f, 0.5f, 0.48f), new(0.62f, 0.6f, 0.55f), new(0.38f, 0.38f, 0.4f)];
    private static readonly Vector3[] Wood = [new(0.5f, 0.34f, 0.18f), new(0.62f, 0.45f, 0.25f), new(0.36f, 0.24f, 0.14f)];
    private static readonly Vector3[] Grass = [new(0.25f, 0.5f, 0.14f), new(0.36f, 0.56f, 0.16f), new(0.2f, 0.42f, 0.16f)];
    private static readonly Vector3[] Caps = [new(0.75f, 0.12f, 0.1f), new(0.85f, 0.75f, 0.55f), new(0.6f, 0.4f, 0.2f)];

    /// <summary>Scatters the props over the field.</summary>
    public static void Scatter(World world, Content content, RandomStream random)
    {
        var matte = new Surface { Color = Vector3.One, Roughness = 0.85f };
        var pebble = content.Mesh(Shapes.Sphere(0.5f, segments: 8, rings: 5, surface: matte));
        var crate = content.Mesh(Shapes.Box(Vector3.One, matte));
        var post = content.Mesh(Shapes.Cylinder(0.4f, 0.5f, 1f, segments: 8, surface: matte));
        var tuft = content.Mesh(Shapes.Cone(0.5f, 1f, segments: 6, surface: matte));
        var cap = content.Mesh(Shapes.Hemisphere(0.5f, segments: 10, rings: 4, surface: matte));
        for (int i = 0; i < Count; i++)
        {
            var spot = random.InsideCircle(Radius);
            var at = new Vector3(spot.X, 0f, spot.Y);
            var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, random.Angle());
            float size = random.Between(0.12f, 0.45f);
            var (model, scale, lift, colors) = (i % 5) switch
            {
                0 => (pebble, new Vector3(size, size * 0.6f, size * 0.8f), size * 0.2f, Stone),
                1 => (crate, new Vector3(size), size * 0.5f, Wood),
                2 => (post, new Vector3(size * 0.4f, size * 2.2f, size * 0.4f), size * 1.1f, Wood),
                3 => (tuft, new Vector3(size * 0.8f, size * 1.4f, size * 0.8f), size * 0.7f, Grass),
                _ => (cap, new Vector3(size), 0f, Caps),
            };
            world.Spawn(new Transform(at + new Vector3(0f, lift, 0f), turn, scale), new Model(model, random.Pick(colors), Range: Range));
        }
    }
}
