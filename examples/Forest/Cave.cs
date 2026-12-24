using System.Numerics;
using Super;

namespace Forest;

/// <summary>
/// A cave on the camera's circle: a back wall and a roof of rock on two piers, open towards the cabin and at both ends,
/// with a zone that makes the hammering echo while the camera is inside.
/// </summary>
public static class Cave
{
    /// <summary>The middle of the inside, and how big that is.</summary>
    public static readonly Vector3 Middle = new(15.6f, 4f, 0f);
    public static readonly Vector3 Size = new(7f, 8f, 13f);

    /// <summary>True within twice the cave's size, where no tree should stand.</summary>
    public static bool IsNear(Vector3 foot) => MathF.Abs(foot.X - Middle.X) < Size.X && MathF.Abs(foot.Z) < Size.Z;

    public static void AddTo(World world)
    {
        var rock = new Vector3(0.3f, 0.29f, 0.27f);
        var half = Size / 2f;
        AddRock(world, new Vector3(half.X + 1f, 0f, 0f), new Vector3(2f, Size.Y, Size.Z + 2f), rock);
        AddRock(world, new Vector3(0.5f, half.Y + 0.75f, 0f), new Vector3(Size.X + 3f, 1.5f, Size.Z + 3f), rock * 0.9f);
        foreach (float end in new[] { -1f, 1f })
        {
            AddRock(world, new Vector3(-half.X, 0f, end * half.Z), new Vector3(1.6f, Size.Y, 1.6f), rock * 1.1f);
        }

        // The echoes fade over 3 m from the openings.
        world.Spawn(new ReverbZone(Reverb.Cave), AmbienceZone.Box(Size, fade: 3f), Transform.At(Middle), new ScopedTo<Place>(Place.Forest));
    }

    private static void AddRock(World world, Vector3 fromMiddle, Vector3 size, Vector3 color) =>
        world.Spawn(new Transform(Middle + fromMiddle, Quaternion.Identity, size), new Model(ModelRef.Cube, color), new ScopedTo<Place>(Place.Forest));
}
