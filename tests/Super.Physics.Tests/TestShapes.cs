using System.Numerics;

namespace Super.Physics.Tests;

/// <summary>Model shapes made of boxes, as one mesh each.</summary>
internal static class TestShapes
{
    /// <summary>An arch 3 m wide, 3 m high and 1 m deep, standing on the origin with an opening 1 m wide and 2 m high.</summary>
    public static ModelCollision Arch { get; } = Boxes(
        (new Vector3(-1.5f, 0f, -0.5f), new Vector3(-0.5f, 2f, 0.5f)),
        (new Vector3(0.5f, 0f, -0.5f), new Vector3(1.5f, 2f, 0.5f)),
        (new Vector3(-1.5f, 2f, -0.5f), new Vector3(1.5f, 3f, 0.5f)));

    /// <summary>A mesh of solid boxes, each given by its lowest and highest corner.</summary>
    public static ModelCollision Boxes(params (Vector3 Min, Vector3 Max)[] boxes)
    {
        var points = new List<Vector3>();
        var indices = new List<uint>();
        foreach (var (min, max) in boxes)
        {
            uint first = (uint)points.Count;
            for (int corner = 0; corner < 8; corner++)
            {
                points.Add(new Vector3((corner & 1) == 0 ? min.X : max.X, (corner & 2) == 0 ? min.Y : max.Y, (corner & 4) == 0 ? min.Z : max.Z));
            }

            // Two triangles for each side, counter-clockwise from outside.
            uint[] sides = [0, 4, 6, 0, 6, 2, 1, 3, 7, 1, 7, 5, 0, 1, 5, 0, 5, 4, 2, 6, 7, 2, 7, 3, 0, 2, 3, 0, 3, 1, 4, 5, 7, 4, 7, 6];
            indices.AddRange(sides.Select(corner => first + corner));
        }

        return ModelCollision.Mesh([.. points], [.. indices]);
    }
}
