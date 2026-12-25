using System.Numerics;
using System.Runtime.InteropServices;
using Rendition;
using Silk.NET.Assimp;

namespace Super.Cook.Models;

using Scene = Silk.NET.Assimp.Scene;

/// <summary>
/// A model's morph targets as they're read. Each vertex a target moves is kept as it is at full weight, so it can go
/// through every move the model's vertices do, and only what is left between the two at the end is stored.
/// Targets with one name in several meshes, such as a smile in the head's and the teeth's, are one target.
/// </summary>
internal sealed unsafe class ModelMorphs
{
    // What a target moves a vertex less than, in metres and as a part of a direction, isn't kept.
    private const float LeastMove = 1e-5f;
    private const float LeastTurn = 1e-3f;

    private readonly List<string> _names;
    private readonly List<(int Vertex, int Target)> _moved = [];
    private readonly List<Vertex> _shapes = [];

    public ModelMorphs(Scene* scene)
    {
        // Assimp gives an FBX file's shapes in an order that differs from machine to machine, so they go by name.
        _names = [.. Enumerable.Range(0, (int)scene->MNumMeshes).SelectMany(m => MorphCurves.TargetNames(scene->MMeshes[m])).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
    }

    /// <summary>Every target's name, by its number.</summary>
    public string[] Names => [.. _names];

    /// <summary>The moved vertices as their target leaves them. What moves the model's vertices must move these too.</summary>
    public Span<Vertex> Shapes => CollectionsMarshal.AsSpan(_shapes);

    /// <summary>The model's triangles as they were read, before anything split its vertices.</summary>
    public uint[] ReadIndices { get; set; } = [];

    /// <summary>
    /// Adds what a mesh's targets move, and returns the moved vertices. <paramref name="added"/> are the mesh's vertices
    /// as <see cref="ModelMeshes.AddVertices"/> placed them by <paramref name="world"/>, the first of them the model's
    /// vertex <paramref name="baseVertex"/>.
    /// </summary>
    public Span<Vertex> Add(Mesh* mesh, in Matrix4x4 world, ReadOnlySpan<Vertex> added, int baseVertex)
    {
        int first = _shapes.Count;
        var normals = ModelMeshes.NormalMatrix(world);
        string[] names = MorphCurves.TargetNames(mesh);
        for (int t = 0; t < names.Length; t++)
        {
            var target = mesh->MAnimMeshes[t];
            int number = _names.IndexOf(names[t]);
            for (int v = 0; v < added.Length; v++)
            {
                var shape = added[v];
                shape.Position = Differs(target->MVertices, mesh->MVertices, v) ? Vector3.Transform(target->MVertices[v], world) : shape.Position;
                shape.Normal = Turned(target->MNormals, mesh->MNormals, v, normals, shape.Normal);
                shape.Tangent = new Vector4(Turned(target->MTangents, mesh->MTangents, v, world, shape.Tangent.AsVector3()), shape.Tangent.W);
                if (shape.Position != added[v].Position || shape.Normal != added[v].Normal || shape.Tangent != added[v].Tangent)
                {
                    _moved.Add((baseVertex + v, number));
                    _shapes.Add(shape);
                }
            }
        }

        return CollectionsMarshal.AsSpan(_shapes)[first..];
    }

    // A vertex's direction in a target, turned by a matrix, or its direction at rest when the target leaves it.
    private static Vector3 Turned(Vector3* target, Vector3* mesh, int vertex, in Matrix4x4 by, Vector3 rest) =>
        Differs(target, mesh, vertex) ? Vector3.TransformNormal(target[vertex], by) : rest;

    // Whether a target has something else for a vertex than its mesh. One without normals or tangents leaves those as they are.
    private static bool Differs(Vector3* target, Vector3* mesh, int vertex) =>
        target != null && mesh != null && target[vertex] != mesh[vertex];

    /// <summary>
    /// Has every vertex of a model with no skeleton follow joint 0, since a morphed draw has bones to hold its weights.
    /// Warns when the file has clips for the targets, which only a skeleton keeps.
    /// </summary>
    public void Hold(ModelCook cook, Scene* scene, Span<Vertex> vertices)
    {
        foreach (ref var vertex in vertices)
        {
            vertex.SetSkin([(0, 1f)]);
        }

        if (Enumerable.Range(0, (int)scene->MNumAnimations).Any(a => MorphCurves.Read(scene, scene->MAnimations[a], Names) is not null))
        {
            cook.Warning("its clips move morph targets, but a model with no skeleton keeps no clips, so they're left out");
        }
    }

    /// <summary>
    /// The targets, by the model's final vertices, or null for a model with none. Making lightmap UVs splits and reorders
    /// vertices but keeps every triangle corner in its place, so <see cref="ReadIndices"/> and
    /// <paramref name="indices"/>, the triangles now, say which vertices each vertex as read became.
    /// </summary>
    public MorphTargets? ToTargets(ReadOnlySpan<Vertex> read, List<uint> indices)
    {
        if (_names.Count == 0)
        {
            return null;
        }

        var became = new HashSet<int>?[read.Length];
        for (int corner = 0; corner < indices.Count; corner++)
        {
            (became[ReadIndices[corner]] ??= []).Add((int)indices[corner]);
        }

        // A file can name two of a mesh's targets the same, and then the first is the one.
        var deltas = new Dictionary<(int Vertex, int Target), MorphDelta>();
        for (int i = 0; i < _moved.Count; i++)
        {
            var (vertex, target) = _moved[i];
            var (from, to) = (read[vertex], _shapes[i]);
            var move = to.Position - from.Position;
            var turn = to.Normal - from.Normal;
            var twist = (to.Tangent - from.Tangent).AsVector3();
            if (move.Length() < LeastMove && turn.Length() < LeastTurn && twist.Length() < LeastTurn)
            {
                continue;
            }

            foreach (int now in became[vertex] ?? [])
            {
                deltas.TryAdd((now, target), new MorphDelta(now, target, move, turn, twist));
            }
        }

        return new MorphTargets(Names, [.. deltas.Values]);
    }
}
