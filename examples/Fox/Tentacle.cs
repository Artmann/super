using System.Numerics;
using Rendition;
using Super;

namespace Fox;

/// <summary>A procedural chain of rigid links with a moving beacon at the tip.</summary>
internal sealed class Tentacle(World world, Content content) : IGame
{
    private const int Links = 12;
    private const float Length = 0.19f;
    private readonly Entity[] _links = new Entity[Links];
    private readonly Entity[] _knuckles = new Entity[Links + 1];
    private Entity _beacon;
    private AnimationPose _pose = null!;
    private IkChain _chain = null!;

    public void Load()
    {
        string[] names = [.. Enumerable.Range(0, Links + 1).Select(i => $"link{i}")];
        var rest = new JointPose(Length * Vector3.UnitY, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 0.12f), Vector3.One);
        var skeleton = new Skeleton(names, [.. Enumerable.Range(-1, Links + 1)],
            [JointPose.Identity, .. Enumerable.Repeat(rest, Links)], [.. Enumerable.Repeat(Matrix4x4.Identity, Links + 1)], Matrix4x4.Identity);
        var rig = new Rig(skeleton, []);
        _pose = new AnimationPose(rig);
        _chain = new IkChain(rig, names);
        var segment = content.Mesh(Shapes.Cylinder(0.9f, 1, 1, 16));
        for (int i = 0; i <= Links; i++)
        {
            _knuckles[i] = world.Spawn(Transform.Identity, new Model(ModelRef.Sphere, new Vector3(0.055f, 0.14f, 0.2f)));
            if (i < Links)
            {
                var color = Vector3.Lerp(new Vector3(0.02f, 0.23f, 0.36f), new Vector3(0.06f, 0.84f, 0.62f), i / (float)Links);
                _links[i] = world.Spawn(Transform.Identity, new Model(segment, color));
            }
        }

        _beacon = world.Spawn(Transform.Identity, new Model(ModelRef.Sphere, new Vector3(1, 0.25f, 0.04f)));
        world.Spawn(new Camera(new Vector3(0, 1.65f, 4), new Vector3(0, 1, 0), 0.68f));
        world.Spawn(new Sun(new Vector3(0.65f, 1, 0.5f), new Vector3(5)), new Shadows(4),
            new Sky(new SkySettings { Horizon = new Vector3(0.72f, 0.85f, 1), Zenith = new Vector3(0.24f, 0.42f, 0.67f) }));
        world.Spawn(new Transform(new Vector3(0, -0.14f, 0), Quaternion.Identity, new Vector3(20, 0.2f, 20)),
            new Model(ModelRef.Cube, new Vector3(0.31f, 0.4f, 0.46f)));
        Move(0);
    }

    public void Update(GameTime time) => Move((float)time.TotalSeconds);

    private void Move(float seconds)
    {
        var target = new Vector3(1.05f * MathF.Cos(seconds), 1.36f + 0.4f * MathF.Sin(2 * seconds), 0.45f * MathF.Sin(seconds));
        world.Get<Transform>(_beacon) = Transform.At(target, 0.17f);
        _chain.Reach(_pose, target);
        Span<JointPose> locals = stackalloc JointPose[Links + 1];
        _pose.Evaluate(0, locals, stackalloc JointPose[Links + 1]);
        var parent = Matrix4x4.Identity;
        for (int i = 0; i <= Links; i++)
        {
            var joint = locals[i].Matrix * parent;
            float radius = 0.13f - i * 0.007f;
            world.Get<Transform>(_knuckles[i]) = Transform.At(joint.Translation, radius * 2.07f);
            if (i < Links)
            {
                var middle = Vector3.Transform(Vector3.UnitY * (Length / 2), joint);
                world.Get<Transform>(_links[i]) = new Transform(middle, Quaternion.CreateFromRotationMatrix(joint), new Vector3(radius, Length, radius));
            }

            parent = joint;
        }
    }
}
