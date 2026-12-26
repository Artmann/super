using System.Numerics;
using System.Runtime.CompilerServices;

namespace Super.Physics;

/// <summary>Reads entities' <see cref="Cloth"/>. Reach it through <c>physics.Cloth</c>.</summary>
public sealed class PhysicsCloth
{
    private readonly DisposalGuard _guard;

    // The vertices worked out for each mesh the game writes a cloth into, kept for as long as the game keeps the mesh.
    private readonly ConditionalWeakTable<DynamicMesh, ClothMesh> _written = [];

    internal PhysicsCloth(DisposalGuard guard, ClothSet set)
    {
        _guard = guard;
        Set = set;
    }

    /// <summary>Every entity's live cloth.</summary>
    internal ClothSet Set { get; }

    /// <summary>
    /// Where the points of an entity's cloth are in the world, as of the last step, row by row from the top left: a
    /// sheet with C columns and R rows of cells has C + 1 points a row and R + 1 rows. Empty until the first sync after
    /// the <see cref="Cloth"/> is added, and for an entity without one. The next step overwrites them.
    /// </summary>
    public ReadOnlySpan<Vector3> Points(Entity entity)
    {
        _guard.ThrowIfDisposed();
        return Set.LiveOf(entity) is { } live ? live.Points : [];
    }

    /// <summary>
    /// Writes the mesh a <see cref="ClothLook"/> draws into a mesh of the game's own, for a cloth the game draws
    /// itself: both sides, smooth normals, the texture from the top left corner to the bottom right, and with a
    /// <paramref name="thickness"/> above 0, in metres, the sides apart and a rim round the edge. The vertices are in
    /// the world, so draw the mesh with <c>view.Model(key, into.Model, Matrix4x4.Identity)</c>. In Draw, give
    /// <c>view.Blend</c> as <paramref name="blend"/> and the cloth moves smoothly between ticks: 0 is the step before
    /// the last and 1, the default, the last. Returns false and writes nothing for an entity with no cloth, or one
    /// whose <see cref="Cloth"/> hasn't been through a sync yet. The mesh must be one made without channels.
    /// </summary>
    public bool WriteMesh(Entity entity, DynamicMesh into, float thickness = 0f, float blend = 1f)
    {
        _guard.ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(into);
        if (!(blend >= 0f && blend <= 1f))
        {
            throw new ArgumentOutOfRangeException(nameof(blend), blend, "A cloth's blend runs from 0, the step before the last, to 1, the last.");
        }

        if (Set.LiveOf(entity) is not { } live)
        {
            return false;
        }

        var cloth = live.Cloth;

        // The look checks the thickness, and is what tells one sheet's layout from another's.
        var look = new ClothLook(into.Surface) { Thickness = thickness };
        if (!_written.TryGetValue(into, out var mesh) || mesh.Cloth != cloth || mesh.Look != look)
        {
            mesh = new ClothMesh(cloth, look, into, null);
            _written.AddOrUpdate(into, mesh);
        }

        mesh.Blend(live.Previous, live.Points, blend);
        mesh.Write();
        return true;
    }
}
