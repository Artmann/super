using System.Numerics;

namespace Super.Physics;

/// <summary>Reads entities' <see cref="Cloth"/>. Reach it through <c>physics.Cloth</c>.</summary>
public sealed class PhysicsCloth
{
    private readonly DisposalGuard _guard;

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
        return Set.Points(entity);
    }
}
