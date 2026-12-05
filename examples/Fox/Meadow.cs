using System.Numerics;
using Super;

namespace Fox;

/// <summary>One kind of plant in the meadow bundle and where it grows, from <c>meadow/plants/*.json</c>.</summary>
public sealed record Planting(string Id, string Model, float Scale, IReadOnlyList<Spot> Spots);

/// <summary>Where one plant grows, in metres from the middle of the fox's path, and how far it's turned, in radians.</summary>
public sealed record Spot(float X, float Z, float Turn);

/// <summary>
/// The plants inside the fox's path. They aren't part of the game's own content: they're a second bundle, cooked
/// beside the game into <c>bundles/meadow</c> and mounted once the game has loaded, as a game would add a level or
/// a season it downloads later.
/// </summary>
public sealed class Meadow(World world, Content content)
{
    public const string Bundle = "bundles/meadow";

    /// <summary>How many plants have been planted, which stays 0 until the bundle is mounted.</summary>
    public int Plants { get; private set; }

    /// <summary>Mounts the bundle and plants what its records say.</summary>
    public async Task Plant()
    {
        await content.Mount(Bundle);
        foreach (var planting in content.LoadAll<Planting>("meadow/plants"))
        {
            var model = content.Model(planting.Model);
            foreach (var spot in planting.Spots)
            {
                var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, spot.Turn);
                world.Spawn(new Transform(new Vector3(spot.X, 0f, spot.Z), turn, new Vector3(planting.Scale)), new Model(model));
                Plants++;
            }
        }
    }
}
