using System.Numerics;
using Super;

namespace Hamlet;

/// <summary>
/// A pitched roof's size for <see cref="BuildingShapes.PitchedRoof"/>: half the span between the walls, how high the
/// ridge rises above them, how long the ridge is, how far the roof hangs over the walls, and how thick it is.
/// </summary>
internal readonly record struct RoofShape(float HalfSpan, float Rise, float Length, float Overhang, float Thickness);

/// <summary>
/// The village's own building pieces, on top of Super's <see cref="MeshComposer"/>. A building is a handful of
/// composers, one per material, so it draws in a few calls however many boxes it's made of.
/// </summary>
internal static class BuildingShapes
{
    /// <summary>A box of this size with its middle at the transform's origin.</summary>
    public static void Block(this MeshComposer mesh, Vector3 size, Matrix4x4 transform) => mesh.Add(Shapes.Box(size), transform);

    /// <summary>A box of this size with its middle at a point, lined up with the axes.</summary>
    public static void Block(this MeshComposer mesh, Vector3 size, Vector3 middle) => mesh.Block(size, Matrix4x4.CreateTranslation(middle));

    /// <summary>A box spanning from one corner to the other in the frame, or nothing when it would have no thickness.</summary>
    public static void Span(this MeshComposer mesh, Vector3 from, Vector3 to, Matrix4x4 frame)
    {
        var low = Vector3.Min(from, to);
        var high = Vector3.Max(from, to);
        var size = high - low;
        if (size.X <= 1e-4f || size.Y <= 1e-4f || size.Z <= 1e-4f)
        {
            return;
        }

        mesh.Box(low, high, frame);
    }

    /// <summary>
    /// A triangular block for the end of a pitched roof: its base lies along x and z from
    /// -half to +half wide, at height zero, rising to a ridge of the given height, and it runs
    /// the given length along x. The frame then moves and turns it.
    /// </summary>
    public static void Gable(this MeshComposer mesh, float halfWidth, float height, float length, Matrix4x4 frame)
    {
        // A three-sided prism stands on y with its first corner along x. Turned a quarter
        // round z, that corner points up and the prism lies along x.
        var prism = Shapes.Prism(3, 1f, 1f);
        var shape = Matrix4x4.CreateRotationZ(MathF.PI / 2f)
            * Matrix4x4.CreateScale(length, height / 1.5f, halfWidth / 0.8660254f)
            * Matrix4x4.CreateTranslation(0f, height / 3f, 0f);
        mesh.Add(prism, shape * frame);
    }

    /// <summary>
    /// The two slopes of a pitched roof with its ridge along x, sitting on walls whose tops
    /// are at height zero and run from -HalfSpan to +HalfSpan in z. They hang over the walls
    /// by the overhang at the eaves and at both ends.
    /// </summary>
    public static void PitchedRoof(this MeshComposer mesh, RoofShape roof, Matrix4x4 frame)
    {
        var (halfSpan, rise, length, overhang, thickness) = roof;
        float angle = MathF.Atan2(rise, halfSpan);
        float run = halfSpan + overhang;
        float slope = run / MathF.Cos(angle) + thickness;
        foreach (float side in (ReadOnlySpan<float>)[1f, -1f])
        {
            var ridge = new Vector3(0f, rise, 0f);
            var eave = new Vector3(0f, -overhang * rise / halfSpan, side * run);
            var normal = new Vector3(0f, MathF.Cos(angle), side * MathF.Sin(angle));
            var middle = (ridge + eave) * 0.5f + normal * (thickness * 0.5f);
            var place = Matrix4x4.CreateRotationX(side * angle) * Matrix4x4.CreateTranslation(middle) * frame;
            mesh.Block(new Vector3(length + overhang * 2f, thickness, slope), place);
        }
    }
}
