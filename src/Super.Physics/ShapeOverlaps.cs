using System.Numerics;
using System.Runtime.InteropServices;
using JoltPhysicsSharp;

namespace Super.Physics;

/// <summary>
/// Finds the entities a shape touches, for <see cref="PhysicsQueries.Overlap"/> and trigger areas, through
/// <see cref="QueryFilters"/>, without allocating.
/// </summary>
internal sealed class ShapeOverlaps(PhysicsSystem system, Dictionary<uint, Entity> owners, QueryFilters filters) : IDisposable
{
    private readonly List<uint> _collided = [];
    private GCHandle _self;

    /// <summary>The entities touching <paramref name="shape"/> where a body's centre of mass is now.</summary>
    public void CollideAt(Shape shape, in BodyID body, List<Entity> hits) =>
        Collide(shape, system.BodyInterface.GetCenterOfMassTransform(in body), hits);

    /// <summary>
    /// The entities touching <paramref name="shape"/> with its centre of mass at <paramref name="centreOfMass"/>, into
    /// <paramref name="hits"/>, which is cleared first, in entity order.
    /// </summary>
    public unsafe void Collide(Shape shape, Matrix4x4 centreOfMass, List<Entity> hits)
    {
        hits.Clear();
        var scale = Vector3.One;
        var origin = Vector3.Zero;
        _collided.Clear();

        // The overload that fills a list allocates on every call; a callback that adds body IDs doesn't.
        if (!_self.IsAllocated)
        {
            _self = GCHandle.Alloc(this, GCHandleType.Weak);
        }

        // Jolt's Mat4 has the same layout as a Matrix4x4, so the matrix goes as it is.
        var settings = new Settings();
        delegate* unmanaged<IntPtr, CollideShapeResult*, float> collected = &Collected;
        CollideShape(
            system.NarrowPhaseQuery.Handle, shape.Handle, &scale, &centreOfMass, &settings, &origin, (IntPtr)collected,
            GCHandle.ToIntPtr(_self), IntPtr.Zero, filters.Layers.Handle, filters.Alive.Handle, IntPtr.Zero);
        foreach (var body in _collided)
        {
            if (owners.TryGetValue(body, out var entity) && !hits.Contains(entity))
            {
                hits.Add(entity);
            }
        }

        hits.Sort(EntityOrder.Comparison);
    }

    public void Dispose()
    {
        if (_self.IsAllocated)
        {
            _self.Free();
        }
    }

    /// <summary>
    /// JoltPhysicsSharp's own declaration takes the callback as a function pointer type, which the browser's .NET
    /// can't call native code with: it stops the game. Taking the same function's pointer as an IntPtr works on both.
    /// </summary>
    [DllImport("joltc", EntryPoint = "JPH_NarrowPhaseQuery_CollideShape", CallingConvention = CallingConvention.Cdecl)]
    private static extern unsafe byte CollideShape(
        IntPtr query, IntPtr shape, Vector3* scale, Matrix4x4* centerOfMassTransform, Settings* settings, Vector3* baseOffset,
        IntPtr callback, IntPtr userData, IntPtr broadPhaseLayerFilter, IntPtr objectLayerFilter, IntPtr bodyFilter,
        IntPtr shapeFilter);

    /// <summary>
    /// joltc's JPH_CollideShapeSettings, with Jolt's own tolerances. A mesh or a height field is touched from either
    /// side and on every edge.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    private readonly struct Settings()
    {
        public readonly ActiveEdgeMode ActiveEdges = ActiveEdgeMode.CollideWithAll;
        public readonly CollectFacesMode Faces = CollectFacesMode.NoFaces;
        public readonly float CollisionTolerance = 1e-4f;
        public readonly float PenetrationTolerance = 1e-4f;
        public readonly Vector3 Movement = Vector3.Zero;
        public readonly float MaxSeparation = 0f;
        public readonly BackFaceMode BackFaces = BackFaceMode.CollideWithBackFaces;
    }

    [UnmanagedCallersOnly]
    private static unsafe float Collected(IntPtr context, CollideShapeResult* result)
    {
        ((ShapeOverlaps)GCHandle.FromIntPtr(context).Target!)._collided.Add(result->BodyID2.ID);

        // Keep looking: no hit is good enough to stop at.
        return float.MaxValue;
    }
}
