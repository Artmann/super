using System.Numerics;

namespace Rendition.Gpu.Tests;

// A point light can dim by a drawn curve and wrap round a surface, and a frame can limit its light and fade its point
// lights out in daylight. Each is off unless asked for. A light sits 0.2 metres in front of the middle of a wall.
[Collection(GpuCollection.Name)]
[Trait("Needs", "GPU")]
public sealed class LightFalloffGpuTests(GpuFixture gpu)
{
    private const int Size = 256;

    // The wall's middle, right under the light, and a point on it 1.2 metres to the side.
    private const float Middle = 0.5f;
    private const float Aside = 0.86f;

    [Fact]
    public void A_drawn_falloff_is_dimmer_under_the_light_and_brighter_further_out()
    {
        Wall(draws =>
        {
            var physical = Shade(draws, [Light()]);
            var drawn = Shade(draws, [Light() with { Falloff = new LightFalloff(FadeStart: 0.02f, Curve: 0.6f) }]);

            Assert.True(Brightness(physical, Middle) - Brightness(drawn, Middle) > 10f,
                $"Under the light, a drawn falloff should be dimmer: {Brightness(drawn, Middle):F0} against {Brightness(physical, Middle):F0}.");
            Assert.True(Brightness(drawn, Aside) - Brightness(physical, Aside) > 5f,
                $"Further out, a drawn falloff should be brighter: {Brightness(drawn, Aside):F0} against {Brightness(physical, Aside):F0}.");
        });
    }

    [Fact]
    public void A_light_that_wraps_lights_a_grazing_wall_more()
    {
        Wall(draws =>
        {
            var falloff = new LightFalloff(FadeStart: 0.02f, Curve: 0.6f);
            var plain = Shade(draws, [Light() with { Falloff = falloff }]);
            var wrapped = Shade(draws, [Light() with { Falloff = falloff, Wrap = 1f }]);

            Assert.True(Brightness(wrapped, Aside) - Brightness(plain, Aside) > 10f,
                $"A wrapping light should light the wall to its side more: {Brightness(wrapped, Aside):F0} against {Brightness(plain, Aside):F0}.");
        });
    }

    [Fact]
    public void A_light_limit_dims_what_is_over_it_and_leaves_alone_what_is_under()
    {
        Wall(draws =>
        {
            var unlimited = Shade(draws, [Light()]);
            var limited = Shade(draws, [Light()], view => Responding(view, new LightResponse(new LightLimit(0.5f), default)));
            var roomy = Shade(draws, [Light()], view => Responding(view, new LightResponse(new LightLimit(1000f), default)));

            Assert.True(Brightness(unlimited, Middle) - Brightness(limited, Middle) > 10f,
                $"The limit should dim the wall under the light: {Brightness(limited, Middle):F0} against {Brightness(unlimited, Middle):F0}.");
            TestPixels.AssertNear(
                TestPixels.Around(unlimited, Size, Middle, 0.5f), TestPixels.Around(roomy, Size, Middle, 0.5f), 1f,
                "the wall under a limit it doesn't reach");
        });
    }

    [Fact]
    public void Lights_stop_adding_up_where_the_limit_bends_nearly_all_of_them_away()
    {
        Wall(draws =>
        {
            // One light fills the limit under it and not to its side. Eight more in the same place add nothing where
            // it is full, and still add up where it isn't.
            var limit = new LightResponse(new LightLimit(0.5f, Knee: 0f), default);
            LocalLight[] nine = [.. Enumerable.Range(0, 9).Select(i => Light() with { Key = 3301 + i, Radiance = new Vector3(1.2f) })];
            // Without highlights: a pixel that takes more of a light than its diffuse light keeps every light.
            Func<FrameView, FrameView> matte = view =>
            {
                view = Responding(view, limit);
                view.Off |= RenderEffects.Specular;
                return view;
            };
            var one = Shade(draws, nine[..1], matte);
            var all = Shade(draws, nine, matte);
            var glossy = Shade(draws, nine, view => Responding(view, limit));
            var glossyOne = Shade(draws, nine[..1], view => Responding(view, limit));
            Assert.True(Brightness(glossy, Middle) - Brightness(glossyOne, Middle) > 1.5f,
                $"With highlights every light should still add up: {Brightness(glossy, Middle):F1} against {Brightness(glossyOne, Middle):F1} for one.");

            TestPixels.AssertNear(
                TestPixels.Around(one, Size, Middle, 0.5f), TestPixels.Around(all, Size, Middle, 0.5f), 1f,
                "the wall under one light that fills the limit and under nine");
            Assert.True(Brightness(all, Aside) - Brightness(one, Aside) > 10f,
                $"To the side nine lights should be brighter than one: {Brightness(all, Aside):F0} against {Brightness(one, Aside):F0}.");

            // The lights fade out before they stop, so the wall shows no edge where they do. Nor under a limit with no
            // room above its knee, where lights of another colour would show one: there the colour changes over a
            // few pixels, a third as fast as at an edge.
            LocalLight[] coloured = [nine[0], .. nine[1..].Select(light => light with { Radiance = new Vector3(1.2f, 0.2f, 0.2f) })];
            var hard = Shade(draws, coloured, view =>
            {
                view = Responding(view, new LightResponse(new LightLimit(0.5f, Knee: 1f), default));
                view.Off |= RenderEffects.Specular;
                return view;
            });
            int row = Size / 2 * Size * 4;
            foreach (var (pixels, name, allowed) in new[] { (all, "wall", 3), (hard, "wall under a hard limit", 8) })
            {
                int most = 0;
                int at = 0;
                for (int x = 1; x < Size; x++)
                {
                    for (int channel = 0; channel < 3; channel++)
                    {
                        int step = Math.Abs(pixels[row + x * 4 + channel] - pixels[row + (x - 1) * 4 + channel]);
                        if (step > most)
                        {
                            most = step;
                            at = x;
                        }
                    }
                }

                string around = string.Join(" ", Enumerable.Range(at - 4, 8).Select(x => $"{pixels[row + x * 4]}/{pixels[row + x * 4 + 1]}"));
                Assert.True(most <= allowed, $"The {name} jumps by {most} at pixel {at} across its middle: {around}.");
            }
        });
    }

    [Fact]
    public void A_point_light_fades_out_where_the_sun_lights_the_wall()
    {
        Wall(draws =>
        {
            DirectionalLight[] sun = [new() { Direction = Vector3.UnitZ, Radiance = new Vector3(2f) }];
            var sunOnly = Shade(draws, [], view => view with { Lights = sun });
            var both = Shade(draws, [Light()], view => view with { Lights = sun });
            var faded = Shade(draws, [Light()], view => Responding(view with { Lights = sun }, new LightResponse(default, new LocalLightFade(0f, 0.1f))));
            var dark = Shade(draws, [Light()], view => Responding(view, new LightResponse(default, new LocalLightFade(0f, 0.1f))));

            Assert.True(Brightness(both, Middle) - Brightness(sunOnly, Middle) > 10f,
                $"The point light should show in the sun without a fade: {Brightness(both, Middle):F0} against {Brightness(sunOnly, Middle):F0}.");
            TestPixels.AssertNear(
                TestPixels.Around(sunOnly, Size, Middle, 0.5f), TestPixels.Around(faded, Size, Middle, 0.5f), 2f,
                "the sunlit wall with its point light faded out");
            Assert.True(Brightness(dark, Middle) > 30f, $"Out of the sun the point light should stay: {Brightness(dark, Middle):F0}.");
        });
    }

    private static float Brightness(byte[] pixels, float across) => TestPixels.BrightnessAround(pixels, Size, across);

    // Runs the test on a wall facing the camera.
    private void Wall(Action<DrawItem[]> test)
    {
        int errors = gpu.ValidationErrors;
        using var wall = TestWall.Facing(gpu);
        test(wall.Draws);
        Assert.Equal(errors, gpu.ValidationErrors);
    }

    private static FrameView Responding(FrameView view, LightResponse response)
    {
        view.Picture.LightResponse = response;
        return view;
    }

    private byte[] Shade(DrawItem[] draws, LocalLight[] lights, Func<FrameView, FrameView>? change = null) =>
        TestWall.Shade(gpu, draws, lights, change);

    // A light 0.2 metres in front of the middle of the wall.
    internal static LocalLight Light() => new()
    {
        Key = 3301,
        Position = new Vector3(0f, 0f, -0.8f),
        Radiance = new Vector3(2f),
        Range = 4f,
    };
}
