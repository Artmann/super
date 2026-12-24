using System.Numerics;
using System.Runtime.InteropServices;

namespace Super;

/// <summary>
/// The solid shape of a model, for <c>Super.Physics</c> to make a collider of: its triangles, or the convex hull round
/// them. <see cref="ContentModels.Collision"/> gives the one cooked beside a model, and <see cref="Mesh"/> and
/// <see cref="Hull"/> make one from points in code. Colliders of the same one share its shape, so keep it rather than
/// making it again.
/// </summary>
public sealed class ModelCollision
{
    /// <summary>The most points a hull keeps, one for each direction it looks in. Jolt's hulls hold up to 256.</summary>
    public const int MostHullPoints = 218;

    /// <summary>How thick a hull must be in every direction, in metres.</summary>
    private const float ThinnestHull = 0.001f;

    private const byte Version = 1;

    private readonly Vector3[] _points;
    private readonly uint[] _indices;

    private ModelCollision(Vector3[] points, uint[] indices)
    {
        _points = points;
        _indices = indices;
    }

    private static ReadOnlySpan<byte> Magic => "RCOL"u8;

    /// <summary>Whether it's the convex hull of its points, rather than a surface of triangles.</summary>
    public bool IsHull => _indices.Length == 0;

    /// <summary>The corners, in metres in the model's space.</summary>
    public ReadOnlySpan<Vector3> Points => _points;

    /// <summary>Three points for each triangle, counter-clockwise from outside. Empty for a hull.</summary>
    public ReadOnlySpan<uint> Indices => _indices;

    /// <summary>
    /// The surface these triangles make. Points at the same place become one, so physics knows which triangles meet
    /// and nothing catches on the edges between them, and triangles left without three corners are dropped.
    /// </summary>
    /// <exception cref="ArgumentException">A point isn't finite, an index has no point, or no triangle is left.</exception>
    public static ModelCollision Mesh(ReadOnlySpan<Vector3> points, ReadOnlySpan<uint> indices)
    {
        CheckFinite(points);
        CheckIndices(indices, points.Length);
        var places = new Dictionary<Vector3, uint>();
        var kept = new List<Vector3>();
        var triangles = new List<uint>(indices.Length);
        Span<uint> corners = stackalloc uint[3];
        for (int i = 0; i < indices.Length; i += 3)
        {
            for (int corner = 0; corner < 3; corner++)
            {
                // Adding zero turns -0 into 0, which are equal but written differently.
                var place = points[(int)indices[i + corner]] + Vector3.Zero;
                if (!places.TryGetValue(place, out corners[corner]))
                {
                    corners[corner] = (uint)kept.Count;
                    places.Add(place, corners[corner]);
                    kept.Add(place);
                }
            }

            if (corners[0] != corners[1] && corners[1] != corners[2] && corners[2] != corners[0])
            {
                triangles.AddRange(corners);
            }
        }

        if (triangles.Count == 0)
        {
            throw new ArgumentException("A collision mesh needs at least one triangle with three different corners.");
        }

        return new ModelCollision([.. kept], [.. triangles]);
    }

    /// <summary>
    /// The convex hull round these points: the shape a sheet pulled tight round them would have. It keeps the points
    /// furthest out in <see cref="MostHullPoints"/> directions, so a round model loses a percent or two of its size.
    /// </summary>
    /// <exception cref="ArgumentException">A point isn't finite, or they're all in one plane, so nothing is inside.</exception>
    public static ModelCollision Hull(ReadOnlySpan<Vector3> points)
    {
        CheckFinite(points);
        if (IsFlat(points))
        {
            throw new ArgumentException($"A collision hull needs points that aren't all in one plane, and at least {ThinnestHull * 1000f:0} mm of thickness.");
        }

        // The directions through a 7 by 7 by 7 grid's outer cells: whole numbers, so every machine picks the same points.
        var kept = new HashSet<Vector3>();
        for (int x = -3; x <= 3; x++)
        {
            for (int y = -3; y <= 3; y++)
            {
                for (int z = -3; z <= 3; z++)
                {
                    if (Math.Abs(x) == 3 || Math.Abs(y) == 3 || Math.Abs(z) == 3)
                    {
                        kept.Add(points[Furthest(points, Vector3.Zero, new Vector3(x, y, z))]);
                    }
                }
            }
        }

        return new ModelCollision([.. kept], []);
    }

    /// <summary>The bytes <see cref="Read"/> reads back.</summary>
    internal byte[] ToBytes()
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(Magic);
        writer.Write(Version);
        writer.Write(_points.Length);
        writer.Write(_indices.Length);
        writer.Write(MemoryMarshal.AsBytes(Points));
        writer.Write(MemoryMarshal.AsBytes(Indices));
        writer.Flush();
        return stream.ToArray();
    }

    /// <exception cref="InvalidDataException">The bytes aren't a cooked collision of this version, or are cut short.</exception>
    internal static ModelCollision Read(ReadOnlySpan<byte> bytes)
    {
        int header = Magic.Length + 1 + (2 * sizeof(int));
        if (bytes.Length < header || !bytes.StartsWith(Magic) || bytes[Magic.Length] != Version)
        {
            throw new InvalidDataException("it isn't collision this version of Super cooked. Cook it again.");
        }

        var counts = MemoryMarshal.Cast<byte, int>(bytes[(Magic.Length + 1)..header]).ToArray();
        long pointBytes = (long)counts[0] * Marshal.SizeOf<Vector3>();
        if (counts[0] < 1 || counts[1] < 0 || bytes.Length != header + pointBytes + ((long)counts[1] * sizeof(uint)))
        {
            throw new InvalidDataException("it's damaged. Cook it again.");
        }

        var points = MemoryMarshal.Cast<byte, Vector3>(bytes.Slice(header, (int)pointBytes)).ToArray();
        return new ModelCollision(points, MemoryMarshal.Cast<byte, uint>(bytes[(header + (int)pointBytes)..]).ToArray());
    }

    private static void CheckIndices(ReadOnlySpan<uint> indices, int points)
    {
        if (indices.Length % 3 != 0)
        {
            throw new ArgumentException($"A collision mesh needs three indices for each triangle, not {indices.Length} in all.");
        }

        foreach (uint index in indices)
        {
            if (index >= points)
            {
                throw new ArgumentException($"A collision mesh names point {index}, but has {points}.");
            }
        }
    }

    private static void CheckFinite(ReadOnlySpan<Vector3> points)
    {
        foreach (var point in points)
        {
            if (!float.IsFinite(point.X) || !float.IsFinite(point.Y) || !float.IsFinite(point.Z))
            {
                throw new ArgumentException($"Collision has a point at {point}, which isn't a finite position.");
            }
        }
    }

    /// <summary>The point furthest along <paramref name="direction"/> from <paramref name="from"/>, the first of several.</summary>
    private static int Furthest(ReadOnlySpan<Vector3> points, Vector3 from, Vector3 direction)
    {
        int furthest = 0;
        float most = float.MinValue;
        for (int i = 0; i < points.Length; i++)
        {
            float along = Vector3.Dot(points[i] - from, direction);
            if (along > most)
            {
                most = along;
                furthest = i;
            }
        }

        return furthest;
    }

    /// <summary>Whether every point is within <see cref="ThinnestHull"/> of one plane, line or place.</summary>
    private static bool IsFlat(ReadOnlySpan<Vector3> points)
    {
        if (points.Length < 4)
        {
            return true;
        }

        // The plane through a point, the one furthest from it, and the one furthest from the line between them.
        var a = points[0];
        var line = FurthestOff(points, a, offset => offset);
        if (line.Length() < ThinnestHull)
        {
            return true;
        }

        line = Vector3.Normalize(line);
        var side = FurthestOff(points, a, offset => offset - (line * Vector3.Dot(offset, line)));
        if (side.Length() < ThinnestHull)
        {
            return true;
        }

        var normal = Vector3.Cross(line, Vector3.Normalize(side));
        float high = Vector3.Dot(points[Furthest(points, a, normal)] - a, normal);
        float low = Vector3.Dot(points[Furthest(points, a, -normal)] - a, normal);
        return high - low < ThinnestHull;
    }

    /// <summary>The longest of what <paramref name="part"/> makes of each point's offset from <paramref name="from"/>.</summary>
    private static Vector3 FurthestOff(ReadOnlySpan<Vector3> points, Vector3 from, Func<Vector3, Vector3> part)
    {
        var longest = Vector3.Zero;
        foreach (var point in points)
        {
            var offset = part(point - from);
            if (offset.LengthSquared() > longest.LengthSquared())
            {
                longest = offset;
            }
        }

        return longest;
    }
}
