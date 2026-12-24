using System.Numerics;
using System.Runtime.InteropServices;
using Rendition;
using Silk.NET.Assimp;

namespace Super.Cook.Models;

/// <summary>
/// A model's meshes as they're read, laid end to end: their vertices, their triangles as indices into those, and a part
/// for each mesh. <see cref="Vertices"/> are as read, before the model is turned, scaled and given its second UV set.
/// </summary>
internal sealed class ModelMeshes
{
    public List<Vertex> Vertices { get; } = [];

    public List<uint> Indices { get; } = [];

    public List<ModelPart> Parts { get; } = [];

    /// <summary>The name of each part's mesh, when the meshes are placed on their own.</summary>
    public List<string> MeshNames { get; } = [];

    /// <summary>Each mesh's material and the run of vertices it added.</summary>
    public List<(int Material, int First, int Count)> Runs { get; } = [];

    /// <summary>For each material, how many of the meshes placed with it have a second UV set of their own, and how many don't.</summary>
    public Dictionary<int, (int With, int Without)> Uv2Meshes { get; } = [];

    // The meshes whose UV islands ToMetres scales: their part, their run of vertices and their graph's width.
    private readonly List<(int Part, uint BaseVertex, int Count, float GraphWidth)> _metres = [];

    /// <summary>
    /// Adds a mesh's vertices, placed by <paramref name="world"/>, and returns them so a rig can skin them before more are
    /// added. A graph's UVs are in metres, so with a <paramref name="graphWidth"/> above 0 they're divided by it.
    /// <paramref name="untangled"/> counts the vertices whose normal or tangent had no direction and were given one.
    /// </summary>
    public unsafe Span<Vertex> AddVertices(Mesh* mesh, in Matrix4x4 world, float graphWidth, out int untangled)
    {
        int material = (int)mesh->MMaterialIndex;
        int first = Vertices.Count;
        Runs.Add((material, first, (int)mesh->MNumVertices));
        Uv2Meshes.TryGetValue(material, out var uv2Count);
        Uv2Meshes[material] = mesh->MTextureCoords[1] == null
            ? (uv2Count.With, uv2Count.Without + 1)
            : (uv2Count.With + 1, uv2Count.Without);

        // A mirroring placement turns the tangent frame over, so its sign flips.
        untangled = 0;
        var placement = new Placement(world, NormalMatrix(world), world.GetDeterminant() < 0f);
        for (uint v = 0; v < mesh->MNumVertices; v++)
        {
            Vertices.Add(ReadVertex(mesh, v, placement, graphWidth, ref untangled));
        }

        return CollectionsMarshal.AsSpan(Vertices).Slice(first, (int)mesh->MNumVertices);
    }

    /// <summary>Adds a mesh's triangles, whose vertices start at <paramref name="baseVertex"/>, as a part of its own.</summary>
    public unsafe void AddTriangles(Mesh* mesh, uint baseVertex)
    {
        uint firstIndex = (uint)Indices.Count;
        for (uint f = 0; f < mesh->MNumFaces; f++)
        {
            var face = mesh->MFaces[f];
            if (face.MNumIndices != 3)
            {
                continue; // Stray points and lines survive triangulation.
            }

            Indices.Add(baseVertex + face.MIndices[0]);
            Indices.Add(baseVertex + face.MIndices[1]);
            Indices.Add(baseVertex + face.MIndices[2]);
        }

        Parts.Add(new ModelPart
        {
            FirstIndex = firstIndex,
            IndexCount = (uint)Indices.Count - firstIndex,
            Material = (int)mesh->MMaterialIndex,
        });
    }

    /// <summary>
    /// Marks the last mesh added, whose vertices start at <paramref name="baseVertex"/>, to have its UV islands scaled to
    /// metres by <see cref="ToMetres"/>, and then divided by <paramref name="graphWidth"/> when it's above 0. Its
    /// vertices must have been added with no graph width.
    /// </summary>
    public void MarkMetres(uint baseVertex, float graphWidth)
    {
        _metres.Add((Parts.Count - 1, baseVertex, Vertices.Count - (int)baseVertex, graphWidth));
    }

    /// <summary>
    /// Scales each UV island of every mesh <see cref="MarkMetres"/> marked about its centre until a metre of surface
    /// covers one unit of UV, and then divides by the mesh's graph width. <paramref name="vertices"/> are the model's
    /// vertices in their final place, turned, scaled to the model's size and in metres, so a model made in centimetres
    /// or scaled by its settings gets the same UVs as one made at that size in metres. An island is the triangles
    /// joined by shared vertices, or by vertices with the same place and UV. One with no UV area is left as it is.
    /// </summary>
    public void ToMetres(Span<Vertex> vertices)
    {
        foreach (var (p, baseVertex, count, graphWidth) in _metres)
        {
            var part = Parts[p];
            var run = vertices.Slice((int)baseVertex, count);
            var triangles = CollectionsMarshal.AsSpan(Indices).Slice((int)part.FirstIndex, (int)part.IndexCount);
            var islands = UvIslands.Find(run, triangles, baseVertex);
            UvIslands.ToMetres(run, triangles, baseVertex, islands);
            if (graphWidth > 0f)
            {
                foreach (ref var vertex in run)
                {
                    var uv = GraphUv(new Vector3(vertex.Uv, 0f), graphWidth);
                    vertex.Uv = new Vector2(uv.X, uv.Y);
                }
            }
        }
    }

    private static unsafe Vertex ReadVertex(Mesh* mesh, uint v, in Placement placement, float graphWidth, ref int untangled)
    {
        var (normal, tangent) = ReadFrame(mesh, v, ref untangled);
        var uv = mesh->MTextureCoords[0] != null ? mesh->MTextureCoords[0][v] : Vector3.Zero;
        if (graphWidth > 0f)
        {
            uv = GraphUv(uv, graphWidth);
        }

        var uvs2 = mesh->MTextureCoords[1];
        var direction = Vector3.TransformNormal(new Vector3(tangent.X, tangent.Y, tangent.Z), placement.World);
        return new Vertex(
            Vector3.Transform(mesh->MVertices[v], placement.World),
            Vector3.TransformNormal(normal, placement.Normals),
            new Vector4(direction, placement.Mirrored ? -tangent.W : tangent.W),
            new Vector2(uv.X, uv.Y))
        {
            Uv2 = uvs2 != null ? new Vector2(uvs2[v].X, uvs2[v].Y) : Vector2.Zero,
        };
    }

    // A vertex's normal and tangent, each given a direction when it has none. untangled counts the vertices whose
    // normal had none, or whose tangent from Assimp had none.
    private static unsafe (Vector3 Normal, Vector4 Tangent) ReadFrame(Mesh* mesh, uint v, ref int untangled)
    {
        var normal = mesh->MNormals != null ? mesh->MNormals[v] : Vector3.UnitY;
        bool broken = !IsDirection(normal);
        if (broken)
        {
            normal = Vector3.UnitY; // Only a triangle with no area leaves a vertex without a normal, and it draws nothing.
        }

        var tangent = new Vector4(Vector3.UnitX, 1f);
        bool tangents = mesh->MTangents != null && mesh->MBitangents != null;
        if (tangents)
        {
            float sign = Vector3.Dot(Vector3.Cross(normal, mesh->MTangents[v]), mesh->MBitangents[v]) < 0f ? -1f : 1f;
            tangent = new Vector4(mesh->MTangents[v], sign);
        }

        // The flat frame's +x lies along the normal of a face that looks along x, so it is checked too, but only a
        // tangent the file should have had is worth a warning.
        if (!IsAlongSurface(new Vector3(tangent.X, tangent.Y, tangent.Z), normal))
        {
            tangent = new Vector4(Perpendicular(normal), 1f);
            broken |= tangents;
        }

        if (broken)
        {
            untangled++;
        }

        return (normal, tangent);
    }

    // Assimp gives a triangle with no area a tangent that isn't a number, and the vertices it shares with triangles that
    // do have area take it too. A tangent of no length, or one along the normal, frames nothing either.
    private static bool IsAlongSurface(Vector3 tangent, Vector3 normal)
    {
        return IsDirection(tangent) && IsDirection(tangent - normal * (Vector3.Dot(tangent, normal) / normal.LengthSquared()));
    }

    // A vector that has a direction: every part a number, and not of zero length.
    private static bool IsDirection(Vector3 vector)
    {
        return float.IsFinite(vector.X) && float.IsFinite(vector.Y) && float.IsFinite(vector.Z) && vector.LengthSquared() > 1e-12f;
    }

    // Any direction at right angles to the normal. Without a UV direction to follow, one is as good as another.
    private static Vector3 Perpendicular(Vector3 normal)
    {
        var helper = MathF.Abs(normal.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX;
        var across = Vector3.Cross(helper, normal);
        return across.LengthSquared() > 1e-12f ? Vector3.Normalize(across) : Vector3.UnitX;
    }

    /// <summary>Moves vertices by <paramref name="transform"/>, and turns their normals by <paramref name="normals"/>.</summary>
    public static void Move(Span<Vertex> vertices, in Matrix4x4 transform, in Matrix4x4 normals)
    {
        foreach (ref var vertex in vertices)
        {
            vertex.Position = Vector3.Transform(vertex.Position, transform);
            vertex.Normal = Vector3.Normalize(Vector3.TransformNormal(vertex.Normal, normals));
            var tangent = Vector3.TransformNormal(new Vector3(vertex.Tangent.X, vertex.Tangent.Y, vertex.Tangent.Z), transform);
            vertex.Tangent = new Vector4(Vector3.Normalize(tangent), vertex.Tangent.W);
        }
    }

    // Normals keep pointing off the surface when a placement stretches it, so they use the inverse transpose.
    internal static Matrix4x4 NormalMatrix(in Matrix4x4 world) =>
        Matrix4x4.Invert(world, out var inverse) ? Matrix4x4.Transpose(inverse) : Matrix4x4.Identity;

    // A graph's UVs are in metres, so they're divided by its width. FlipUVs has turned v upside down, so v is turned back
    // first and again after. That keeps v running the way it did, and lines a tile's edge up with the file's own UV origin,
    // so a brick wall laid out from its foot in Blender starts a row of bricks at its foot.
    private static Vector3 GraphUv(Vector3 uv, float width)
    {
        return new Vector3(uv.X / width, 1f - (1f - uv.Y) / width, uv.Z);
    }

    /// <summary>Where a mesh goes: the transform for its positions, the one for its normals, and whether it mirrors.</summary>
    private readonly record struct Placement(Matrix4x4 World, Matrix4x4 Normals, bool Mirrored);
}
