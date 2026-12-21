using System.Numerics;
using System.Runtime.InteropServices;

namespace Rendition;

/// <summary>
/// The outlines <see cref="DebugView.Hidden"/> draws round what a view left out for being hidden: the box of each such
/// draw, or a box round its ball when it has none, as lines that show through what hides them.
/// </summary>
internal sealed class HiddenMarks
{
    private const float Width = 1.5f;

    // Orange, which few scenes are.
    private static readonly Vector4 Color = new(1f, 0.45f, 0.1f, 1f);

    private readonly List<LineDraw> _lines = [];

    /// <summary>This frame's outlines, twelve lines a draw.</summary>
    public ReadOnlySpan<LineDraw> Lines => CollectionsMarshal.AsSpan(_lines);

    /// <summary>Forgets the last frame's outlines, and returns this to collect a frame that <paramref name="shows"/> them, or null.</summary>
    public HiddenMarks? Start(bool shows)
    {
        _lines.Clear();
        return shows ? this : null;
    }

    /// <summary>Outlines the measured draw at <paramref name="index"/>, which a view left out for being hidden.</summary>
    public void Add(DrawBalls measured, int index, in DrawItem draw)
    {
        if (measured.Box(index, draw, out var center, out var half))
        {
            Add(center, half, draw.Transform);
            return;
        }

        var ball = measured.Balls[index];
        Add(new Vector3(ball.X, ball.Y, ball.Z), new Vector3(ball.W), Matrix4x4.Identity);
    }

    /// <summary>Outlines the box round <paramref name="center"/> that reaches <paramref name="half"/> each way, where <paramref name="transform"/> puts it.</summary>
    public void Add(Vector3 center, Vector3 half, in Matrix4x4 transform)
    {
        // Corner i is at the high end of each axis whose bit i has, so an edge joins two corners one bit apart.
        for (int corner = 0; corner < 8; corner++)
        {
            var from = Vector3.Transform(Corner(center, half, corner), transform);
            for (int bit = 1; bit < 8; bit <<= 1)
            {
                if ((corner & bit) == 0)
                {
                    var to = Vector3.Transform(Corner(center, half, corner | bit), transform);
                    _lines.Add(new LineDraw { From = from, To = to, Width = Width, Hidden = 1f, Color = Color });
                }
            }
        }
    }

    private static Vector3 Corner(Vector3 center, Vector3 half, int corner) =>
        center + half * new Vector3((corner & 1) == 0 ? -1f : 1f, (corner & 2) == 0 ? -1f : 1f, (corner & 4) == 0 ? -1f : 1f);
}
