using System.Numerics;
using System.Runtime.InteropServices;
using JoltPhysicsSharp;
using JoltRay = JoltPhysicsSharp.Ray;

namespace Super.Physics;

/// <summary>
/// Casts a ray or a shape and lists everything it meets, for <see cref="PhysicsQueries"/>, through
/// <see cref="QueryFilters"/>. A mesh or a height field gives a hit for each of its triangles in the way, from either
/// side. Declares joltc's calls itself, for the reason <see cref="ShapeOverlaps"/> does.
/// </summary>
internal sealed unsafe class QueryCasts(PhysicsSystem system, QueryFilters filters) : IDisposable
{
    private GCHandle _self;

    /// <summary>What the last <see cref="Ray"/> met, in no promised order.</summary>
    public List<RayCastResult> RayHits { get; } = [];

    /// <summary>What the last <see cref="Shape"/> met, in no promised order.</summary>
    public List<ShapeCastResult> ShapeHits { get; } = [];

    public void Ray(in JoltRay ray)
    {
        RayHits.Clear();
        var origin = ray.Position;
        var path = ray.Direction;
        var settings = new RayCastSettings { BackFaceModeTriangles = BackFaceMode.CollideWithBackFaces };
        delegate* unmanaged<IntPtr, RayCastResult*, void> hit = &HitRay;
        CastRay(
            system.NarrowPhaseQuery.Handle, &origin, &path, &settings, CollisionCollectorType.AllHit, (IntPtr)hit, Self(),
            IntPtr.Zero, filters.Layers.Handle, filters.Alive.Handle, IntPtr.Zero);
    }

    /// <summary>Sweeps a shape whose origin starts at <paramref name="from"/> along <paramref name="path"/>.</summary>
    public void Shape(Shape shape, Matrix4x4 from, Vector3 path)
    {
        ShapeHits.Clear();
        var origin = Vector3.Zero;
        var settings = new ShapeCastSettings { ReturnDeepestPoint = true, BackFaceModeTriangles = BackFaceMode.CollideWithBackFaces };
        delegate* unmanaged<IntPtr, ShapeCastResult*, void> hit = &HitShape;
        CastShape(
            system.NarrowPhaseQuery.Handle, shape.Handle, &from, &path, &settings, &origin, CollisionCollectorType.AllHit,
            (IntPtr)hit, Self(), IntPtr.Zero, filters.Layers.Handle, filters.Alive.Handle, IntPtr.Zero);
    }

    public void Dispose()
    {
        if (_self.IsAllocated)
        {
            _self.Free();
        }
    }

    private IntPtr Self()
    {
        if (!_self.IsAllocated)
        {
            _self = GCHandle.Alloc(this, GCHandleType.Weak);
        }

        return GCHandle.ToIntPtr(_self);
    }

    [DllImport("joltc", EntryPoint = "JPH_NarrowPhaseQuery_CastRay3", CallingConvention = CallingConvention.Cdecl)]
    private static extern byte CastRay(
        IntPtr query, Vector3* origin, Vector3* direction, RayCastSettings* settings, CollisionCollectorType collector,
        IntPtr callback, IntPtr userData, IntPtr broadPhaseLayerFilter, IntPtr objectLayerFilter, IntPtr bodyFilter,
        IntPtr shapeFilter);

    [DllImport("joltc", EntryPoint = "JPH_NarrowPhaseQuery_CastShape2", CallingConvention = CallingConvention.Cdecl)]
    private static extern byte CastShape(
        IntPtr query, IntPtr shape, Matrix4x4* worldTransform, Vector3* direction, ShapeCastSettings* settings,
        Vector3* baseOffset, CollisionCollectorType collector, IntPtr callback, IntPtr userData,
        IntPtr broadPhaseLayerFilter, IntPtr objectLayerFilter, IntPtr bodyFilter, IntPtr shapeFilter);

    [UnmanagedCallersOnly]
    private static void HitRay(IntPtr context, RayCastResult* result) =>
        ((QueryCasts)GCHandle.FromIntPtr(context).Target!).RayHits.Add(*result);

    [UnmanagedCallersOnly]
    private static void HitShape(IntPtr context, ShapeCastResult* result) =>
        ((QueryCasts)GCHandle.FromIntPtr(context).Target!).ShapeHits.Add(*result);
}
