using System.Numerics;
using Super;

/// <summary>A vertical mirror and chrome spheres facing illuminated strips behind the camera.</summary>
public sealed class MirrorRoom(World world, Content content, Graphics graphics, Input input) : IGame
{
    private Entity _moving;

    public void Load()
    {
        graphics.Lighting.RayReflections = Environment.GetEnvironmentVariable("ALLEY_RAYS") != "0";
        world.Spawn(new Camera(new Vector3(0f, 1.38f, 5f), new Vector3(0f, 1.18f, 0f), 0.72f));
        world.Spawn(new Finish(new PostSettings { AutoExposure = false, Exposure = 1f, Bloom = 0.07f }));
        world.Spawn(new Sky(new SkySettings { Zenith = new Vector3(0.08f, 0.12f, 0.24f), Horizon = new Vector3(0.25f, 0.3f, 0.4f), Brightness = 0.3f }));
        var metal = new Surface { Color = new Vector3(0.94f), Metallic = 1f, Roughness = 0.055f };
        var stone = new Surface { Color = new Vector3(0.095f, 0.11f, 0.15f), Roughness = 0.52f };
        Box(new(0f, -0.05f, 0f), new(16f, 0.1f, 18f), stone);
        Box(new(0f, 1.5f, -0.25f), new(13f, 6f, 0.1f), stone);
        Box(new(0f, 1.55f, -0.1f), new(4.6f, 2.45f, 0.12f), metal);
        var warm = new Vector3(8f, 1.2f, 0.22f);
        var cool = new Vector3(0.1f, 3.2f, 7f);
        for (int side = -1; side <= 1; side += 2)
        {
            var glow = side < 0 ? warm : cool;
            world.Spawn(new PointLight(new Vector3(side * 2.3f, 1.8f, 1.6f), glow * 0.6f, 5f));
            Box(new(side * 2.42f, 1.55f, 0f), new(0.035f, 2.45f, 0.035f), new Surface { Emissive = glow });
            var sphere = content.Mesh(Shapes.Sphere(0.52f, 96, 48, metal));
            world.Spawn(Transform.At(new Vector3(side * 1.35f, 0.52f, 1.45f)), new Model(sphere));
            for (int i = 0; i < 5; i++)
            {
                Box(new(side * (1.3f + i * 0.54f), 1.8f, 6f), new(0.16f, 3.4f, 0.08f),
                    new Surface { Emissive = glow });
            }
        }

        _moving = Box(new(0f, 2.2f, 6f), new(1f, 1f, 0.12f), new Surface { Emissive = new Vector3(4f) });
    }

    public void Update(GameTime time)
    {
        if (input.Pressed(Key.R))
        {
            graphics.Lighting.RayReflections = !graphics.Lighting.RayReflections;
        }

        float t = (float)time.TotalSeconds;
        world.Get<Transform>(_moving) = new Transform(new Vector3(MathF.Sin(t) * 0.45f, 2.2f, 6f),
            Quaternion.CreateFromAxisAngle(Vector3.UnitZ, t * 0.6f), Vector3.One);
    }

    private Entity Box(Vector3 at, Vector3 size, Surface surface) =>
        world.Spawn(Transform.At(at), new Model(content.Mesh(Shapes.Box(size, surface: surface))));
}
