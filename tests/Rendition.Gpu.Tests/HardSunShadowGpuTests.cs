namespace Rendition.Gpu.Tests;

// A sun of size 0 makes hard shadows, and the lighting pass looks for blockers round a point another way for it: the
// texels its search could reach are read at once, and a point none of them blocks is lit without the search. A sun of
// size 0.01 still searches. A card stands between the sun, on the left, and the middle of a wall.
[Collection(GpuCollection.Name)]
[Trait("Needs", "GPU")]
public sealed class HardSunShadowGpuTests(GpuFixture gpu)
{
    private const int Size = 256;

    [Fact]
    public void A_hard_sun_shadows_and_lights_the_wall_as_a_nearly_hard_one_does()
    {
        int errors = gpu.ValidationErrors;
        using var wall = TestWall.Facing(gpu);
        DrawItem[] withCard = [.. wall.Draws, wall.Card()];

        float open = SunBrightness(wall.Draws, sunSize: 0f);
        float openSearched = SunBrightness(wall.Draws, sunSize: 0.01f);
        float shadowed = SunBrightness(withCard, sunSize: 0f);
        float shadowedSearched = SunBrightness(withCard, sunSize: 0.01f);

        Assert.True(open - shadowed > 10f, $"The card should shadow the wall: {shadowed:F0} against {open:F0} without it.");
        Assert.True(MathF.Abs(open - openSearched) <= 2f,
            $"The open wall reads {open:F0} under a hard sun and {openSearched:F0} under a nearly hard one.");
        Assert.True(MathF.Abs(shadowed - shadowedSearched) <= 2f,
            $"The card's shadow reads {shadowed:F0} under a hard sun and {shadowedSearched:F0} under a nearly hard one.");
        Assert.Equal(errors, gpu.ValidationErrors);
    }

    // How bright the middle of the wall is under a sun from the left that casts a shadow, and no other light.
    private float SunBrightness(DrawItem[] draws, float sunSize) =>
        TestPixels.BrightnessAround(TestWall.ShadeInSun(gpu, draws, sunSize), Size, 0.5f);
}
