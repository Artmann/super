using System.Numerics;
using Rendition;
using Super;
using Super.Terrain;

namespace Fox;

/// <summary>A standing fox straddling a step or standing uphill. The controls keep the identical clip and camera.</summary>
internal sealed class Footing(World world, Content content) : IGame, IGroundQuery
{
    private const float Grade = 0.18f;
    private readonly string _scene = Environment.GetEnvironmentVariable("FOX_IK")!;
    private Animator _animator = null!;
    private Butterfly _butterfly = null!;
    private FootPlacement? _placement;
    private IGroundQuery _ground = null!;

    public void Load()
    {
        var rig = content.Rig("fox/fox.glb");
        _animator = new AnimationController<FoxState, FoxAction>(rig)
            .State(FoxState.Idle, rig.Clip("Survey")).Start(FoxState.Idle);
        world.Spawn(Transform.Identity, new Animated(_animator), new Model(rig.Model!.Value));
        _butterfly = new Butterfly(world, rig);
        world.Spawn(new Camera(new Vector3(1.65f, 0.55f, 0.58f), new Vector3(0, 0.29f, 0.04f), 0.56f));
        world.Spawn(new Sun(new Vector3(0.55f, 1, 0.65f), new Vector3(4, 3.8f, 3.4f)), new Shadows(3),
            new Sky(new SkySettings { Horizon = new Vector3(0.7f, 0.87f, 1), Zenith = new Vector3(0.2f, 0.43f, 0.8f) }));
        MakeGround();
        if (!_scene.EndsWith("-off", StringComparison.Ordinal))
        {
            // Lean the trunk uphill so the forelegs do not have to absorb the entire rise.
            _animator.Pose.Joints.Turn("b_Hip_01", Quaternion.CreateFromAxisAngle(Vector3.UnitX, -0.115f));
            _placement = new FootPlacement(_animator.Pose, "b_Hip_01",
                new Foot(rig.Limb("b_RightUpperArm_06", "b_RightForeArm_07", "b_RightHand_08"), 0.061f),
                new Foot(rig.Limb("b_LeftUpperArm_09", "b_LeftForeArm_010", "b_LeftHand_011"), 0.061f),
                new Foot(rig.Limb("b_LeftLeg01_015", "b_LeftLeg02_016", "b_LeftFoot01_017", "b_LeftFoot02_018"), 0.012f),
                new Foot(rig.Limb("b_RightLeg01_019", "b_RightLeg02_020", "b_RightFoot01_021", "b_RightFoot02_022"), 0.012f));
        }

        Follow(0);
    }

    private void MakeGround()
    {
        if (_scene.StartsWith("slope", StringComparison.Ordinal))
        {
            _ground = new Heightfield((x, z) => Grade * z, 0.02f);
            var tilt = Quaternion.CreateFromAxisAngle(Vector3.UnitX, -MathF.Atan(Grade));
            world.Spawn(new Transform(Vector3.Transform(-0.1f * Vector3.UnitY, tilt), tilt, new Vector3(12, 0.2f, 10)),
                new Model(ModelRef.Cube, new Vector3(0.28f, 0.43f, 0.19f)));
            return;
        }

        _ground = this;
        for (int i = -5; i <= 5; i++)
        {
            float top = (i - 0.5f) * 0.08f;
            world.Spawn(new Transform(new Vector3(0, top - 0.1f, (i - 0.5f) * 0.5f), Quaternion.Identity, new Vector3(8, 0.2f, 0.5f)),
                new Model(ModelRef.Cube, new Vector3(0.53f, 0.39f, 0.25f) * (i % 2 == 0 ? 1 : 0.8f)));
        }
    }

    public bool Probe(Vector3 at, out GroundContact contact)
    {
        contact = new GroundContact((MathF.Floor(at.Z / 0.5f) + 0.5f) * 0.08f, Vector3.UnitY);
        return at.Z >= -3 && at.Z < 2.5f;
    }

    public void Update(GameTime time) => Follow(time.TickSeconds);

    private void Follow(float seconds)
    {
        _butterfly.Fly(_animator, Matrix4x4.Identity, seconds);
        _placement?.Update(_ground, Matrix4x4.Identity, seconds);
    }
}
