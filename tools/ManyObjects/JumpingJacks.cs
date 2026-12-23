using System.Numerics;
using Rendition;
using Super;

/// <summary>A class of 40 rows, each person following the same exercise at their own pace.</summary>
internal sealed class JumpingJacks
{
    private readonly AnimationPose[] _poses = new AnimationPose[2000];
    private readonly ModelRef _athlete;
    private readonly Matrix4x4[] _places = new Matrix4x4[2000];

    public JumpingJacks(Content content, World world)
    {
        var skeleton = new Skeleton(["hip", "left arm", "right arm", "left leg", "right leg", "left foot", "right foot"],
            [-1, 0, 0, 0, 0, 3, 4], Rest(), InverseBind(), Matrix4x4.Identity);
        var clip = Exercise();
        var rig = new Rig(skeleton, [clip]);
        _athlete = content.Store.Add(new Athlete().Build(skeleton, clip));
        var mat = content.Mesh(Shapes.Box(new Vector3(1.95f, 0.035f, 0.88f)));
        Vector3[] colors = [new(0.04f, 0.46f, 0.49f), new(0.24f, 0.14f, 0.48f), new(0.83f, 0.24f, 0.15f), new(0.13f, 0.32f, 0.57f)];
        var random = new Random(28);
        for (int i = 0; i < _poses.Length; i++)
        {
            _poses[i] = new AnimationPose(rig);
            int row = i / 50;
            var at = new Vector3((i % 50 - 24.5f) * 2.45f + (row % 2) * 0.7f, 0, -row * 2.25f);
            _places[i] = Matrix4x4.CreateScale(0.92f + random.NextSingle() * 0.12f) * Matrix4x4.CreateTranslation(at);
            world.Spawn(Transform.At(at - Vector3.UnitY * 0.0175f), new Model(mat, colors[random.Next(colors.Length)]));
        }

        world.Spawn(Transform.At(new Vector3(0, -0.04f, -44)), new Model(content.Mesh(Shapes.Plane(new Vector2(140, 110))), new Vector3(0.73f, 0.64f, 0.5f)));
        world.Spawn(new Camera(new Vector3(3.2f, 3.9f, 5.2f), new Vector3(0, 0.9f, -5), 0.96f));
        world.Spawn(new Sun(Vector3.Normalize(new Vector3(-1, 1.7f, 0.6f)), new Vector3(5, 4.7f, 4.4f)),
            new Sky(new SkySettings
            {
                Horizon = new Vector3(0.65f, 0.87f, 1f), Zenith = new Vector3(0.11f, 0.39f, 0.78f),
                Ground = new Vector3(0.26f, 0.18f, 0.12f), HazeStart = 24, HazeEnd = 110,
                HazeColor = new Vector3(0.65f, 0.87f, 1f),
            }), new Shadows(65, 3));
        Advance(0);
    }

    private static JointPose[] Rest() =>
    [
        JointPose.Identity with { Position = new Vector3(0, 0.9f, 0) },
        Limb(-1, true, 0), Limb(1, true, 0), Limb(-1, false, 0), Limb(1, false, 0), Foot(0), Foot(0),
    ];

    private static Matrix4x4[] InverseBind()
    {
        var rest = Rest();
        var offsets = new Matrix4x4[rest.Length];
        offsets[0] = Matrix4x4.CreateTranslation(-rest[0].Position);
        for (int i = 1; i < rest.Length; i++)
        {
            int parent = i >= 5 ? i - 2 : 0;
            offsets[i] = Matrix4x4.CreateTranslation(-rest[i].Position) * offsets[parent];
        }

        return offsets;
    }

    // Counter-rotate each ankle so the whole sole lands flat, even in the wide stance.
    private static JointPose Foot(float angle) => new(new Vector3(0, -0.82f, 0),
        Quaternion.CreateFromAxisAngle(Vector3.UnitZ, -angle), Vector3.One);

    private static JointPose Limb(int side, bool arm, float angle) => new(
        new Vector3(side * (arm ? 0.2f : 0.1f), arm ? 0.47f : 0, 0),
        Quaternion.CreateFromAxisAngle(Vector3.UnitZ, side * angle), Vector3.One);

    private static AnimationClip Exercise()
    {
        var frames = new List<JointPose>();
        for (int i = 0; i <= 32; i++)
        {
            float spread = (1 - MathF.Cos(i * MathF.Tau / 32)) / 2;
            float leg = 0.55f * spread;
            float hop = MathF.Pow(MathF.Sin(i * MathF.Tau / 32), 2) * 0.16f;
            float hip = 0.82f * MathF.Cos(leg) + 0.08f + hop;
            frames.Add(JointPose.Identity with { Position = new Vector3(0, hip, 0) });
            float arm = 0.11f + 3.21f * spread;
            frames.AddRange([Limb(-1, true, arm), Limb(1, true, arm), Limb(-1, false, leg), Limb(1, false, leg), Foot(-leg), Foot(leg)]);
        }

        return new AnimationClip("jumping jack", 32, 7, [.. frames]);
    }

    public void Advance(float seconds)
    {
        for (int i = 0; i < _poses.Length; i++)
        {
            float speed = 0.83f + (i * 13 % 17) * 0.012f;
            _poses[i].Clear();
            _poses[i].Add(new PoseLayer(0, seconds * speed + i * 0.137f, speed, 1, true, null));
        }
    }

    public void Draw(View view)
    {
        for (int i = 0; i < _poses.Length; i++)
        {
            view.Model(300_000 + i, _athlete, _places[i], _poses[i]);
        }
    }
}
