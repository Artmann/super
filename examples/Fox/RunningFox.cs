using System.Numerics;
using Super;

namespace Fox;

internal sealed class RunningFox(World world, Content content, DebugDraw debug) : IGame
{
    private Animator _fox = null!;
    private Entity _body;
    private DynamicChain? _tail;
    private readonly Lean _lean = new();

    public void Load()
    {
        var rig = content.Rig("fox/fox.glb");
        _fox = new AnimationController<FoxState, FoxAction>(rig)
            .State(FoxState.Idle, rig.Clip("Run")).Start(FoxState.Idle);
        _body = world.Spawn(Transform.Identity, new Animated(_fox), new Model(rig.Model!.Value));
        _fox.Pose.Modifiers.Add(_lean);
        if (Environment.GetEnvironmentVariable("FOX_IK") == "tail")
        {
            var bones = rig.Skeleton;
            _tail = new DynamicChain(bones, bones.IndexOf("b_Tail01_012"), bones.IndexOf("b_Tail02_013"), bones.IndexOf("b_Tail03_014"))
            {
                Stiffness = 260,
                Damping = 15,
                Gravity = new Vector3(0, -3, 0),
            };
            _fox.Pose.Modifiers.Add(_tail).Weight = 0.8f;
        }
        world.Spawn(new Camera(new Vector3(0, 1.65f, 3.8f), new Vector3(0, 0.35f, 0), 0.69f));
        world.Spawn(new Sun(new Vector3(0.55f, 1, 0.65f), new Vector3(4, 3.8f, 3.4f)), new Shadows(4),
            new Sky(new SkySettings { Horizon = new Vector3(0.7f, 0.87f, 1), Zenith = new Vector3(0.2f, 0.43f, 0.8f) }));
        world.Spawn(new Transform(-0.1f * Vector3.UnitY, Quaternion.Identity, new Vector3(18, 0.2f, 18)),
            new Model(ModelRef.Cube, new Vector3(0.22f, 0.38f, 0.18f)));
    }

    public void Update(GameTime time)
    {
        float t = (float)time.TotalSeconds * 1.7f;
        var position = new Vector3(1.25f * MathF.Sin(t), 0, 0.5f * MathF.Sin(2 * t));
        float yaw = MathF.Atan2(1.25f * MathF.Cos(t), MathF.Cos(2 * t));
        var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw);
        _lean.Angle = -0.32f * MathF.Sin(t);
        world.Get<Transform>(_body) = new Transform(position, turn, Vector3.One);
        var model = Matrix4x4.CreateFromQuaternion(turn) * Matrix4x4.CreateTranslation(position);
        _fox.Pose.Modifiers.World = model;
        _fox.Pose.DrawSkeleton(debug, model);
        if (debug.Shows("skeleton"))
        {
            _tail?.Draw(debug);
        }
    }

    private sealed class Lean : IPoseModifier
    {
        public float Angle;

        public void Apply(ref PoseContext pose, GameTime time)
        {
            int hip = pose.Skeleton.IndexOf("b_Hip_01");
            var model = pose.Model(hip);
            var tilt = Matrix4x4.CreateRotationZ(Angle, model.Translation);
            pose.SetModel(hip, model * tilt);
        }
    }
}
