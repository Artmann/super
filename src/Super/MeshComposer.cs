using System.Numerics;
using Rendition;

namespace Super;

/// <summary>
/// A hole in a <see cref="MeshComposer.Wall"/>, such as a door or a window: where it starts along the wall, in metres
/// from the wall's first end, how wide it is, and how high its bottom and top are above the wall's foot.
/// </summary>
public readonly record struct WallOpening(float Start, float Width, float Bottom, float Top);

/// <summary>
/// Gathers shapes into one mesh with one surface, each moved into place first, so a building, a plant or a machine
/// made of many pieces costs one draw. It is the step under <see cref="Shapes"/>: a shape there is a few of these
/// calls. Every call returns the composer, so they chain.
/// </summary>
/// <param name="uvPerMetre">
/// How many times a texture repeats per metre on the boxes, walls and tubes made here. Null stretches one texture
/// over each box face and gives tubes UVs in metres.
/// </param>
public sealed class MeshComposer(float? uvPerMetre = null)
{
    private const float Thin = 1e-4f;

    private readonly ShapeBuilder _builder = new();

    /// <summary>Whether nothing has been added yet.</summary>
    public bool IsEmpty => _builder.IsEmpty;

    /// <summary>
    /// Adds a mesh, moved, turned and scaled by <paramref name="at"/>, with its normals and tangents turned to match.
    /// A matrix that mirrors turns the mesh inside out. The mesh keeps its own lightmap UVs, so two added meshes can
    /// share texels: call <see cref="GeneratedMesh.WithLightmapUvs"/> on the result before baking light onto it.
    /// </summary>
    public MeshComposer Add(GeneratedMesh mesh, Matrix4x4 at)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        if (!Matrix4x4.Invert(at, out var inverse))
        {
            throw new ArgumentException("The matrix a mesh is added at must have an inverse; this one flattens the mesh.", nameof(at));
        }

        // Normals follow the inverse transpose, which keeps them square to a stretched surface.
        var normals = Matrix4x4.Transpose(inverse);
        var moved = new Vertex[mesh.Vertices.Length];
        for (int i = 0; i < moved.Length; i++)
        {
            var vertex = mesh.Vertices[i];
            var tangent = Vector3.TransformNormal(new Vector3(vertex.Tangent.X, vertex.Tangent.Y, vertex.Tangent.Z), at);
            moved[i] = vertex with
            {
                Position = Vector3.Transform(vertex.Position, at),
                Normal = Vector3.Normalize(Vector3.TransformNormal(vertex.Normal, normals)),
                // A mesh with no tangents keeps its zeros, which normalising would turn into NaN.
                Tangent = new Vector4(tangent.LengthSquared() > 0f ? Vector3.Normalize(tangent) : tangent, vertex.Tangent.W),
            };
        }

        _builder.Append(moved, mesh.Indices);
        return this;
    }

    /// <summary>
    /// A grid of vertices the game works out, row by row from the top: <paramref name="vertexAt"/> is asked for each
    /// column and row, from 0 to <paramref name="columns"/> and <paramref name="rows"/> inclusive. A triangle whose
    /// corners meet, such as at a pole, is left out. Each grid gets its own patch of the lightmap.
    /// </summary>
    public MeshComposer Grid(int columns, int rows, Func<int, int, Vertex> vertexAt)
    {
        ArgumentNullException.ThrowIfNull(vertexAt);
        ShapeChecks.RequireAtLeast(columns, 1, nameof(columns));
        ShapeChecks.RequireAtLeast(rows, 1, nameof(rows));
        _builder.AddGrid(columns, rows, vertexAt);
        return this;
    }

    /// <summary>A box from one corner to the other, lined up with the axes, then moved by <paramref name="at"/> when given.</summary>
    public MeshComposer Box(Vector3 min, Vector3 max, Matrix4x4? at = null)
    {
        var box = Shapes.Box(max - min, uvPerMetre: uvPerMetre);
        var place = Matrix4x4.CreateTranslation((min + max) * 0.5f);
        return Add(box, at is { } frame ? place * frame : place);
    }

    /// <summary>
    /// A wall standing on the line from <paramref name="from"/> to <paramref name="to"/>, this high and this thick,
    /// with the line down the middle of its foot, and a hole for each opening. It's made of boxes round the holes.
    /// The wall is level: it stands at the height of <paramref name="from"/>.
    /// </summary>
    public MeshComposer Wall(Vector3 from, Vector3 to, float height, float thickness, params ReadOnlySpan<WallOpening> openings)
    {
        ShapeChecks.RequirePositive(height, nameof(height), "height");
        ShapeChecks.RequirePositive(thickness, nameof(thickness), "thickness");
        var along = new Vector3(to.X - from.X, 0f, to.Z - from.Z);
        float length = along.Length();
        if (!(length > Thin))
        {
            throw new ArgumentException($"A wall needs two ends apart on the ground, not {from} and {to}.", nameof(to));
        }

        // The wall's own space: x along it, y up, z through it.
        along /= length;
        var through = Vector3.Cross(along, Vector3.UnitY);
        var frame = new Matrix4x4(
            along.X, along.Y, along.Z, 0f,
            0f, 1f, 0f, 0f,
            through.X, through.Y, through.Z, 0f,
            from.X, from.Y, from.Z, 1f);
        foreach (var (left, right, bottom, top) in WallPieces(length, height, openings))
        {
            Box(new Vector3(left, bottom, -thickness * 0.5f), new Vector3(right, top, thickness * 0.5f), frame);
        }

        return this;
    }

    /// <summary>
    /// A round tube through <paramref name="path"/>, as thick at each point as <paramref name="radii"/> says, such as a
    /// branch, a pipe or a tentacle. The rings don't twist as the path turns. Its near end is open;
    /// <paramref name="roundEnd"/> closes the far end with a point one radius past it.
    /// </summary>
    public MeshComposer Tube(ReadOnlySpan<Vector3> path, ReadOnlySpan<float> radii, int segments = 12, bool roundEnd = false)
    {
        RequireTube(path, radii, segments);
        float perMetre = uvPerMetre ?? 1f;
        var vertices = new List<Vertex>((path.Length * (segments + 1)) + 1);
        var forward = Vector3.Normalize(path[1] - path[0]);
        var side = Vector3.Normalize(Vector3.Cross(forward, MathF.Abs(forward.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX));
        float along = 0f;
        for (int ring = 0; ring < path.Length; ring++)
        {
            if (ring > 0)
            {
                along += Vector3.Distance(path[ring], path[ring - 1]);
            }

            // Carry the sideways direction along the path, turning it only as much as the path turns, so the rings
            // don't twist.
            var next = ring + 1 < path.Length ? path[ring + 1] - path[ring] : path[ring] - path[ring - 1];
            // Where the path turns straight back, there's no direction between the two, so the ring keeps the old one.
            var between = Vector3.Normalize(next) + forward;
            var heading = ring == 0 || between.LengthSquared() < 1e-8f ? forward : Vector3.Normalize(between);
            side = Vector3.Normalize(side - heading * Vector3.Dot(side, heading));
            forward = Vector3.Normalize(next);
            AddRing(vertices, (path[ring], radii[ring]), (heading, side), segments, (along * perMetre, perMetre));
        }

        if (roundEnd)
        {
            var tip = path[^1] + forward * radii[^1];
            vertices.Add(new Vertex(tip, forward, new Vector4(side, 1f), new Vector2(0.5f, (along + radii[^1]) * perMetre)));
        }

        _builder.Append([.. vertices], TubeIndices(path.Length, segments, roundEnd));
        return this;
    }

    /// <summary>The mesh so far, with this surface, or a plain one. The composer can go on to make more.</summary>
    public GeneratedMesh ToMesh(Surface? surface = null) => _builder.ToMesh(surface);

    private static void RequireTube(ReadOnlySpan<Vector3> path, ReadOnlySpan<float> radii, int segments)
    {
        if (path.Length < 2)
        {
            throw new ArgumentException($"A tube needs a path of at least two points, not {path.Length}.", nameof(path));
        }

        if (radii.Length != path.Length)
        {
            throw new ArgumentException($"A tube needs one radius for each point of its path: it got {radii.Length} radii for {path.Length} points.", nameof(radii));
        }

        ShapeChecks.RequireAtLeast(segments, 3, nameof(segments));
        for (int i = 1; i < path.Length; i++)
        {
            if (path[i] == path[i - 1])
            {
                throw new ArgumentException($"A tube's path can't stay in one place: points {i - 1} and {i} are the same.", nameof(path));
            }
        }
    }

    /// <param name="uv">How far along the tube the ring is, in texture repeats, and how many repeats there are to a metre round it.</param>
    private static void AddRing(List<Vertex> vertices, (Vector3 At, float Radius) joint, (Vector3 Heading, Vector3 Side) frame, int segments, (float Along, float PerMetre) uv)
    {
        var up = Vector3.Cross(frame.Heading, frame.Side);
        for (int i = 0; i <= segments; i++)
        {
            var (sin, cos) = MathF.SinCos(MathF.Tau * i / segments);
            var outward = frame.Side * cos + up * sin;
            var tangent = Vector3.Normalize(Vector3.Cross(frame.Heading, outward));
            vertices.Add(new Vertex(
                joint.At + outward * joint.Radius,
                outward,
                new Vector4(tangent, 1f),
                new Vector2(i / (float)segments * MathF.Tau * joint.Radius * uv.PerMetre, uv.Along)));
        }
    }

    /// <summary>Joins the rings into a tube, and the last ring onto the tip vertex that follows it when there is one.</summary>
    private static uint[] TubeIndices(int rings, int segments, bool roundEnd)
    {
        var indices = new List<uint>();
        uint stride = (uint)segments + 1;
        for (uint ring = 0; ring + 1 < rings; ring++)
        {
            for (uint i = 0; i < segments; i++)
            {
                uint a = ring * stride + i;
                uint b = a + stride;
                indices.AddRange([a, a + 1, b, a + 1, b + 1, b]);
            }
        }

        if (roundEnd)
        {
            uint last = (uint)(rings - 1) * stride;
            for (uint i = 0; i < segments; i++)
            {
                indices.AddRange([last + i, last + i + 1, last + stride]);
            }
        }

        return [.. indices];
    }

    /// <summary>
    /// The rectangles of a wall left round its openings: the wall is cut at every opening's sides, and each slice
    /// keeps what no opening covers.
    /// </summary>
    private static List<(float Left, float Right, float Bottom, float Top)> WallPieces(float length, float height, ReadOnlySpan<WallOpening> openings)
    {
        var holes = openings.ToArray();
        var cuts = new SortedSet<float> { 0f, length };
        foreach (var hole in holes)
        {
            cuts.Add(Math.Clamp(hole.Start, 0f, length));
            cuts.Add(Math.Clamp(hole.Start + hole.Width, 0f, length));
        }

        var pieces = new List<(float, float, float, float)>();
        float[] edges = [.. cuts];
        for (int i = 0; i + 1 < edges.Length; i++)
        {
            float left = edges[i];
            float right = edges[i + 1];
            if (right - left < Thin)
            {
                continue;
            }

            float middle = (left + right) * 0.5f;
            float bottom = 0f;
            foreach (var hole in holes.Where(hole => hole.Start < middle && hole.Start + hole.Width > middle).OrderBy(hole => hole.Bottom))
            {
                if (hole.Bottom > bottom + Thin)
                {
                    pieces.Add((left, right, bottom, Math.Min(hole.Bottom, height)));
                }

                bottom = Math.Max(bottom, hole.Top);
            }

            if (height > bottom + Thin)
            {
                pieces.Add((left, right, bottom, height));
            }
        }

        return pieces;
    }
}
