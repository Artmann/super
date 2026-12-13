using System.Numerics;

namespace Showroom;

/// <summary>
/// Where the showroom's pieces stand, in metres. The hall is 28.8 m by 19.2 m, a whole number of 1.2 m floor tiles
/// each way, centred on the origin, with the turntable in the middle.
/// </summary>
public static class Plan
{
    public const float HalfWidth = 14.4f;
    public const float HalfDepth = 9.6f;
    public const float CeilingHeight = 5.4f;

    /// <summary>How far the lowered band of ceiling reaches in from the walls, and how high its underside is.</summary>
    public const float Band = 1.8f;
    public const float BandHeight = 4.8f;

    public const float WindowBottom = 0.45f;
    public const float WindowTop = 4.35f;

    public const float PillarSize = 0.7f;
    public const float TurntableRadius = 3.1f;
    public const float TurntableHeight = 0.2f;

    /// <summary>The windows in the west wall, each from one z to another.</summary>
    public static readonly (float Start, float End)[] Windows =
    [
        (-8.2f, -5.4f),
        (-4.4f, -1.6f),
        (-0.6f, 2.2f),
        (3.2f, 6.0f),
        (7.0f, 8.6f),
    ];

    /// <summary>The pillars, by x and z.</summary>
    public static readonly Vector2[] Pillars =
    [
        new(-6.6f, -4.8f),
        new(6.6f, -4.8f),
        new(-6.6f, 4.8f),
        new(6.6f, 4.8f),
    ];

    /// <summary>Where the reception counter stands.</summary>
    public static readonly Vector2 Counter = new(10.6f, -7.2f);

    /// <summary>The downlights in the raised middle of the ceiling, by x and z: nine across and five deep.</summary>
    public static readonly Vector2[] Downlights = Grid(9, 5, HalfWidth - Band - 0.9f, HalfDepth - Band - 0.9f);

    /// <summary>Whether the downlight at <paramref name="spot"/> shines on the car, so its shadow is worth drawing.</summary>
    public static bool OverTheCar(Vector2 spot) => spot.Length() < TurntableRadius + 0.5f;

    private static Vector2[] Grid(int columns, int rows, float halfX, float halfZ)
    {
        var spots = new Vector2[columns * rows];
        for (int row = 0; row < rows; row++)
        {
            for (int column = 0; column < columns; column++)
            {
                float x = -halfX + 2f * halfX * column / (columns - 1);
                float z = -halfZ + 2f * halfZ * row / (rows - 1);
                spots[row * columns + column] = new Vector2(x, z);
            }
        }

        return spots;
    }
}
