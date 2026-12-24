using System.Numerics;

namespace Super.Physics;

/// <summary>The kinds of shape a <see cref="Collider"/> can be.</summary>
public enum ColliderShape
{
    Ball,
    Box,
    Capsule,

    /// <summary>Ground sampled from a terrain chunk. Static only; see <see cref="Collider.Heightfield"/>.</summary>
    Heightfield,

    /// <summary>The convex hull round a model; see <see cref="Collider.Model"/>.</summary>
    Hull,

    /// <summary>A model's own triangles. Static only; see <see cref="Collider.Model"/>.</summary>
    Mesh,
}

/// <summary>
/// A solid shape on an entity, that rays and shape casts can hit and bodies bump into. It needs a
/// <see cref="Transform"/>, and moves, turns and scales with it, following <see cref="Parent"/> too.
/// Without a <see cref="Body"/> it's kinematic; add one to make it static or dynamic, or a <see cref="Trigger"/> to make
/// it an area. Make one with
/// <see cref="Ball"/>, <see cref="Box"/> or <see cref="Capsule"/>; the offset is in the entity's own space.
/// <see cref="Model"/> takes a model's own shape. Ground from a terrain chunk is a <see cref="Heightfield"/>, which
/// needs <see cref="Body.Static"/>.
/// <see cref="Layers"/> says which of up to 16 layers it's on, as bits, so a query can pick some and skip the rest.
/// </summary>
public readonly record struct Collider
{
    /// <summary>The layer a collider is on when none is given: bit 0.</summary>
    public const uint DefaultLayer = 1;

    private Collider(ColliderShape shape, float radius, Vector3 size, Vector3 offset, uint layers)
    {
        Shape = shape;
        Radius = radius;
        Size = size;
        Offset = offset;
        Layers = layers;
    }

    public ColliderShape Shape { get; }

    /// <summary>A ball's or a capsule's radius.</summary>
    public float Radius { get; }

    /// <summary>A box's full width, height and depth. For a capsule, Y is its height, end to end.</summary>
    public Vector3 Size { get; }

    /// <summary>Where the shape sits from the entity's origin: a ball's or box's centre, or a capsule's foot.</summary>
    public Vector3 Offset { get; }

    /// <summary>The layers the collider is on, one bit each, from bit 0 to bit 15.</summary>
    public uint Layers { get; private init; }

    /// <summary>A height field's ground heights, sampled when it was made. Null for every other shape.</summary>
    public HeightSamples? Heights { get; private init; }

    /// <summary>The model shape of a mesh or a hull. Null for every other shape.</summary>
    public ModelCollision? Collision { get; private init; }

    /// <summary>A ball centred on the offset.</summary>
    public static Collider Ball(float radius, Vector3 offset = default, uint layers = DefaultLayer) =>
        new(ColliderShape.Ball, radius, new Vector3(radius * 2f), offset, layers);

    /// <summary>A box of this full size, centred on the offset and turned with the entity.</summary>
    public static Collider Box(Vector3 size, Vector3 offset = default, uint layers = DefaultLayer) =>
        new(ColliderShape.Box, 0f, size, offset, layers);

    /// <summary>
    /// An upright capsule standing on the offset, reaching <paramref name="height"/> up from it, end to end. It suits
    /// a character whose origin is at their feet. The height must be at least twice the radius.
    /// </summary>
    public static Collider Capsule(float height, float radius, Vector3 offset = default, uint layers = DefaultLayer) =>
        new(ColliderShape.Capsule, radius, new Vector3(radius * 2f, height, radius * 2f), offset, layers);

    /// <summary>
    /// The ground of one terrain chunk, for an entity at <see cref="Transform.Identity"/>, as the chunk's mesh is. It
    /// takes the same arguments as <see cref="Super.Terrain.Heightfield.Chunk"/> and samples the field's heights at the
    /// same grid points, once, now, so it matches that mesh triangle for triangle and meets its neighbours, and a character stands on it to within a few millimetres of the drawn ground. It
    /// can only be static: give the entity <see cref="Body.Static"/>.
    /// </summary>
    public static Collider Heightfield(Super.Terrain.Heightfield field, int chunkX, int chunkZ, int quads, uint layers = DefaultLayer)
    {
        ArgumentNullException.ThrowIfNull(field);
        if (quads < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(quads), quads, "A height-field chunk needs at least one quad; give it as many as the chunk's mesh has.");
        }

        int side = quads + 1;
        float spacing = field.Spacing;
        var samples = new float[side * side];
        for (int row = 0; row < side; row++)
        {
            for (int column = 0; column < side; column++)
            {
                // The same grid indices as the mesh, so the edge samples match it and the neighbours bit for bit.
                float x = (chunkX * quads + column) * spacing;
                float z = (chunkZ * quads + row) * spacing;
                samples[row * side + column] = field.Height(x, z);
            }
        }

        var origin = new Vector3(chunkX * quads * spacing, 0f, chunkZ * quads * spacing);
        var heights = new HeightSamples(side, spacing, origin, samples);
        return new(ColliderShape.Heightfield, 0f, default, default, layers) { Heights = heights };
    }

    /// <summary>
    /// A model's real shape, from <see cref="ContentModels.Collision"/>, where the model is drawn for an entity with the same
    /// <see cref="Transform"/>. Its sidecar says whether that's its own triangles, a mesh, or the convex hull round
    /// them. A mesh can only be static: give the entity <see cref="Body.Static"/>. A hull can be any kind.
    /// </summary>
    public static Collider Model(ModelCollision collision, uint layers = DefaultLayer)
    {
        ArgumentNullException.ThrowIfNull(collision);
        return new(collision.IsHull ? ColliderShape.Hull : ColliderShape.Mesh, 0f, default, default, layers) { Collision = collision };
    }

    /// <summary>The same shape on other layers.</summary>
    public Collider OnLayers(uint layers) => this with { Layers = layers };
}

/// <summary>
/// The ground heights behind a height-field <see cref="Collider"/>: a square grid of <see cref="Side"/> by
/// <see cref="Side"/> samples, <see cref="Spacing"/> metres apart, starting at <see cref="Origin"/>.
/// </summary>
public sealed class HeightSamples
{
    private readonly float[] _samples;

    internal HeightSamples(int side, float spacing, Vector3 origin, float[] samples)
    {
        Side = side;
        Spacing = spacing;
        Origin = origin;
        _samples = samples;
    }

    /// <summary>How many samples there are along each side: the chunk's quads plus one.</summary>
    public int Side { get; }

    /// <summary>How far apart the samples are, in metres.</summary>
    public float Spacing { get; }

    /// <summary>The chunk's first corner, at its lowest x and z, in the entity's space. Heights are added to its Y.</summary>
    public Vector3 Origin { get; }

    /// <summary>The heights, row by row along z: the sample at column x and row z is at <c>z * Side + x</c>.</summary>
    public ReadOnlySpan<float> Samples => _samples;
}

/// <summary>Where a ray met a <see cref="Collider"/>: whose it is, how far along the ray, and the point in the world.</summary>
public readonly record struct RayHit(Entity Entity, float Distance, Vector3 Point);

/// <summary>
/// Where a shape cast met a <see cref="Collider"/>: whose it is, how far the shape travelled, the point of contact, and
/// the hit surface's normal, pointing back at the shape.
/// </summary>
public readonly record struct ShapeHit(Entity Entity, float Distance, Vector3 Point, Vector3 Normal);
