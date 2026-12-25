using System.Runtime.CompilerServices;
using JoltPhysicsSharp;

namespace Super.Physics;

/// <summary>
/// The Jolt shape of each <see cref="ModelCollision"/>, built once and shared by every collider that names it, since
/// building a big mesh takes a while. Jolt's shapes never change and count who holds them, so games side by side can
/// share one, and the last of them frees it once the collision is gone.
/// </summary>
internal static class ModelShapes
{
    private static readonly ConditionalWeakTable<ModelCollision, Shape> Built = [];

    /// <summary>The shape, unscaled. It belongs to the table, so don't dispose it.</summary>
    public static Shape Of(ModelCollision collision) => Built.GetValue(collision, Build);

    private static Shape Build(ModelCollision collision)
    {
        Shape shape;
        if (collision.IsHull)
        {
            using var hull = new ConvexHullShapeSettings(collision.Points);
            shape = hull.Create();
        }
        else
        {
            using var mesh = new MeshShapeSettings(collision.Points.ToArray(), Triangles(collision.Indices));
            shape = mesh.Create();
        }

        if (shape.Handle == IntPtr.Zero)
        {
            throw new InvalidOperationException($"Jolt couldn't build a {(collision.IsHull ? "hull" : "mesh")} collider from a model's collision of {collision.Points.Length} points and {collision.Indices.Length / 3} triangles.");
        }

        return shape;
    }

    private static IndexedTriangle[] Triangles(ReadOnlySpan<uint> indices)
    {
        var triangles = new IndexedTriangle[indices.Length / 3];
        for (int i = 0; i < triangles.Length; i++)
        {
            triangles[i] = new IndexedTriangle(indices[i * 3], indices[(i * 3) + 1], indices[(i * 3) + 2]);
        }

        return triangles;
    }
}
