using System.Numerics;
using Xunit.Abstractions;

namespace Rendition.Gpu.Tests;

// Depth of field and the tilt-shift look, read across the edge of a grey wall that covers the right half of the
// picture, five metres away in front of the sky. Every effect but depth of field is off, so the edge is the one
// step in the picture and a blur shows as a softer step.
[Collection(GpuCollection.Name)]
[Trait("Speed", "Slow")]
[Trait("Needs", "GPU")]
public sealed class DepthOfFieldGpuTests(GpuFixture gpu, ITestOutputHelper output)
{
    private const int Size = 256;

    // A tilt-shift whose band is the middle fifth of the picture, blurring hard at the top and bottom.
    private static readonly LensSettings Tilted = new() { TiltShift = new TiltShiftSettings { Blur = 0.06f } };

    private int _wide = Size;

    [Fact]
    public void A_tilt_shift_keeps_its_band_sharp_and_blurs_the_top_and_bottom()
    {
        int errors = gpu.ValidationErrors;
        using var wall = TestWall.RightHalf(gpu);

        var sharp = Render(default, wall.Draws);
        var tilted = Render(Tilted, wall.Draws);
        // The sky changes with height, so each row's edge is read against the same row of the sharp picture.
        float[] rows = [0.1f, 0.5f, 0.9f];
        var plain = rows.Select(row => Step(sharp, row)).ToArray();
        var blurred = rows.Select(row => Step(tilted, row)).ToArray();
        output.WriteLine($"The edge steps by {plain[0]:F1}, {plain[1]:F1} and {plain[2]:F1} sharp at the top, middle and bottom; {blurred[0]:F1}, {blurred[1]:F1} and {blurred[2]:F1} tilted.");

        Assert.True(plain.All(step => step > 15f), "Without a lens the wall's edge hardly stepped.");
        Assert.True(MathF.Abs(blurred[1] - plain[1]) <= 3f, $"In the band the edge stepped by {blurred[1]:F1}, not the {plain[1]:F1} of a sharp picture.");
        Assert.True(blurred[0] < plain[0] * 0.6f, $"At the top the edge stepped by {blurred[0]:F1}, against {plain[0]:F1} sharp.");
        Assert.True(blurred[2] < plain[2] * 0.6f, $"At the bottom the edge stepped by {blurred[2]:F1}, against {plain[2]:F1} sharp.");
        Assert.Equal(errors, gpu.ValidationErrors);
    }

    [Fact]
    public void A_tilt_shift_is_off_with_the_depth_of_field_switch()
    {
        int errors = gpu.ValidationErrors;
        using var wall = TestWall.RightHalf(gpu);

        float sharp = Step(Render(default, wall.Draws), 0.1f);
        float off = Step(Render(Tilted, wall.Draws, RenderEffects.DepthOfField), 0.1f);
        output.WriteLine($"At the top the edge steps by {sharp:F1} sharp and {off:F1} tilted with the switch off.");

        Assert.True(MathF.Abs(off - sharp) <= 3f, $"With the switch off the tilt-shift moved the top's edge from {sharp:F1} to {off:F1}.");
        Assert.Equal(errors, gpu.ValidationErrors);
    }

    [Fact]
    public void A_wall_in_focus_keeps_its_edge_while_the_sky_behind_it_blurs()
    {
        int errors = gpu.ValidationErrors;
        using var wall = TestWall.RightHalf(gpu);

        // Low in the picture, where the sky is brightest against the wall. A 135 mm lens at f/1.4 blurs the sky
        // about nine pixels wide either way, well past the place read a few pixels inside the wall's edge.
        var lens = new LensSettings { FocusDistance = 5f, Aperture = 1.4f, FocalLength = 135f };
        var plainWall = Near(Render(default, wall.Draws), 0.515f, 0.9f);
        var focusedWall = Near(Render(lens, wall.Draws), 0.515f, 0.9f);
        var missedWall = Near(Render(lens with { FocusDistance = 1f }, wall.Draws), 0.515f, 0.9f);
        output.WriteLine($"Just inside its edge the wall is {TestPixels.Show(plainWall)} sharp, {TestPixels.Show(focusedWall)} focused on it and {TestPixels.Show(missedWall)} focused in front of it.");

        // The sky beyond is far out of focus, but it mustn't spread over the sharp wall in front of it as a halo.
        TestPixels.AssertNear(plainWall, focusedWall, 3f, "the wall just inside its edge");
        // With the wall out of focus too, its edge does blur there, so the place is near enough to show a halo.
        float moved = MathF.Abs(TestPixels.Brightness(missedWall) - TestPixels.Brightness(plainWall));
        Assert.True(moved > 6f, $"Focused in front of the wall its edge moved by only {moved:F1}.");
        Assert.Equal(errors, gpu.ValidationErrors);
    }

    // How far the brightness steps across the wall's edge, at a height given as a part of the picture from the top.
    private float Step(byte[] pixels, float down) =>
        MathF.Abs(TestPixels.Brightness(Near(pixels, 0.48f, down)) - TestPixels.Brightness(Near(pixels, 0.52f, down)));

    // The mean of a few pixels round a place given as parts of the picture.
    private Vector3 Near(byte[] pixels, float across, float down = 0.5f) =>
        TestPixels.Mean(pixels, _wide, (int)(across * _wide), (int)(down * _wide), 2);

    // Two frames first, then the one read back, with every effect but depth of field off.
    private byte[] Render(in LensSettings lens, DrawItem[] draws, RenderEffects off = RenderEffects.None)
    {
        var view = TestSky.View(Size, -Vector3.UnitZ, Vector3.Normalize(new Vector3(0.3f, 0.5f, 0.8f))) with
        {
            Picture = new PictureSettings { Post = new PostSettings { Lens = lens } },
            Off = off | (RenderEffects.All & ~RenderEffects.DepthOfField),
        };
        return TestSky.Capture(gpu, view, draws, 2, out _wide);
    }
}
