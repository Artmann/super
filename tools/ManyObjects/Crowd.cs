using System.Numerics;
using Rendition;
using Super;

/// <summary>A three-joint walker with independently sampled legs and a rigid torso.</summary>
internal sealed class Crowd
{
    private readonly ModelRef _model;
    private readonly AnimationPose[] _poses = new AnimationPose[2000];
    private float _seconds;

    public Crowd(Content content)
    {
        var vertices = new List<Vertex>();
        var indices = new List<uint>();
        AddBox(vertices, indices, 0, new Vector3(0, 0.45f, 0), new Vector3(0.55f, 0.9f, 0.35f));
        AddBox(vertices, indices, 1, new Vector3(-0.15f, -0.45f, 0), new Vector3(0.22f, 0.9f, 0.22f));
        AddBox(vertices, indices, 2, new Vector3(0.15f, -0.45f, 0), new Vector3(0.22f, 0.9f, 0.22f));
        var still = JointPose.Identity;
        var unit = Matrix4x4.Identity;
        var skeleton = new Skeleton(["hip", "left", "right"], [-1, 0, 0], [still, still, still], [unit, unit, unit], unit);
        var front = new JointPose(Vector3.Zero, Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.5f), Vector3.One);
        var back = new JointPose(Vector3.Zero, Quaternion.CreateFromAxisAngle(Vector3.UnitX, -0.5f), Vector3.One);
        var clip = new AnimationClip("walk", 2, 3, [still, front, back, still, back, front, still, front, back]);
        var rig = new Rig(skeleton, [clip]);
        _model = content.Store.Add(new ModelData
        {
            Vertices = [.. vertices], Indices = [.. indices], Skeleton = skeleton, Clips = [clip],
            Parts = [new ModelPart { IndexCount = (uint)indices.Count }], Textures = [],
            Materials = [new ModelMaterial
            {
                BaseColor = new Vector4(0.3f, 0.55f, 0.9f, 1), Roughness = 0.8f,
                BaseColorTexture = -1, NormalTexture = -1, SurfaceTexture = -1, EmissiveTexture = -1,
                HeightTexture = -1, DetailColorTexture = -1, DetailNormalTexture = -1,
            }],
        });
        for (int i = 0; i < _poses.Length; i++)
        {
            _poses[i] = new AnimationPose(rig);
        }

        Advance(0);
    }

    private static void AddBox(List<Vertex> vertices, List<uint> indices, int joint, Vector3 center, Vector3 size)
    {
        var box = Shapes.Box(size, new Surface());
        uint start = (uint)vertices.Count;
        foreach (uint index in box.Indices)
        {
            indices.Add(index + start);
        }

        foreach (var source in box.Vertices)
        {
            var vertex = source;
            vertex.Position += center;
            vertex.SetSkin([(joint, 1f)]);
            vertices.Add(vertex);
        }
    }

    public void Advance(float seconds)
    {
        _seconds = seconds;
        for (int i = 0; i < _poses.Length; i++)
        {
            _poses[i].Clear();
            _poses[i].Add(new PoseLayer(0, seconds + i * 0.137f, 1, 1, true, null));
        }
    }

    public void Draw(View view)
    {
        for (int i = 0; i < _poses.Length; i++)
        {
            float z = (i / 50 * 2 + _seconds * 1.6f) % 80 - 40;
            view.Model(300_000 + i, _model, Matrix4x4.CreateTranslation(i % 50 * 2 - 49, 0.9f, z), _poses[i]);
        }
    }
}
