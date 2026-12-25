using System.Numerics;
using JoltPhysicsSharp;

namespace Super.Physics;

/// <summary>Checks a <see cref="Collider"/> and builds its Jolt shape.</summary>
internal static class ColliderShapes
{
    /// <summary>Jolt's smallest block of samples: the finest it can store heights.</summary>
    private const int JoltBlockSize = 2;

    /// <summary>Jolt keeps each height in at most 8 bits within its block; the most keeps it closest to the mesh.</summary>
    private const uint JoltMostBitsPerSample = 8;

    /// <summary>Jolt's HeightFieldShapeConstants::cNoCollisionValue: a sample that leaves a hole.</summary>
    private const float JoltNoCollision = float.MaxValue;

    /// <summary>Checks the collider's layers, offset and size, naming it as <paramref name="what"/> in the error.</summary>
    public static void Check(string what, Collider collider)
    {
        if (collider.Layers == 0 || (collider.Layers & ~LayerBits.All) != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(collider), collider.Layers, $"{what} is on layers {collider.Layers}; layers are bits 0 to 15, and it needs at least one.");
        }

        if (!Numbers.IsFinite(collider.Offset))
        {
            throw new ArgumentOutOfRangeException(nameof(collider), collider.Offset, $"{what} has offset {collider.Offset}, which isn't a finite position.");
        }

        switch (collider.Shape)
        {
            case ColliderShape.Ball when !Numbers.IsAboveZero(collider.Radius):
                throw new ArgumentOutOfRangeException(nameof(collider), collider.Radius, $"{what} is a ball of radius {collider.Radius}; it must be above 0.");
            case ColliderShape.Box when !IsBoxSize(collider.Size):
                throw new ArgumentOutOfRangeException(nameof(collider), collider.Size, $"{what} is a box of size {collider.Size}; each side must be above 0.");
            case ColliderShape.Capsule when !IsCapsule(collider.Radius, collider.Size.Y):
                throw new ArgumentOutOfRangeException(nameof(collider), collider.Size.Y, $"{what} is a capsule {collider.Size.Y} high with radius {collider.Radius}; the radius must be above 0 and the height at least twice it.");
            case ColliderShape.Heightfield when collider.Heights is null:
                throw new ArgumentException($"{what} is a height field with no heights; make it with Collider.Heightfield.", nameof(collider));
            case ColliderShape.Heightfield when !AreFinite(collider.Heights.Samples):
                throw new ArgumentOutOfRangeException(nameof(collider), $"{what} is a height field with a height that isn't a finite number; check the terrain's height function.");
        }
    }

    private static bool AreFinite(ReadOnlySpan<float> samples)
    {
        foreach (float sample in samples)
        {
            if (!float.IsFinite(sample))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsBoxSize(Vector3 size) =>
        size.X > 0f && size.Y > 0f && size.Z > 0f && float.IsFinite(size.X + size.Y + size.Z);

    private static bool IsCapsule(float radius, float height) =>
        radius > 0f && height >= radius * 2f && float.IsFinite(height);

    /// <summary>
    /// What to call a shape that is only a surface, with no inside, or null for a solid one. A surface can only be
    /// static, and can't be cast, walk or be a trigger.
    /// </summary>
    public static string? Surface(ColliderShape shape) => shape switch
    {
        ColliderShape.Heightfield => "height field",
        ColliderShape.Mesh => "mesh",
        _ => null,
    };

    /// <summary>The collider's shape in its entity's space, scaled with it.</summary>
    public static Shape Make(Collider collider, Vector3 scale)
    {
        if (collider.Collision is { } collision)
        {
            // Always a shape of its own round the shared one, so the caller can dispose what it's given.
            return Scaled(ModelShapes.Of(collision), scale);
        }

        var shape = Unscaled(collider);
        if (scale == Vector3.One)
        {
            return shape;
        }

        var scaled = Scaled(shape, scale);
        shape.Dispose();
        return scaled;
    }

    private static ScaledShape Scaled(Shape shape, Vector3 scale)
    {
        var valid = shape.MakeScaleValid(in scale);
        return new ScaledShape(shape, in valid);
    }

    private static Shape Unscaled(Collider collider)
    {
        Shape shape;
        Vector3 centre = collider.Offset;
        switch (collider.Shape)
        {
            case ColliderShape.Ball:
                shape = new SphereShape(collider.Radius);
                break;
            case ColliderShape.Box:
                var half = collider.Size / 2f;
                shape = new BoxShape(in half, MathF.Min(Foundation.DefaultConvexRadius, MathF.Min(half.X, MathF.Min(half.Y, half.Z)) / 2f));
                break;
            case ColliderShape.Heightfield:
                shape = HeightfieldShape(collider.Heights!);
                break;
            default:
                float cylinder = (collider.Size.Y / 2f) - collider.Radius;
                shape = cylinder > 0f ? new CapsuleShape(cylinder, collider.Radius) : new SphereShape(collider.Radius);
                centre += new Vector3(0f, collider.Size.Y / 2f, 0f);
                break;
        }

        if (centre != Vector3.Zero)
        {
            var rotation = Quaternion.Identity;
            var moved = new RotatedTranslatedShape(in centre, in rotation, shape);
            shape.Dispose();
            shape = moved;
        }

        return shape;
    }

    /// <summary>
    /// Jolt's height field for the samples. Jolt wants a sample count that's a multiple of its block size, and more
    /// than one block (one block crashes it), so a chunk with an odd count, or a single quad, gets more rows and columns
    /// of no-collision samples past its far edges: the chunk's own samples, edges included, stay exactly where they
    /// are, and the padded squares are holes.
    /// </summary>
    private static Shape HeightfieldShape(HeightSamples heights)
    {
        int side = heights.Side;
        int count = Math.Max(side + (side % JoltBlockSize), JoltBlockSize * 2);
        var samples = new float[count * count];
        samples.AsSpan().Fill(JoltNoCollision);
        var given = heights.Samples;
        for (int row = 0; row < side; row++)
        {
            given.Slice(row * side, side).CopyTo(samples.AsSpan(row * count, side));
        }

        var offset = heights.Origin;
        var scale = new Vector3(heights.Spacing, 1f, heights.Spacing);
        using var settings = new HeightFieldShapeSettings(samples, in offset, in scale, (uint)count)
        {
            BlockSize = JoltBlockSize,
            BitsPerSample = JoltMostBitsPerSample,
        };
        return settings.Create();
    }
}
