using System.Numerics;
using Xunit.Abstractions;

namespace Rendition.Gpu.Tests;

// Motion blur, read across the edge of a grey wall that covers the right half of the picture, five metres away in
// front of the sky. Every effect but motion blur is off, so the edge is the one step in the picture and a blur shows
// as a softer step. A wall sliding sideways blurs its edge into a ramp about eight pixels wide at the default shutter.
[Collection(GpuCollection.Name)]
[Trait("Speed", "Slow")]
[Trait("Needs", "GPU")]
public sealed class MotionBlurGpuTests(GpuFixture gpu, ITestOutputHelper output)
{
    private const int Size = 256;
    private const float Slide = 0.6f; // Metres a frame.

    private int _wide = Size;

    [Fact]
    public void A_wall_sliding_sideways_blurs_its_edge()
    {
        int errors = gpu.ValidationErrors;
        using var wall = TestWall.RightHalf(gpu);

        float still = Step(Render(wall, 0f));
        float sliding = Step(Render(wall, Slide));
        output.WriteLine($"The edge steps by {still:F1} still and {sliding:F1} sliding.");

        Assert.True(still > 15f, $"The still wall's edge stepped by only {still:F1}.");
        Assert.True(sliding < still * 0.6f, $"Sliding, the edge stepped by {sliding:F1}, against {still:F1} still.");
        Assert.Equal(errors, gpu.ValidationErrors);
    }

    [Fact]
    public void A_still_wall_looks_the_same_with_motion_blur_on_and_off()
    {
        int errors = gpu.ValidationErrors;
        using var wall = TestWall.RightHalf(gpu);

        var on = Render(wall, 0f);
        var off = Render(wall, 0f, RenderEffects.MotionBlur);

        foreach (float across in (float[])[0.3f, 0.48f, 0.5f, 0.52f, 0.7f])
        {
            TestPixels.AssertNear(Near(off, across), Near(on, across), 1f, $"the still picture at {across}");
        }

        Assert.Equal(errors, gpu.ValidationErrors);
    }

    [Fact]
    public void A_sliding_wall_keeps_its_edge_with_the_motion_blur_switch_off()
    {
        int errors = gpu.ValidationErrors;
        using var wall = TestWall.RightHalf(gpu);

        float still = Step(Render(wall, 0f));
        float off = Step(Render(wall, Slide, RenderEffects.MotionBlur));
        output.WriteLine($"The edge steps by {still:F1} still and {off:F1} sliding with the switch off.");

        Assert.True(MathF.Abs(off - still) <= 3f, $"With the switch off the sliding edge stepped by {off:F1}, not {still:F1}.");
        Assert.Equal(errors, gpu.ValidationErrors);
    }

    [Fact]
    public void A_cut_shows_a_sliding_wall_without_blur()
    {
        int errors = gpu.ValidationErrors;
        using var wall = TestWall.RightHalf(gpu);

        float still = Step(Render(wall, 0f));
        float cut = Step(Render(wall, Slide, cut: true));
        output.WriteLine($"The edge steps by {still:F1} still and {cut:F1} sliding into a cut.");

        Assert.True(MathF.Abs(cut - still) <= 3f, $"On a cut the sliding edge stepped by {cut:F1}, not {still:F1}.");
        Assert.Equal(errors, gpu.ValidationErrors);
    }

    [Fact]
    public void A_still_wall_in_front_keeps_its_edge_over_a_sliding_one_behind()
    {
        int errors = gpu.ValidationErrors;
        using var front = TestWall.RightHalf(gpu);
        // A dark wall across the whole picture, ten metres away, sliding behind the grey one.
        using var back = new TestWall(gpu, Matrix4x4.CreateScale(60f, 60f, 0.1f) * Matrix4x4.CreateTranslation(0f, 0f, -10f));
        var dark = gpu.Renderer.Assets.CreateMaterial(new Material { BaseColor = new Vector4(0.05f, 0.05f, 0.05f, 1f) });
        back.Draws[0].Material = dark;

        var sharp = RenderBehind(front, back, RenderEffects.MotionBlur);
        var blurred = RenderBehind(front, back, RenderEffects.None);
        gpu.Renderer.Assets.DestroyMaterial(dark);
        var sharpFront = Pixel(sharp, Size / 2 + 2);
        var blurredFront = Pixel(blurred, Size / 2 + 2);
        output.WriteLine($"Just inside its edge the front wall is {TestPixels.Show(sharpFront)} without blur and {TestPixels.Show(blurredFront)} with it.");

        TestPixels.AssertNear(sharpFront, blurredFront, 3f, "the still wall just inside its edge");
        Assert.Equal(errors, gpu.ValidationErrors);
    }

    // How far the brightness steps across the wall's edge, half way down, three pixels either side of it, inside
    // the ramp a sliding wall blurs it to.
    private float Step(byte[] pixels) =>
        MathF.Abs(TestPixels.Brightness(Pixel(pixels, Size / 2 - 3)) - TestPixels.Brightness(Pixel(pixels, Size / 2 + 3)));

    // The two by two pixels just left of and above a pixel half way down, counted across.
    private Vector3 Pixel(byte[] pixels, int across) => TestPixels.Mean(pixels, _wide, across, _wide / 2, 1);

    // The mean of a few pixels round a place given as parts of the picture across, half way down.
    private Vector3 Near(byte[] pixels, float across) =>
        TestPixels.Mean(pixels, _wide, (int)(across * _wide), _wide / 2, 2);

    // Three frames with the wall sliding right by slide metres a frame, then the one read back with its edge in the
    // middle, with every effect but motion blur off.
    private byte[] Render(TestWall wall, float slide, RenderEffects off = RenderEffects.None, bool cut = false)
    {
        var view = View(off);
        var placed = wall.Draws[0].Transform;
        var draws = wall.Draws;
        draws[0].Key = 1;
        for (int frame = -3; frame < 0; frame++)
        {
            draws[0].Transform = placed * Matrix4x4.CreateTranslation(slide * frame, 0f, 0f);
            gpu.Renderer.Render(view, draws);
        }

        draws[0].Transform = placed;
        var shown = cut ? view with { Picture = view.Picture with { Transition = view.Picture.Transition with { Cut = true } } } : view;
        var pixels = gpu.Renderer.Capture(shown, draws, out int width, out _);
        _wide = width;
        return pixels;
    }

    // The still front wall and the back wall sliding behind it, the same way, with materials on for the back wall's colour.
    private byte[] RenderBehind(TestWall front, TestWall back, RenderEffects off)
    {
        var view = View(off);
        view.Off &= ~RenderEffects.Materials;
        var placed = back.Draws[0].Transform;
        DrawItem[] draws = [front.Draws[0] with { Key = 1 }, back.Draws[0] with { Key = 2 }];
        for (int frame = -3; frame < 0; frame++)
        {
            draws[1].Transform = placed * Matrix4x4.CreateTranslation(Slide * 2f * frame, 0f, 0f);
            gpu.Renderer.Render(view, draws);
        }

        draws[1].Transform = placed;
        var pixels = gpu.Renderer.Capture(view, draws, out int width, out _);
        _wide = width;
        return pixels;
    }

    private static FrameView View(RenderEffects off) =>
        TestSky.View(Size, -Vector3.UnitZ, Vector3.Normalize(new Vector3(0.3f, 0.5f, 0.8f))) with
        {
            Off = off | (RenderEffects.All & ~RenderEffects.MotionBlur),
        };
}
