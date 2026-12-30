using System.Numerics;

namespace Rendition.Gpu.Tests;

/// <summary>
/// A scene for the live light probe tests: its draws, its point and spot lights and the radiance of its sky, and for a
/// few its suns and the water the camera is under. The sky is an environment of that radiance all the way round, seen
/// at <paramref name="SkyIntensity"/>, so it reaches the probes where they see nothing, as it lights a surface no probe
/// can tell about. The intensity is 0 unless the scene says, so a scene made without the test's environment (see
/// LiveProbeTestBase's ProbeRenderer.Scene) has no sky at all. <paramref name="Background"/> is the plain colour the view
/// shows behind the scene, which the probes do not see.
/// </summary>
internal sealed record ProbeScene(
    DrawItem[] Draws,
    LocalLight[] Lights,
    Vector3 Sky,
    DirectionalLight[]? Suns = null,
    UnderwaterSettings Water = default,
    float SkyIntensity = 0f,
    Vector3 Background = default);

/// <summary>
/// Scenes made of flat quads from <see cref="TestMeshes.Quad"/>, for the live light probe tests. No surface lies on a
/// plane of probes: the finest cascade's probes are 0.5 m apart from the origin, so walls sit at 1.1 m or 1.55 m and
/// floors at -0.05 m, a little off every probe.
/// </summary>
internal static class ProbeScenes
{
    /// <summary>
    /// A white floor 8 m square just below y = 0, a wall 4 m long and 3 m high at x = 1.1 facing -x, in red or white,
    /// and one light at (0, 1.5, 0) with a range of 6 m: a point light, or a 30° spot aimed straight down at the
    /// origin. The sky is black.
    /// </summary>
    public static ProbeScene RedWall(GpuFixture gpu, bool lightIsSpot, bool wallIsWhite = false)
    {
        var quad = Quad(gpu);
        var white = gpu.Renderer.Assets.CreateMaterial(new Material { BaseColor = new Vector4(0.8f, 0.8f, 0.8f, 1f), Roughness = 1f });
        var wall = wallIsWhite
            ? white
            : gpu.Renderer.Assets.CreateMaterial(new Material { BaseColor = new Vector4(0.8f, 0.02f, 0.02f, 1f), Roughness = 1f });

        DrawItem[] draws =
        [
            Face(quad, white, new Vector3(0f, -0.05f, 0f), Vector3.UnitY, -Vector3.UnitZ, 8f, 8f),
            Face(quad, wall, new Vector3(1.1f, 1.5f, 0f), -Vector3.UnitX, Vector3.UnitY, 4f, 3f),
        ];

        var light = new LocalLight
        {
            Key = 1,
            Position = new Vector3(0f, 1.5f, 0f),
            Radiance = new Vector3(5f),
            Range = 6f,
        };
        if (lightIsSpot)
        {
            light.Direction = -Vector3.UnitY;
            light.InnerAngle = 25f * MathF.PI / 180f;
            light.OuterAngle = 30f * MathF.PI / 180f;
        }

        return new ProbeScene(draws, [light], Vector3.Zero);
    }

    /// <summary>
    /// <see cref="RedWall"/> with its point light and a white wall drawn with a red <see cref="DrawItem.Tint"/>, so only
    /// the tint can make the wall red.
    /// </summary>
    public static ProbeScene TintedWall(GpuFixture gpu)
    {
        var scene = RedWall(gpu, lightIsSpot: false, wallIsWhite: true);
        var draws = scene.Draws.ToArray();
        draws[1].Tint = new Vector3(1f, 0.025f, 0.025f);
        return scene with { Draws = draws };
    }

    /// <summary>
    /// <see cref="RedWall"/> with its point light and a red wall whose opacity, 0 everywhere, is under its cutoff, so
    /// the wall is cut away whole and only the floor is left.
    /// </summary>
    public static ProbeScene CutAwayWall(GpuFixture gpu)
    {
        var scene = RedWall(gpu, lightIsSpot: false);
        var draws = scene.Draws.ToArray();
        draws[1].Material = gpu.Renderer.Assets.CreateMaterial(new Material
        {
            BaseColor = new Vector4(0.8f, 0.02f, 0.02f, 0f), Roughness = 1f, AlphaCutoff = 0.5f,
        });
        return scene with { Draws = draws };
    }

    /// <summary>
    /// <paramref name="scene"/> with <paramref name="count"/> white squares 5 cm across lying on its floor, in rows of
    /// 40, for a scene of many draws.
    /// </summary>
    public static ProbeScene Pebbles(ProbeScene scene, int count)
    {
        var floor = scene.Draws[0];
        var pebbles = new DrawItem[count];
        for (int i = 0; i < count; i++)
        {
            var at = new Vector3(-3f + (i % 40) * 0.15f, -0.04f, -3f + (i / 40) * 0.15f);
            pebbles[i] = Face(floor.Mesh, floor.Material, at, Vector3.UnitY, -Vector3.UnitZ, 0.05f, 0.05f);
        }

        return scene with { Draws = [.. scene.Draws, .. pebbles] };
    }

    /// <summary>
    /// <see cref="Pebbles"/>, but each pebble in a grey of its own material, so a capture can't draw two of them in one
    /// batch and every probe makes about <paramref name="count"/> draws.
    /// </summary>
    public static ProbeScene MottledPebbles(GpuFixture gpu, ProbeScene scene, int count)
    {
        var pebbles = Pebbles(scene, count);
        var draws = pebbles.Draws;
        for (int i = scene.Draws.Length; i < draws.Length; i++)
        {
            float grey = 0.3f + 0.5f * (i % count) / count;
            draws[i].Material = gpu.Renderer.Assets.CreateMaterial(new Material { BaseColor = new Vector4(grey, grey, grey, 1f), Roughness = 1f });
        }

        return pebbles;
    }

    /// <summary>
    /// <see cref="RedWall"/> with its point light, and a blue glass pane as big as the wall at x = 0.9, between the wall
    /// and the probes at x = 0.5, facing them. Probes leave glass out, so they should read as if it weren't there.
    /// </summary>
    public static ProbeScene RedWallBehindGlass(GpuFixture gpu)
    {
        var scene = RedWall(gpu, lightIsSpot: false);
        var glass = gpu.Renderer.Assets.CreateMaterial(new Material
        {
            BaseColor = new Vector4(0.1f, 0.2f, 0.9f, 0.6f),
            Roughness = 0.1f,
            Flags = MaterialFlags.Transparent,
        });
        var pane = Face(scene.Draws[0].Mesh, glass, new Vector3(0.9f, 1.5f, 0f), -Vector3.UnitX, Vector3.UnitY, 4f, 3f);
        return scene with { Draws = [.. scene.Draws, pane] };
    }

    /// <summary>
    /// A white floor 8 m square just below y = 0 and a point light at (0, 1.5, 0) that casts shadows, with a pane
    /// 1.2 m square at y = 0.9 between them: none, white and solid, or blue glass. The sky is black.
    /// </summary>
    public static ProbeScene ShadedFloor(GpuFixture gpu, Pane pane)
    {
        var quad = Quad(gpu);
        var white = gpu.Renderer.Assets.CreateMaterial(new Material { BaseColor = new Vector4(0.8f, 0.8f, 0.8f, 1f), Roughness = 1f });
        var draws = new List<DrawItem> { Face(quad, white, new Vector3(0f, -0.05f, 0f), Vector3.UnitY, -Vector3.UnitZ, 8f, 8f) };
        if (pane != Pane.None)
        {
            // Two-sided, so the probes below see its underside rather than taking themselves to be inside something.
            var material = gpu.Renderer.Assets.CreateMaterial(pane == Pane.Solid
                ? new Material { BaseColor = new Vector4(0.8f, 0.8f, 0.8f, 1f), Roughness = 1f, Flags = MaterialFlags.TwoSided }
                : new Material
                {
                    BaseColor = new Vector4(0.1f, 0.2f, 0.9f, 0.6f),
                    Roughness = 0.1f,
                    Flags = MaterialFlags.Transparent | MaterialFlags.TwoSided,
                });
            draws.Add(Face(quad, material, new Vector3(0.05f, 0.9f, 0.05f), Vector3.UnitY, -Vector3.UnitZ, 1.2f, 1.2f));
        }

        var light = new LocalLight
        {
            Key = 1,
            Position = new Vector3(0f, 1.5f, 0f),
            Radiance = new Vector3(5f),
            Range = 6f,
            CastsShadow = true,
        };

        return new ProbeScene([.. draws], [light], Vector3.Zero);
    }

    /// <summary>
    /// A white floor 8 m square just below y = 0 and a point light that casts shadows at (0, 1.5, 3), behind the tests'
    /// camera, which looks towards -z from the origin. Its range of 3 m stops short of the view, which starts 0.1 m in
    /// front of the camera, so the light is out of view and gets no shadow tile, yet it reaches the floor round
    /// (0, 0, 1). With <paramref name="walled"/>, a solid wall 8 m wide and 4 m high at z = 1.55 stands between it and
    /// that floor. The sky is black.
    /// </summary>
    public static ProbeScene LightBehindWall(GpuFixture gpu, bool walled)
    {
        var quad = Quad(gpu);
        var white = gpu.Renderer.Assets.CreateMaterial(new Material { BaseColor = new Vector4(0.8f, 0.8f, 0.8f, 1f), Roughness = 1f });
        var draws = new List<DrawItem> { Face(quad, white, new Vector3(0f, -0.05f, 0f), Vector3.UnitY, -Vector3.UnitZ, 8f, 8f) };
        if (walled)
        {
            // Two-sided, so it blocks the light from either side.
            var wall = gpu.Renderer.Assets.CreateMaterial(
                new Material { BaseColor = new Vector4(0.8f, 0.8f, 0.8f, 1f), Roughness = 1f, Flags = MaterialFlags.TwoSided });
            draws.Add(Face(quad, wall, new Vector3(0f, 1.9f, 1.55f), -Vector3.UnitZ, Vector3.UnitY, 8f, 4f));
        }

        var light = new LocalLight
        {
            Key = 1,
            Position = new Vector3(0f, 1.5f, 3f),
            Radiance = new Vector3(20f),
            Range = 3f,
            CastsShadow = true,
        };

        return new ProbeScene([.. draws], [light], Vector3.Zero);
    }

    /// <summary>What lies between the light and the floor in <see cref="ShadedFloor"/>.</summary>
    public enum Pane
    {
        None,
        Solid,
        Glass,
    }

    /// <summary>
    /// A white floor 8 m square just below y = 0, lit by a sun straight overhead that casts no shadow, under a black
    /// sky. With <paramref name="underwater"/>, the floor lies 5 m under a surface whose water swallows red far faster
    /// than blue. With <paramref name="sunShadows"/>, the sun casts shadows after all.
    /// </summary>
    public static ProbeScene SunlitFloor(GpuFixture gpu, bool underwater, bool sunShadows = false)
    {
        var quad = Quad(gpu);
        var white = gpu.Renderer.Assets.CreateMaterial(new Material { BaseColor = new Vector4(0.8f, 0.8f, 0.8f, 1f), Roughness = 1f });
        var floor = Face(quad, white, new Vector3(0f, -0.05f, 0f), Vector3.UnitY, -Vector3.UnitZ, 8f, 8f);
        var sun = new DirectionalLight { Direction = Vector3.UnitY, Radiance = new Vector3(3f), CastsShadow = sunShadows };
        var water = underwater
            ? new UnderwaterSettings { Absorption = new Vector3(0.45f, 0.07f, 0.04f), SurfaceHeight = 5f }
            : default;

        return new ProbeScene([floor], [], Vector3.Zero, [sun], water);
    }

    /// <summary>
    /// <paramref name="scene"/> with a square 3 m across whose mesh stands 20 m to the side, and whose vertex part moves
    /// it to 1.5 m above the origin.
    /// </summary>
    public static ProbeScene WithMovedSquare(GpuFixture gpu, ProbeScene scene)
    {
        string folder = Path.Combine(Path.GetTempPath(), "rendition-probe-vertex-" + Guid.NewGuid().ToString("N"));
        var (fragment, part) = SurfaceVertexGpuTests.Compile(folder, withChannels: false, "shaderParameter(0).xyz");
        Directory.Delete(folder, recursive: true);
        var surface = new Material { BaseColor = Vector4.One, Roughness = 1f, Flags = MaterialFlags.TwoSided };
        surface.Custom.Shader = gpu.Renderer.Assets.CreateSurfaceShader(fragment, null, part);
        surface.Custom.Parameters[0] = new Vector4(-20f, 0f, 0f, 0f);
        var material = gpu.Renderer.Assets.CreateMaterial(surface);
        var square = Face(scene.Draws[0].Mesh, material, new Vector3(20f, 1.5f, 0f), Vector3.UnitY, -Vector3.UnitZ, 3f, 3f);
        return scene with { Draws = [.. scene.Draws, square] };
    }

    /// <summary>A closed white box from -1.1 to 1.1 on every axis, its six faces facing in, under a sky of radiance 4.</summary>
    public static ProbeScene ClosedBox(GpuFixture gpu) => Box(gpu, facingIn: true);

    /// <summary>The same box with its faces facing out: a solid block, whose inside no probe should use.</summary>
    public static ProbeScene SolidBox(GpuFixture gpu) => Box(gpu, facingIn: false);

    /// <summary>
    /// The closed box with walls of albedo 0.02, nearly black however they are lit, so what fog in it adds to the
    /// picture is the fog's own light. Its background is as bright as its sky, since fog takes its sky light from the
    /// background where the view shows no environment.
    /// </summary>
    public static ProbeScene DarkClosedBox(GpuFixture gpu) =>
        Box(gpu, facingIn: true, albedo: 0.02f) with { Background = new Vector3(4f) };

    /// <summary>
    /// A white room 3.1 m wide and high, from -1.55 to 1.55 across and -0.05 to 3.05 up, with its faces facing in.
    /// The wall at +z starts 1 m up, which leaves an opening below it. One point light at (0, 2, 0); the sky is black.
    /// </summary>
    public static ProbeScene WhiteRoom(GpuFixture gpu)
    {
        var quad = Quad(gpu);
        var white = gpu.Renderer.Assets.CreateMaterial(new Material { BaseColor = new Vector4(0.9f, 0.9f, 0.9f, 1f), Roughness = 1f });

        const float half = 1.55f;
        const float bottom = -0.05f;
        const float top = 3.05f;
        const float height = top - bottom;
        const float middle = (top + bottom) * 0.5f;
        const float side = 2f * half;

        DrawItem[] draws =
        [
            Face(quad, white, new Vector3(0f, bottom, 0f), Vector3.UnitY, -Vector3.UnitZ, side, side),
            Face(quad, white, new Vector3(0f, top, 0f), -Vector3.UnitY, Vector3.UnitZ, side, side),
            Face(quad, white, new Vector3(-half, middle, 0f), Vector3.UnitX, Vector3.UnitY, side, height),
            Face(quad, white, new Vector3(half, middle, 0f), -Vector3.UnitX, Vector3.UnitY, side, height),
            Face(quad, white, new Vector3(0f, middle, -half), Vector3.UnitZ, Vector3.UnitY, side, height),
            // The +z wall runs from 1 m up to the ceiling, so light leaves through the gap under it.
            Face(quad, white, new Vector3(0f, (1f + top) * 0.5f, half), -Vector3.UnitZ, Vector3.UnitY, side, top - 1f),
        ];

        var light = new LocalLight
        {
            Key = 1,
            Position = new Vector3(0f, 2f, 0f),
            Radiance = new Vector3(5f),
            Range = 8f,
        };

        return new ProbeScene(draws, [light], Vector3.Zero);
    }

    /// <summary>
    /// A dark closed room the size of <see cref="WhiteRoom"/>, with walls of albedo 0.2 and no light, lit only by a
    /// bright emissive square 0.95 m wide just under the middle of the ceiling, facing down. From the probe at
    /// (0, 1.5, 0) the square covers about 3% of the sphere, so each traced update sees it with only about four of its
    /// 128 rays. The sky is black.
    /// </summary>
    public static ProbeScene DarkRoomWithEmitter(GpuFixture gpu)
    {
        var quad = Quad(gpu);
        var dark = gpu.Renderer.Assets.CreateMaterial(new Material { BaseColor = new Vector4(0.2f, 0.2f, 0.2f, 1f), Roughness = 1f });
        var lamp = gpu.Renderer.Assets.CreateMaterial(new Material
        {
            BaseColor = new Vector4(0f, 0f, 0f, 1f),
            Roughness = 1f,
            Emissive = new Vector3(20f),
        });

        const float half = 1.55f;
        const float bottom = -0.05f;
        const float top = 3.05f;
        const float height = top - bottom;
        const float middle = (top + bottom) * 0.5f;
        const float side = 2f * half;

        DrawItem[] draws =
        [
            Face(quad, dark, new Vector3(0f, bottom, 0f), Vector3.UnitY, -Vector3.UnitZ, side, side),
            Face(quad, dark, new Vector3(0f, top, 0f), -Vector3.UnitY, Vector3.UnitZ, side, side),
            Face(quad, dark, new Vector3(-half, middle, 0f), Vector3.UnitX, Vector3.UnitY, side, height),
            Face(quad, dark, new Vector3(half, middle, 0f), -Vector3.UnitX, Vector3.UnitY, side, height),
            Face(quad, dark, new Vector3(0f, middle, -half), Vector3.UnitZ, Vector3.UnitY, side, height),
            Face(quad, dark, new Vector3(0f, middle, half), -Vector3.UnitZ, Vector3.UnitY, side, height),
            Face(quad, lamp, new Vector3(0f, 3.0f, 0f), -Vector3.UnitY, Vector3.UnitZ, 0.95f, 0.95f),
        ];

        return new ProbeScene(draws, [], Vector3.Zero);
    }

    private static ProbeScene Box(GpuFixture gpu, bool facingIn, float albedo = 0.8f)
    {
        var quad = Quad(gpu);
        var white = gpu.Renderer.Assets.CreateMaterial(new Material { BaseColor = new Vector4(albedo, albedo, albedo, 1f), Roughness = 1f });

        const float half = 1.1f;
        const float size = 2f * half;
        float sign = facingIn ? -1f : 1f;

        DrawItem[] draws =
        [
            Face(quad, white, new Vector3(half, 0f, 0f), sign * Vector3.UnitX, Vector3.UnitY, size, size),
            Face(quad, white, new Vector3(-half, 0f, 0f), -sign * Vector3.UnitX, Vector3.UnitY, size, size),
            Face(quad, white, new Vector3(0f, half, 0f), sign * Vector3.UnitY, Vector3.UnitZ, size, size),
            Face(quad, white, new Vector3(0f, -half, 0f), -sign * Vector3.UnitY, Vector3.UnitZ, size, size),
            Face(quad, white, new Vector3(0f, 0f, half), sign * Vector3.UnitZ, Vector3.UnitY, size, size),
            Face(quad, white, new Vector3(0f, 0f, -half), -sign * Vector3.UnitZ, Vector3.UnitY, size, size),
        ];

        return new ProbeScene(draws, [], new Vector3(4f), SkyIntensity: 1f);
    }

    private static MeshHandle Quad(GpuFixture gpu)
    {
        var (vertices, indices) = TestMeshes.Quad();
        return gpu.Renderer.Assets.CreateMesh(vertices, indices);
    }

    // The unit quad scaled to width by height, turned so its front faces along normal with its top towards up, and
    // centred on center.
    private static DrawItem Face(
        MeshHandle quad, MaterialHandle material, Vector3 center, Vector3 normal, Vector3 up, float width, float height)
    {
        var right = Vector3.Cross(up, normal);
        var transform = new Matrix4x4(
            right.X * width, right.Y * width, right.Z * width, 0f,
            up.X * height, up.Y * height, up.Z * height, 0f,
            normal.X, normal.Y, normal.Z, 0f,
            center.X, center.Y, center.Z, 1f);

        return new DrawItem
        {
            Mesh = quad,
            FirstIndex = 0,
            IndexCount = 6,
            Material = material,
            Transform = transform,
        };
    }
}
