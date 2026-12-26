using System.Numerics;
using Xunit.Abstractions;

namespace Rendition.Gpu.Tests;

// The dirt on the lens, over a plain sky with every other effect but bloom off. The sky is smooth, so its glow is about
// as bright as itself, and with no tone curve the light the dirt adds can be worked out by hand.
[Collection(GpuCollection.Name)]
[Trait("Speed", "Slow")]
[Trait("Needs", "GPU")]
public sealed class LensDirtGpuTests(GpuFixture gpu, ITestOutputHelper output)
{
    private const int Size = 128;

    private static readonly Vector3 Sun = Vector3.Normalize(new Vector3(0.3f, 0.5f, 0.8f));

    private int _wide = Size;

    [Fact]
    public void Dirt_adds_the_glow_behind_its_light_parts_and_keeps_its_shape()
    {
        int errors = gpu.ValidationErrors;
        var dirt = Dirt();
        var clean = Render(new PostSettings());
        var dirty = Render(new PostSettings { Lens = new() { Dirt = new LensDirt(dirt, 0.5f) } });
        var (black, white) = (At(dirty, 0.25f), At(dirty, 0.75f));
        output.WriteLine($"Clean {TestPixels.Show(At(clean, 0.25f))} {TestPixels.Show(At(clean, 0.75f))}, dirty {TestPixels.Show(black)} {TestPixels.Show(white)}.");

        // The texture is twice as wide as the picture, so its red ends are cropped: a quarter of the way across lands on
        // its black column and three quarters on its white one. Stretched to fit, both would show some red.
        TestPixels.AssertNear(At(clean, 0.25f), black, 1f, "the sky behind clean glass");
        // Half as strong as a glow as bright as the sky: one and a half times the light.
        TestPixels.AssertNear(ToScreen(ToLinear(At(clean, 0.75f)) * 1.5f), white, 4f, "the sky behind white dirt at half strength");
        Assert.Equal(errors, gpu.ValidationErrors);
    }

    [Fact]
    public void The_bloom_switch_no_strength_and_a_destroyed_texture_each_leave_the_picture_exactly_as_it_was()
    {
        int errors = gpu.ValidationErrors;
        var dirt = Dirt();
        var dirty = new PostSettings { Lens = new() { Dirt = new LensDirt(dirt, 1f) } };
        var clean = Render(new PostSettings());

        Assert.NotEqual(clean, Render(dirty));
        Assert.Equal(clean, Render(new PostSettings { Lens = new() { Dirt = new LensDirt(dirt, 0f) } }));
        Assert.Equal(Render(new PostSettings(), RenderEffects.Bloom), Render(dirty, RenderEffects.Bloom));

        gpu.Renderer.Assets.DestroyTexture(dirt);
        Assert.Equal(clean, Render(dirty));
        Assert.Equal(errors, gpu.ValidationErrors);
    }

    // Red, black, white and red across, two high.
    private TextureHandle Dirt()
    {
        byte[] row = [255, 0, 0, 255, 0, 0, 0, 255, 255, 255, 255, 255, 255, 0, 0, 255];
        return gpu.Renderer.Assets.CreateTexture(TextureData.FromPixels(4, 2, TextureKind.Color, [.. row, .. row]));
    }

    private Vector3 At(byte[] pixels, float across) => TestPixels.Around(pixels, _wide, across, 0.5f);

    private static Vector3 ToLinear(Vector3 screen) => new(Linear(screen.X / 255f), Linear(screen.Y / 255f), Linear(screen.Z / 255f));

    private static Vector3 ToScreen(Vector3 linear) => new Vector3(Encoded(linear.X), Encoded(linear.Y), Encoded(linear.Z)) * 255f;

    private static float Linear(float c) => c <= 0.04045f ? c / 12.92f : MathF.Pow((c + 0.055f) / 1.055f, 2.4f);

    private static float Encoded(float c) => c <= 0.0031308f ? c * 12.92f : (1.055f * MathF.Pow(c, 1f / 2.4f)) - 0.055f;

    private byte[] Render(in PostSettings post, RenderEffects off = RenderEffects.None)
    {
        var view = TestSky.View(Size, new Vector3(0f, 0.3f, -1f), Sun) with
        {
            Picture = new PictureSettings { Post = post with { Tonemapper = Tonemapper.None, Exposure = -1f } },
            Off = off | (RenderEffects.All & ~RenderEffects.Bloom),
        };
        return TestSky.Capture(gpu, view, [], 2, out _wide);
    }
}
