using System.Numerics;
using Rendition;
using Super;
using Super.Terrain;

namespace Fox;

/// <summary>An eight-legged machine with a clip-free rig and alternating groups of four feet.</summary>
internal sealed class Spider(World world, Content content, DebugDraw debug) : IGame
{
    private const int Legs = 8;
    private const int Count = Legs * 3;
    private static readonly Vector3 Shell = new(0.03f, 0.56f, 0.52f);
    private static readonly Vector3 Metal = new(0.045f, 0.085f, 0.14f);
    private static readonly Vector3 Gold = new(1, 0.43f, 0.045f);
    private readonly Heightfield _ground = new((x, z) => Height(x), 0.01f);
    private readonly Entity[] _parts = new Entity[Legs * 4];
    private readonly Limb[] _limbs = new Limb[Legs];
    private readonly Entity[] _body = new Entity[5];
    private AnimationPose _pose = null!;
    private Gait _gait = null!;

    public void Load()
    {
        MakeRig();
        var link = content.Mesh(Shapes.Cylinder(0.8f, 1, 1, 12));
        for (int i = 0; i < Legs; i++)
        {
            _parts[4 * i] = Part(link, Shell);
            _parts[4 * i + 1] = Part(link, Metal);
            _parts[4 * i + 2] = Part(ModelRef.Sphere, Gold);
            _parts[4 * i + 3] = Part(ModelRef.Sphere, Metal);
        }

        for (int i = 0; i < _body.Length; i++)
        {
            _body[i] = Part(ModelRef.Sphere, i switch { 0 => Shell, 1 => Metal, _ => Gold });
        }

        Terrain();
        world.Spawn(new Camera(new Vector3(2.4f, 2.4f, 5.2f), new Vector3(0, 0.5f, 0), 0.61f));
        world.Spawn(new Sun(new Vector3(0.45f, 1, 0.45f), new Vector3(4)), new Shadows(6),
            new Sky(new SkySettings { Horizon = new Vector3(0.8f, 0.88f, 0.95f), Zenith = new Vector3(0.2f, 0.48f, 0.85f) }));
    }

    private Entity Part(ModelRef mesh, Vector3 color) => world.Spawn(Transform.Identity, new Model(mesh, color));

    private void MakeRig()
    {
        string[] names = [.. Enumerable.Range(0, Count).Select(i => $"joint{i}")];
        var rest = new JointPose[Count];
        var parents = new int[Count];
        var pattern = new StepPattern[Legs];
        for (int i = 0; i < Legs; i++)
        {
            int j = i * 3;
            float side = i % 2 == 0 ? 1 : -1;
            float row = i / 2 - 1.5f;
            parents[j] = -1;
            parents[j + 1] = j;
            parents[j + 2] = j + 1;
            rest[j] = JointPose.Identity with { Position = new Vector3(row * 0.18f, 0, side * 0.15f) };
            rest[j + 1] = JointPose.Identity with { Position = new Vector3(0, 0.36f, side * 0.39f) };
            rest[j + 2] = JointPose.Identity with { Position = new Vector3(0, -0.75f, side * 0.15f) };
            pattern[i] = new StepPattern(new Vector3(row * 0.46f, 0, side * (1 - row * row * 0.09f)), (i / 2 + i) % 2 * 0.5f);
        }

        var skeleton = new Skeleton(names, parents, rest, [.. Enumerable.Repeat(Matrix4x4.Identity, Count)], Matrix4x4.Identity);
        _pose = new AnimationPose(new Rig(skeleton, []));
        _gait = new Gait(pattern);
        for (int i = 0; i < Legs; i++)
        {
            _limbs[i] = _pose.Rig.Limb(names[3 * i], names[3 * i + 1], names[3 * i + 2]);
        }
    }

    private static float Height(float x) => 0.14f * MathF.Sin(2.2f * x);

    private void Terrain()
    {
        for (int i = -36; i < 36; i++)
        {
            float x = i * 0.25f;
            float rise = Height(x + 0.25f) - Height(x);
            var tilt = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.Atan2(rise, 0.25f));
            var top = new Vector3(x + 0.125f, Height(x) + rise / 2, 0);
            var size = new Vector3(MathF.Sqrt(0.0625f + rise * rise), 0.4f, 16);
            world.Spawn(new Transform(top - Vector3.Transform(0.2f * Vector3.UnitY, tilt), tilt, size),
                new Model(ModelRef.Cube, new Vector3(0.52f, 0.41f, 0.27f) * (i % 2 == 0 ? 1 : 0.95f)));
        }
    }

    public void Update(GameTime time)
    {
        float t = (float)time.TotalSeconds * 0.75f;
        float x = -1.65f * MathF.Cos(t);
        var centre = new Vector3(x, Height(x) + 0.51f + 0.025f * MathF.Sin(28 * t), 0);
        var model = Matrix4x4.CreateTranslation(centre);
        _gait.Update(_ground, model, Vector3.UnitX * (1.65f * 0.75f * MathF.Sin(t)), time);
        for (int i = 0; i < Legs; i++)
        {
            var goal = _gait[i] - centre + 0.04f * Vector3.UnitY;
            _pose.Reach(_limbs[i], goal, new ReachOptions(Pole: goal + Vector3.UnitY * 2));
        }

        Body(centre);
        DrawLegs(centre);
        _pose.DrawSkeleton(debug, model);
        if (debug.Shows("skeleton"))
        {
            _gait.Draw(debug);
        }
    }

    private void Body(Vector3 c)
    {
        world.Get<Transform>(_body[0]) = new Transform(c, Quaternion.Identity, new Vector3(0.95f, 0.52f, 0.65f));
        world.Get<Transform>(_body[1]) = new Transform(c + 0.36f * Vector3.UnitX, Quaternion.Identity, new Vector3(0.45f, 0.38f, 0.52f));
        world.Get<Transform>(_body[2]) = Transform.At(c + new Vector3(0.54f, 0.06f, 0.1f), 0.11f);
        world.Get<Transform>(_body[3]) = Transform.At(c + new Vector3(0.54f, 0.06f, -0.1f), 0.11f);
        world.Get<Transform>(_body[4]) = Transform.At(c + new Vector3(-0.15f, 0.23f, 0), 0.14f);
    }

    private void DrawLegs(Vector3 c)
    {
        Span<JointPose> locals = stackalloc JointPose[Count];
        _pose.Evaluate(0, locals, stackalloc JointPose[Count]);
        for (int i = 0; i < Legs; i++)
        {
            var hip = locals[3 * i].Matrix * Matrix4x4.CreateTranslation(c);
            var knee = locals[3 * i + 1].Matrix * hip;
            var foot = locals[3 * i + 2].Matrix * knee;
            Link(_parts[4 * i], hip.Translation, knee.Translation, 0.066f);
            Link(_parts[4 * i + 1], knee.Translation, foot.Translation, 0.043f);
            world.Get<Transform>(_parts[4 * i + 2]) = Transform.At(knee.Translation, 0.15f);
            world.Get<Transform>(_parts[4 * i + 3]) = Transform.At(foot.Translation, 0.1f);
        }
    }

    private void Link(Entity part, Vector3 a, Vector3 b, float radius)
    {
        var direction = Vector3.Normalize(b - a);
        var axis = Vector3.Cross(Vector3.UnitY, direction);
        var turn = Quaternion.Normalize(new Quaternion(axis, 1 + direction.Y));
        world.Get<Transform>(part) = new Transform((a + b) / 2, turn, new Vector3(radius, Vector3.Distance(a, b), radius));
    }
}
