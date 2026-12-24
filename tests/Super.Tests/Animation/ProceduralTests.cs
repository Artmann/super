using System.Numerics;
using Rendition;
using Super.Terrain;

namespace Super.Tests.Animation;

public sealed class ProceduralTests
{
    [Fact]
    public void Critical_spring_matches_closed_form_at_one_time_constant()
    {
        float speed = 0;
        var spring = new Spring(1 / MathF.Tau, 1, 1);
        Assert.Equal(2 / MathF.E, spring.Follow(1, 0, ref speed), 5);
        Assert.Equal(-1 / MathF.E, speed, 5);
    }

    [Theory]
    [InlineData(0.35f)]
    [InlineData(1f)]
    public void Large_steps_settle_translation_and_shortest_arc(float damping)
    {
        var spring = new Spring(3, damping, 1000);
        var velocity = Vector3.One;
        Assert.Equal(Vector3.Zero, spring.Follow(Vector3.One, Vector3.Zero, ref velocity));
        Assert.Equal(Vector3.Zero, velocity);
        var goal = Quaternion.CreateFromAxisAngle(Vector3.UnitX, 2);
        var rotation = spring.Follow(Quaternion.Identity, -goal, ref velocity);
        Assert.Equal(1, MathF.Abs(Quaternion.Dot(goal, rotation)), 5);
    }

    [Fact]
    public void Underdamped_motion_overshoots_and_is_independent_of_subdivision()
    {
        float v = 0, w = 0;
        var half = new Spring(1, 0.5f, 0.25f);
        float x = half.Follow(1, 0, ref v);
        x = half.Follow(x, 0, ref v);
        Assert.True(x < 0);
        Assert.Equal(new Spring(1, 0.5f, 0.5f).Follow(1, 0, ref w), x, 5);
        Assert.Equal(w, v, 5);
    }

    [Fact]
    public void Identical_seeds_produce_identical_poses()
    {
        Assert.Equal(Run(41), Run(41));
        Assert.NotEqual(Run(41)[0].Position, Run(42)[0].Position);
    }

    private static JointPose[] Run(int seed)
    {
        var pose = new AnimationPose(TestRig.Rig());
        var time = new GameTime(60);
        var random = new Random(seed);
        pose.Modifiers.Add(new AdditiveMotion(0, seed) { Breath = Vector3.UnitX * random.NextSingle(), Noise = Vector3.One * 0.1f });
        pose.Modifiers.Add(new SpringBone(0));
        pose.Modifiers.Add(new DynamicChain(pose.Rig.Skeleton, 0, 1));
        for (int i = 0; i < 120; i++)
        {
            time.Tick = i;
            pose.UpdateModifiers(time);
        }

        return TestRig.Evaluate(pose);
    }

    [Fact]
    public void Alternating_feet_hold_their_world_contacts_during_stance()
    {
        var gait = new Gait(new StepPattern(Vector3.Zero, 0), new StepPattern(Vector3.UnitZ, 0.5f))
        {
            CycleSeconds = 1, SwingFraction = 0.4f, Lift = 0.2f,
        };
        var ground = new Heightfield((x, z) => z, 0.01f);
        var time = new GameTime(10);
        for (int i = 0; i < 8; i++)
        {
            gait.Update(ground, Matrix4x4.CreateTranslation(i / 10f, 0, 0), Vector3.UnitX, time);
            if (i == 1)
            {
                Assert.Equal(0.2f, gait[0].Y, 5);
                Assert.Equal(new Vector3(0, 1, 1), gait[1]);
            }
        }

        Assert.True(gait.Planted(0));
        Assert.Equal(0.7f, gait[0].X, 5);
        Assert.True(gait[1].Y > 1);
    }

    private sealed class Gap : IGroundQuery
    {
        public bool Probe(Vector3 at, out GroundContact contact)
        {
            contact = default;
            return false;
        }
    }

    [Fact]
    public void Missing_ground_does_not_invent_a_contact_or_move_a_planted_foot()
    {
        var time = new GameTime(10);
        var gait = new Gait(new StepPattern(Vector3.UnitX, 0));
        var gap = new Gap();
        gait.Update(gap, Matrix4x4.Identity, Vector3.Zero, time);
        Assert.False(gait.HasContact(0));
        gait.Update(new Heightfield((x, z) => 1, 0.01f), Matrix4x4.Identity, Vector3.Zero, time);
        for (int i = 0; i < 10; i++)
        {
            gait.Update(gap, Matrix4x4.Identity, Vector3.UnitX, time);
        }

        Assert.True(gait.Planted(0));
        Assert.Equal(new Vector3(1, 1, 0), gait[0]);
    }

    [Fact]
    public void Particle_collision_projects_out_of_capsules_and_spheres()
    {
        var capsule = new BodyCapsule(Vector3.Zero, Vector3.UnitY, 1);
        Assert.Equal(new Vector3(1, 0.5f, 0), capsule.Outside(new Vector3(0.2f, 0.5f, 0)));
        var sphere = capsule with { End = Vector3.Zero };
        Assert.Equal(Vector3.UnitY, sphere.Outside(0.3f * Vector3.UnitY));
    }
}
