using System.Numerics;
using Rendition;
using Super;

/// <summary>One low-poly athlete in bind pose. Each limb pivots about its shoulder or hip.</summary>
internal sealed class Athlete
{
    private readonly List<Vertex> _vertices = [];
    private readonly List<uint> _indices = [];
    private readonly List<ModelMaterial> _materials = [];
    private readonly List<ModelPart> _parts = [];

    public ModelData Build(Skeleton skeleton, AnimationClip clip)
    {
        Add(Shapes.Cylinder(0.235f, 0.165f, 0.56f, 8), 0, new(0, 1.15f, 0));
        Finish(new(0.96f, 0.27f, 0.06f));

        Add(Shapes.Sphere(0.165f, 8, 5), 0, new(0, 1.64f, 0));
        Add(Shapes.Cylinder(0.08f, 0.09f, 0.14f, 6), 0, new(0, 1.47f, 0));
        Add(Shapes.Capsule(0.076f, 0.8f, 6, 2), 1, new(-0.2f, 1.04f, 0));
        Add(Shapes.Capsule(0.076f, 0.8f, 6, 2), 2, new(0.2f, 1.04f, 0));
        Finish(new(0.64f, 0.32f, 0.18f));

        Add(Shapes.Hemisphere(0.17f, 8, 3), 0, new(0, 1.68f, -0.01f));
        Add(Shapes.Sphere(0.088f, 6, 4), 0, new(0, 1.81f, -0.06f));
        Add(Shapes.Capsule(0.092f, 0.92f, 6, 2), 3, new(-0.1f, 0.52f, 0));
        Add(Shapes.Capsule(0.092f, 0.92f, 6, 2), 4, new(0.1f, 0.52f, 0));
        var eye = Shapes.Sphere(0.019f, 5, 3);
        Add(eye, 0, new(-0.057f, 1.63f, 0.148f));
        Add(eye, 0, new(0.057f, 1.63f, 0.148f));
        Finish(new(0.035f, 0.046f, 0.095f));

        Add(Shapes.Box(new Vector3(0.17f, 0.13f, 0.29f)), 5, new(-0.1f, 0.065f, 0.04f));
        Add(Shapes.Box(new Vector3(0.17f, 0.13f, 0.29f)), 6, new(0.1f, 0.065f, 0.04f));
        Add(Shapes.Cylinder(0.172f, 0.172f, 0.042f, 8), 0, new(0, 1.7f, 0));
        Finish(new(0.92f, 0.91f, 0.8f));
        return new ModelData
        {
            Vertices = [.. _vertices], Indices = [.. _indices], Skeleton = skeleton, Clips = [clip],
            Parts = [.. _parts], Materials = [.. _materials], Textures = [],
        };
    }

    private void Add(GeneratedMesh mesh, int joint, Vector3 center)
    {
        uint start = (uint)_vertices.Count;
        foreach (uint index in mesh.Indices)
        {
            _indices.Add(index + start);
        }

        foreach (var source in mesh.Vertices)
        {
            var vertex = source;
            vertex.Position += center;
            vertex.SetSkin([(joint, 1f)]);
            _vertices.Add(vertex);
        }
    }

    private void Finish(Vector3 color)
    {
        uint first = _parts.Count == 0 ? 0 : _parts[^1].FirstIndex + _parts[^1].IndexCount;
        _parts.Add(new ModelPart { FirstIndex = first, IndexCount = (uint)_indices.Count - first, Material = _materials.Count });
        _materials.Add(new ModelMaterial
        {
            BaseColor = new Vector4(color, 1), Roughness = 0.85f,
            BaseColorTexture = -1, NormalTexture = -1, SurfaceTexture = -1, EmissiveTexture = -1,
            HeightTexture = -1, DetailColorTexture = -1, DetailNormalTexture = -1,
        });
    }
}
