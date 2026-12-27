using System.Numerics;

namespace Rendition.Gpu.Tests;

// The lighting pass leaves out the parts a frame has no use for (LightingCuts). Each test draws one scene twice, once
// with a part and once without it, where the part adds nothing, and the two pictures must be the same byte for byte.
[Collection(GpuCollection.Name)]
[Trait("Speed", "Slow")]
[Trait("Needs", "GPU")]
public sealed class LightingPartsGpuTests(GpuFixture gpu)
{
    // What changes from frame to frame, or takes several frames to settle.
    private const RenderEffects Off = RenderEffects.AntiAliasing | RenderEffects.Dither | RenderEffects.Reflections | RenderEffects.AmbientOcclusion
        | RenderEffects.SoftShadows | RenderEffects.LightProbes;

    private static readonly LocalLight Lamp =
        new() { Key = 7101, Position = new Vector3(-0.5f, 0.3f, -0.6f), Radiance = new Vector3(3f, 2f, 1f), Range = 4f, CastsShadow = true };

    // It lights the wall in every picture, so one without a local light isn't black.
    private static readonly DirectionalLight[] Sun =
        [new() { Direction = Vector3.Normalize(new Vector3(0.3f, 0.4f, 1f)), Radiance = new Vector3(0.8f) }];

    private static readonly LocalLight Panel =
        Lamp with { Key = 7102, AreaRight = new Vector3(0.3f, 0f, 0f), AreaUp = new Vector3(0f, 0.3f, 0f) };

    [Fact]
    public void Lights_that_give_no_light_draw_as_none_in_view_does()
    {
        var passes = gpu.Renderer.FrameParts.FrameTargets.Main.Stages.LightingStage.LightingPasses;
        Scene(draws =>
        {
            byte[] none = Shade(draws, []);
            int built = passes.Count;
            byte[] dark = Shade(draws, [Lamp with { Radiance = Vector3.Zero }]);

            AssertSame(none, dark);
            Assert.Equal(built, passes.Count);
        });
    }

    [Fact]
    public void An_area_light_that_gives_no_light_draws_as_none_does()
    {
        Scene(draws => AssertSame(Shade(draws, [Lamp]), Shade(draws, [Lamp, Panel with { Radiance = Vector3.Zero }])));
    }

    [Fact]
    public void An_area_light_shines_from_one_side_only()
    {
        // Without the area lights' part both would light the wall as the same point light.
        var turned = Panel with { AreaUp = -Panel.AreaUp };

        Scene(draws => Assert.NotEqual(Shade(draws, [Panel]), Shade(draws, [turned])));
    }

    [Fact]
    public void A_light_limit_no_light_comes_near_draws_as_none_does()
    {
        Scene(draws => AssertSame(Shade(draws, [Lamp]), Shade(draws, [Lamp], limit: 1e6f)));
    }

    [Fact]
    public void A_light_limit_the_light_passes_changes_the_picture()
    {
        Scene(draws => Assert.NotEqual(Shade(draws, [Lamp]), Shade(draws, [Lamp], limit: 0.2f)));
    }

    [Theory]
    [InlineData(RenderEffects.BakedLighting)]
    [InlineData(RenderEffects.Puddles)]
    public void A_switch_off_draws_as_on_in_a_scene_without_its_effect(RenderEffects effect)
    {
        Scene(draws => AssertSame(Shade(draws, [Lamp]), Shade(draws, [Lamp], effect)));
    }

    private static void AssertSame(byte[] first, byte[] second)
    {
        Assert.Contains(first, value => value is > 40 and < 255);
        Assert.Equal(first, second);
    }

    private void Scene(Action<DrawItem[]> test)
    {
        int errors = gpu.ValidationErrors;
        using var wall = TestWall.Facing(gpu);
        test([.. wall.Draws, wall.Card()]);
        Assert.Equal(errors, gpu.ValidationErrors);
    }

    private byte[] Shade(DrawItem[] draws, LocalLight[] lights, RenderEffects off = RenderEffects.None, float limit = 0f)
    {
        var view = gpu.View(DebugView.None);
        view.Lights = Sun;
        view.LocalLights = lights;
        view.Off = Off | off;
        view.Picture.LightResponse = new LightResponse(new LightLimit(limit), default);
        gpu.Renderer.Render(view, draws);
        return gpu.Renderer.Capture(view, draws, out _, out _);
    }
}
