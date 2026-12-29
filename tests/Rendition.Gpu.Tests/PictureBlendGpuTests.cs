using System.Numerics;
using Super;

namespace Rendition.Gpu.Tests;

// What blends over or is laid onto the scene of a second camera: glass, particles and decals, and the parts of the frame
// that are the window's camera's alone. A split shows both cameras at once: the frame's own on the left, facing a dark
// wall, and the second on the right, facing one a hundred metres to the side.
[Collection(GpuCollection.Name)]
[Trait("Speed", "Slow")]
[Trait("Needs", "GPU")]
public sealed class PictureBlendGpuTests : IDisposable
{
    private const int Size = 540;

    private const float Left = 0.25f;

    private const float Right = 0.75f;

    private const RenderEffects Blended = RenderEffects.Materials | RenderEffects.Emissive | RenderEffects.Particles | RenderEffects.Decals;

    private static readonly Vector3 Aside = new(100f, 0f, 0f);

    private static readonly Vector4 Red = new(1f, 0f, 0f, 1f);

    private static readonly Vector4 Green = new(0f, 1f, 0f, 1f);

    private readonly GpuFixture _gpu = new(disableRayTracing: true, size: Size);
    private readonly MeshHandle _quad;
    private readonly MaterialHandle _dark;
    private readonly MaterialHandle _greenGlass;
    private readonly MaterialHandle _clearGlass;
    private readonly MaterialHandle _greenPaint;

    public PictureBlendGpuTests()
    {
        var (vertices, indices) = TestMeshes.Quad();
        var assets = _gpu.Renderer.Assets;
        _quad = assets.CreateMesh(vertices, indices);
        _dark = assets.CreateMaterial(new Material { BaseColor = new Vector4(0.05f, 0.05f, 0.05f, 1f), Roughness = 1f });
        _greenGlass = assets.CreateMaterial(new Material
        {
            BaseColor = new Vector4(0f, 0f, 0f, 0.5f), Roughness = 1f, Emissive = new Vector3(0f, 1f, 0f), Flags = MaterialFlags.Transparent,
        });
        _clearGlass = assets.CreateMaterial(new Material { BaseColor = new Vector4(0f, 0f, 0f, 0.1f), Roughness = 0f, Flags = MaterialFlags.Transparent });
        _greenPaint = assets.CreateMaterial(new Material { BaseColor = Green, Roughness = 1f });
    }

    [Fact]
    public void Glass_in_front_of_the_second_camera_shows_in_its_half_alone()
    {
        int errors = _gpu.ValidationErrors;

        var pixels = Render(View(), [Pane(_greenGlass, Aside, -3f)]);

        AssertGreen(pixels, Right);
        Assert.False(IsGreen(_gpu.Pixel(pixels, Left, 0.5f)), "The pane is out of the frame's own camera's sight.");
        Assert.Equal(errors, _gpu.ValidationErrors);
    }

    [Fact]
    public void Each_camera_sees_its_own_scene_through_glass_that_bends_it()
    {
        int errors = _gpu.ValidationErrors;
        var view = View();
        view.Extras.Particles = new[] { Puff(new Vector3(0f, 0f, -3.5f), Red), Puff(Aside + new Vector3(0f, 0f, -3.5f), Green) };

        // A pane in front of a puff takes a copy of the picture with the puff in it, one for each camera a frame.
        var pixels = Render(view, [Pane(_clearGlass, Vector3.Zero, -2f), Pane(_clearGlass, Aside, -2f)]);

        var left = _gpu.Pixel(pixels, Left, 0.5f);
        Assert.True(left.R > 2 * left.G + 20, $"The frame's own camera should see the red puff through its pane, but shows {left}.");
        AssertGreen(pixels, Right);
        Assert.Equal(errors, _gpu.ValidationErrors);
    }

    [Fact]
    public void The_nearer_of_two_puffs_covers_the_other_for_the_camera_that_sees_them_from_behind()
    {
        // Red is the nearer from where the frame's camera looks, and green from the second's, which looks back at it.
        var view = View();
        view.Extras.Particles = new[] { Puff(new Vector3(0f, 0f, -2f), Red), Puff(new Vector3(0f, 0f, -3f), Green) };
        LookFrom(ref view, new Vector3(0f, 0f, -5f), Vector3.UnitZ);

        // A dark wall behind each pair, as each camera sees it.
        var behind = Matrix4x4.CreateScale(12f, 12f, 1f);
        DrawItem wall = Pane(_dark, Vector3.Zero, 0f);
        var pixels = Render(view, [wall with { Transform = behind * Matrix4x4.CreateTranslation(0f, 0f, -8f) },
            wall with { Transform = behind * Matrix4x4.CreateRotationY(MathF.PI) * Matrix4x4.CreateTranslation(0f, 0f, 3f) }], walls: false);

        var left = _gpu.Pixel(pixels, Left, 0.5f);
        Assert.True(left.R > left.G + 20, $"The red puff is the nearer on the left, but it shows {left}.");
        var right = _gpu.Pixel(pixels, Right, 0.5f);
        Assert.True(right.G > right.R + 20, $"The green puff is the nearer on the right, but it shows {right}.");
    }

    [Fact]
    public void More_puffs_than_a_picture_first_has_room_for_all_show()
    {
        int errors = _gpu.ValidationErrors;
        var puffs = new Particle[3000];
        Array.Fill(puffs, Puff(new Vector3(0f, 500f, 0f), Red));
        // The nearest is drawn last, from the end of the buffer.
        puffs[0] = Puff(Aside + new Vector3(0f, 0f, -1f), Green);
        var view = View();
        view.Extras.Particles = puffs;

        var pixels = Render(view, []);

        AssertGreen(pixels, Right);
        Assert.Equal(errors, _gpu.ValidationErrors);
    }

    [Fact]
    public void Particles_switched_off_show_in_neither_half()
    {
        var view = View();
        view.Off |= RenderEffects.Particles;
        view.Extras.Particles = new[] { Puff(Aside + new Vector3(0f, 0f, -3f), Green) };

        var pixels = Render(view, []);

        Assert.False(IsGreen(_gpu.Pixel(pixels, Right, 0.5f)));
    }

    [Fact]
    public void A_simulated_fountain_shows_in_front_of_the_second_camera_and_goes_when_it_ends()
    {
        int errors = _gpu.ValidationErrors;
        var emitter = new ParticleEmitter(512, 2f, 0.3f).Simulated().Rate(2000f).Color(new Vector3(0f, 1f, 0f)).Glow(4f);
        var view = View();
        for (int tick = 0; tick < 30; tick++)
        {
            var list = new ParticleDrawList();
            list.Clear(1f / 60f);
            new ParticleEffect().Add(emitter).Emit(7, tick / 60f, Matrix4x4.CreateTranslation(Aside + new Vector3(0f, 0f, -3f)), 1f, list);
            view.Extras.Simulated = list.Simulated.ToArray();
            _gpu.Renderer.Render(view, Walls());
        }

        var playing = _gpu.Renderer.Capture(view, Walls(), out _, out _);
        view.Extras.Simulated = Array.Empty<SimulatedParticleDraw>();
        var ended = Render(view, []);

        AssertGreen(playing, Right);
        Assert.False(IsGreen(_gpu.Pixel(ended, Right, 0.5f)), "The fountain ended, so its last particles should be gone.");
        Assert.Equal(errors, _gpu.ValidationErrors);
    }

    [Fact]
    public void Pools_are_forgotten_after_a_frame_that_records_none()
    {
        // The trace debug view is such a frame. A picture is drawn between a frame's Upload and its Record.
        var list = new ParticleDrawList();
        list.Clear(1f / 60f);
        new ParticleEffect().Add(new ParticleEmitter(512, 2f, 0.3f).Simulated().Rate(2000f)).Emit(7, 0f, Matrix4x4.Identity, 1f, list);
        var view = View();
        var draws = list.Simulated.ToArray();
        view.Extras.Simulated = draws;
        var pools = _gpu.Renderer.FrameParts.FrameStages.BlendStage.Pools;
        _gpu.Renderer.Render(view, []);

        pools.Upload(draws);
        int afterRecord = pools.Draws.Length;
        pools.Upload(draws);
        int afterNone = pools.Draws.Length;

        Assert.Equal(1, afterRecord);
        Assert.Equal(0, afterNone);
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(1f)]
    public void A_decal_is_laid_on_the_wall_the_second_camera_sees(float normal)
    {
        int errors = _gpu.ValidationErrors;
        var view = View();
        // Its Y runs out of the wall.
        var box = Matrix4x4.CreateScale(2f, 1f, 2f) * Matrix4x4.CreateRotationX(MathF.PI / 2f) * Matrix4x4.CreateTranslation(Aside + new Vector3(0f, 0f, -4f));
        view.Extras.Decals = new[] { new DecalDraw(box, _greenPaint, new DecalBlend(1f, normal, normal)) };

        var pixels = Render(view, []);

        AssertGreen(pixels, Right);
        Assert.False(IsGreen(_gpu.Pixel(pixels, Left, 0.5f)));
        Assert.Equal(errors, _gpu.ValidationErrors);
    }

    [Fact]
    public void The_water_the_frames_camera_is_under_doesnt_tint_the_second_cameras_puffs()
    {
        var view = View();
        view.Off &= ~RenderEffects.Underwater;
        view.Extras.Particles = new[] { Puff(new Vector3(0f, 0f, -3f), Vector4.One, Particle.Sharp), Puff(Aside + new Vector3(0f, 0f, -3f), Vector4.One, Particle.Sharp) };
        var dry = Render(view, []);
        view.Weather.Water = new UnderwaterSettings { Absorption = new Vector3(2f, 0.5f, 0.1f), SurfaceHeight = 5f, ShaftDistance = 20f };

        var wet = Render(view, []);

        Assert.NotEqual(_gpu.Pixel(dry, Left, 0.5f), _gpu.Pixel(wet, Left, 0.5f));
        Assert.Equal(_gpu.Pixel(dry, Right, 0.5f), _gpu.Pixel(wet, Right, 0.5f));
    }

    [Fact]
    public void The_volume_of_fog_round_the_frames_camera_isnt_read_by_the_second()
    {
        // The second camera sees the plain fog, whether or not the frame's own sees it in a volume.
        var view = View();
        view.Off &= ~RenderEffects.Fog;
        view.Weather.Fog = new FogSettings(Density: 0.2f);
        var plain = Render(view, []);
        view.Off &= ~RenderEffects.VolumetricFog;

        var inVolume = Render(view, []);

        Assert.NotEqual(_gpu.Pixel(plain, Left, 0.5f), _gpu.Pixel(inVolume, Left, 0.5f));
        Assert.Equal(_gpu.Pixel(plain, Right, 0.5f), _gpu.Pixel(inVolume, Right, 0.5f));
    }

    [Fact]
    public unsafe void A_picture_has_no_mirror_of_its_own_so_its_uniforms_say_there_is_none()
    {
        var view = View();
        view.Off &= ~RenderEffects.PlanarReflections;
        view.Extras.ReflectionPlane = new ReflectionPlane(-1f);
        _gpu.Renderer.Render(view, Walls());

        var parts = _gpu.Renderer.FrameParts;
        int slot = _gpu.Renderer.FrameDrawer.FrameUniformWriter.LastSlot;
        var own = parts.SceneStores.Frames[slot].Uniforms.Items<Passes.FrameUniforms>(0, 1)[0];
        var picture = parts.FrameTargets.Pictures.Split.State!.Uniforms(slot).Items<Passes.FrameUniforms>(0, 1)[0];

        Assert.Equal(1f, own.SurfaceBlock.Mirror.MirrorPlane.Y);
        Assert.Equal(0f, picture.SurfaceBlock.Mirror.MirrorPlane.Y);
    }

    public void Dispose()
    {
        var assets = _gpu.Renderer.Assets;
        assets.DestroyMesh(_quad);
        foreach (var material in new[] { _dark, _greenGlass, _clearGlass, _greenPaint })
        {
            assets.DestroyMaterial(material);
        }

        _gpu.Dispose();
    }

    private static bool IsGreen((byte R, byte G, byte B) pixel) => pixel.G > 2 * pixel.R + 20 && pixel.G > 2 * pixel.B + 20;

    private void AssertGreen(byte[] pixels, float x)
    {
        var at = _gpu.Pixel(pixels, x, 0.5f);
        Assert.True(IsGreen(at), $"The pixel at {x} across should be green, but is {at}.");
    }

    // A whole puff in its own colours, half a metre across.
    private static Particle Puff(Vector3 at, Vector4 color, int flags = 0) => new()
    {
        Position = at, Size = 1.5f, Color = color, SpriteFlags = Particle.Unlit | Particle.Sharp | flags, Facing = Quaternion.Identity,
    };

    private static FrameView View()
    {
        var view = TestSky.View(Size, -Vector3.UnitZ, Vector3.Normalize(new Vector3(0.2f, 0.3f, 1f)));
        view.Off = RenderEffects.All & ~Blended;
        LookFrom(ref view, Aside, -Vector3.UnitZ);
        // The left half shows the left of the frame's own picture, so what is straight ahead is shifted to its middle.
        view.Projection = Projection.PerspectiveInfiniteReversedZ(MathF.PI / 3f, 1f, 0.1f, new Vector2(-0.5f, 0f));
        return view;
    }

    private static void LookFrom(ref FrameView view, Vector3 eye, Vector3 along) => view.Picture.Split = new SplitSettings
    {
        Edge = 0.5f, View = Matrix4x4.CreateLookAt(eye, eye + along, Vector3.UnitY), Projection = Projection.PerspectiveInfiniteReversedZ(MathF.PI / 3f, 1f, 0.1f), CameraPosition = eye,
    };

    private DrawItem Pane(MaterialHandle material, Vector3 from, float z) => new()
    {
        Mesh = _quad, IndexCount = 6, Material = material, Transform = Matrix4x4.CreateScale(2f, 2f, 1f) * Matrix4x4.CreateTranslation(from + new Vector3(0f, 0f, z)),
    };

    private DrawItem[] Walls()
    {
        return [Pane(_dark, Vector3.Zero, -4f), Pane(_dark, Aside, -4f)];
    }

    // A few frames first, so the meshes are uploaded, then the one read back.
    private byte[] Render(in FrameView view, DrawItem[] draws, bool walls = true) =>
        TestSky.Capture(_gpu, view, walls ? [.. Walls(), .. draws] : draws, 3, out _);
}
