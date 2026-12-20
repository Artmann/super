using System.Numerics;
using Rendition;
using Super;

namespace Archer;

/// <summary>
/// The clearing's pond: a hollow in the ground with water in it. Still water would only need a flat square. This one
/// is cut into many small ones, so the vertex part of its shader has something to lift into ripples.
/// </summary>
public static class Pond
{
    // The water lies a little below the ground around the hollow, which hides the square's corners.
    private static readonly Vector3 Middle = new(5.5f, -0.14f, 10f);
    private const float Radius = 3.2f;
    private const float Depth = 0.6f;
    private const float RippleHeight = 0.018f;

    /// <summary>How far the pond's hollow sinks the ground here, in metres.</summary>
    public static float Hollow(float x, float z)
    {
        float rim = Math.Clamp((FromMiddle(x, z) - Radius * 0.45f) / (Radius * 0.65f), 0f, 1f);
        return Depth * (1f - rim * rim * (3f - 2f * rim));
    }

    /// <summary>Whether this spot is in the water, where nothing is planted.</summary>
    public static bool Covers(Vector3 at) => FromMiddle(at.X, at.Z) < Radius * 1.02f;

    /// <summary>The water and where it lies.</summary>
    public static (GeneratedMesh Mesh, Matrix4x4 Transform) Water(Content content)
    {
        var water = new Surface
        {
            Color = new Vector3(0.05f, 0.09f, 0.08f),
            Roughness = 0.06f,
            // pond.frag, with pond.surface.vert beside it. Both read how tall the ripples are.
            Shader = new SurfaceShader(content.Shader("pond")) { Parameters = [new Vector4(RippleHeight, 0f, 0f, 0f)] },
        };
        float width = Radius * 2.4f;
        return (Shapes.Plane(new Vector2(width, width), subdivisions: 96, water), Matrix4x4.CreateTranslation(Middle));
    }

    private static float FromMiddle(float x, float z) => new Vector2(x - Middle.X, z - Middle.Z).Length();
}
