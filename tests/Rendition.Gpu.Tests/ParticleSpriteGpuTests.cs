using System.Numerics;

namespace Rendition.Gpu.Tests;

[Collection(GpuCollection.Name)]
[Trait("Needs", "GPU")]
public sealed class ParticleSpriteGpuTests(GpuFixture gpu)
{
    [Fact]
    public void A_textured_particle_draws_the_selected_flipbook_cell()
    {
        int errors = gpu.ValidationErrors;
        var assets = gpu.Renderer.Assets;
        var texture = assets.CreateTexture(TextureData.FromPixels(2, 1, TextureKind.Linear, [255, 0, 0, 255, 0, 0, 255, 255]));
        Particle[] particles =
        [
            new Particle { Position = Vector3.Zero, Size = 0.8f, Color = Vector4.One, SpriteIndex = texture.Index + 1,
                SpriteUv = new Vector4(0f, 0f, 0.5f, 1f), SpriteFlags = 1 },
        ];
        var view = gpu.View(DebugView.None);
        view.Off = RenderEffects.All & ~RenderEffects.Particles;
        view.Extras.Particles = particles;
        var red = TestSky.Capture(gpu, view, [], 2, out int width);
        var first = TestPixels.Around(red, width, 0.5f, 0.5f);

        particles[0].SpriteUv.X = 0.5f;
        var blue = TestSky.Capture(gpu, view, [], 2, out width);
        var second = TestPixels.Around(blue, width, 0.5f, 0.5f);

        Assert.True(first.X > first.Z + 100f);
        Assert.True(second.Z > second.X + 100f);
        assets.DestroyTexture(texture);
        Assert.Equal(errors, gpu.ValidationErrors);
    }

    [Fact]
    public void A_particle_drawn_on_top_shows_through_a_wall_in_front_of_it()
    {
        int errors = gpu.ValidationErrors;
        using var wall = new TestWall(gpu, Matrix4x4.CreateScale(4f, 4f, 0.1f) * Matrix4x4.CreateTranslation(0f, 0f, 1f));
        var texture = RedAndBlue();

        var hidden = Middle(Shot(wall.Draws, Red(texture, Vector3.Zero, 0)));
        var shown = Middle(Shot(wall.Draws, Red(texture, Vector3.Zero, Particle.OnTop)));

        Assert.True(hidden.X - hidden.Z < 20f, $"Behind the wall the particle should be hidden: {TestPixels.Show(hidden)}.");
        Assert.True(shown.X > shown.Z + 100f, $"Drawn on top it should show: {TestPixels.Show(shown)}.");
        gpu.Renderer.Assets.DestroyTexture(texture);
        Assert.Equal(errors, gpu.ValidationErrors);
    }

    [Fact]
    public void A_sharp_particle_stays_whole_close_to_a_wall_where_a_soft_one_thins()
    {
        int errors = gpu.ValidationErrors;
        using var wall = TestWall.Facing(gpu);
        var texture = RedAndBlue();

        // The wall's front is a metre back and the particle 10 cm in front of it, where a soft one is a quarter solid.
        var soft = Middle(Shot(wall.Draws, Red(texture, new Vector3(0f, 0f, -0.9f), 0)));
        var sharp = Middle(Shot(wall.Draws, Red(texture, new Vector3(0f, 0f, -0.9f), Particle.Sharp)));
        var behind = Middle(Shot(wall.Draws, Red(texture, new Vector3(0f, 0f, -1.5f), Particle.Sharp)));

        Assert.True(sharp.X > sharp.Z + 100f, $"A sharp particle should be whole: {TestPixels.Show(sharp)}.");
        Assert.True(sharp.X > soft.X + 50f, $"A soft one should have thinned: {TestPixels.Show(soft)} against {TestPixels.Show(sharp)}.");
        Assert.True(behind.X - behind.Z < 20f, $"Behind the wall a sharp one is hidden: {TestPixels.Show(behind)}.");
        gpu.Renderer.Assets.DestroyTexture(texture);
        Assert.Equal(errors, gpu.ValidationErrors);
    }

    [Fact]
    public void A_flat_particle_lies_level_until_its_facing_turns_it()
    {
        int errors = gpu.ValidationErrors;
        var texture = RedAndBlue();
        var level = Red(texture, Vector3.Zero, Particle.Flat);
        level[0].SpriteUv = new Vector4(0f, 0f, 1f, 1f);
        var upright = (Particle[])level.Clone();
        upright[0].Facing = Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 2f);

        // The camera looks along the ground, so a level one is seen edge on. Stood up to face the camera,
        // its right is still the picture's right: red on the left and blue on the right.
        var edgeOn = Shot([], level);
        var facing = Shot([], upright);
        // It is a third of the picture wide, and the texture blends from red to blue across its middle.
        var left = TestPixels.Around(facing.Pixels, facing.Width, 0.38f, 0.5f);
        var right = TestPixels.Around(facing.Pixels, facing.Width, 0.62f, 0.5f);
        var missing = TestPixels.Around(edgeOn.Pixels, edgeOn.Width, 0.38f, 0.45f);
        var sky = TestPixels.Around(facing.Pixels, facing.Width, 0.1f, 0.1f);

        Assert.True(left.X > left.Z + 100f, $"The left should be red: {TestPixels.Show(left)}.");
        Assert.True(right.Z > right.X + 100f, $"The right should be blue: {TestPixels.Show(right)}.");
        TestPixels.AssertNear(sky, missing, 12f, "a level particle seen edge on");
        gpu.Renderer.Assets.DestroyTexture(texture);
        Assert.Equal(errors, gpu.ValidationErrors);
    }

    [Fact]
    public void A_ribbon_segment_shows_whichever_way_it_runs()
    {
        int errors = gpu.ValidationErrors;

        // A red strip 0.8 m wide across the middle of the picture, from one end and then from the other, as a trail runs
        // one way or the other across the screen. Both have to face the camera to be drawn.
        var rightwards = Middle(Shot([], Segment(new Vector3(-0.6f, 0f, 0f), new Vector3(1.2f, 0f, 0f))));
        var leftwards = Middle(Shot([], Segment(new Vector3(0.6f, 0f, 0f), new Vector3(-1.2f, 0f, 0f))));

        Assert.True(rightwards.X > rightwards.Z + 100f, $"A segment running right should show: {TestPixels.Show(rightwards)}.");
        Assert.True(leftwards.X > leftwards.Z + 100f, $"A segment running left should show: {TestPixels.Show(leftwards)}.");
        Assert.Equal(errors, gpu.ValidationErrors);
    }

    // One unlit, red ribbon segment from start, reaching by reach to the particle born before it, as wide at both ends.
    private static Particle[] Segment(Vector3 start, Vector3 reach) =>
    [
        new Particle { Position = start, Size = 0.8f, Color = new Vector4(1f, 0f, 0f, 1f), Stretch = reach,
            Facing = new Quaternion(0.8f, 1f, 0f, 0f), SpriteFlags = Particle.Unlit | Particle.Ribbon },
    ];

    private TextureHandle RedAndBlue() =>
        gpu.Renderer.Assets.CreateTexture(TextureData.FromPixels(2, 1, TextureKind.Linear, [255, 0, 0, 255, 0, 0, 255, 255]));

    // One unlit particle 0.8 m wide showing the texture's red half.
    private static Particle[] Red(TextureHandle texture, Vector3 at, int flags) =>
    [
        new Particle { Position = at, Size = 0.8f, Color = Vector4.One, SpriteIndex = texture.Index + 1,
            SpriteUv = new Vector4(0f, 0f, 0.5f, 1f), SpriteFlags = Particle.Unlit | flags },
    ];

    private (byte[] Pixels, int Width) Shot(DrawItem[] draws, Particle[] particles)
    {
        var view = gpu.View(DebugView.None);
        view.Off = RenderEffects.All & ~RenderEffects.Particles;
        view.Extras.Particles = particles;
        var pixels = TestSky.Capture(gpu, view, draws, 2, out int width);
        return (pixels, width);
    }

    private static Vector3 Middle((byte[] Pixels, int Width) shot) => TestPixels.Around(shot.Pixels, shot.Width, 0.5f, 0.5f);
}
