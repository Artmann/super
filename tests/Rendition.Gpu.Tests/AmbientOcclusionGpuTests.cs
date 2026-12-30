using System.Numerics;
using Xunit.Abstractions;

namespace Rendition.Gpu.Tests;

// A wall four metres wide meets a floor a metre behind the origin, and the camera looks at the corner between them. The
// same frame is drawn with ambient occlusion and without, and the two are compared a line of pixels at a time. Turned a
// quarter of the way round the camera's aim, the same corner stands upright, for what works along columns.
[Collection(GpuCollection.Name)]
[Trait("Speed", "Slow")]
[Trait("Needs", "GPU")]
public sealed class AmbientOcclusionGpuTests(GpuFixture gpu, ITestOutputHelper output)
{
    // Twice the frames the history averages, so it has filled.
    private const int SettledFrames = 16;

    // The corner is 0.5 metres off the camera's aim and 4 metres away, which puts it on line 166 of 256. Four lines
    // nearer the middle is five centimetres of wall beside it.
    private const int BesideTheCorner = 162;
    private const int OpenWall = 30;

    [Theory]
    [InlineData(OcclusionResolution.Quarter)]
    [InlineData(OcclusionResolution.Half)]
    [InlineData(OcclusionResolution.Full)]
    public void A_corner_is_darker_with_occlusion_and_the_open_wall_is_not(OcclusionResolution resolution)
    {
        int errors = gpu.ValidationErrors;
        var quad = CreateQuad();
        try
        {
            DrawItem[] room = Room(quad, upright: false);

            byte[] with = Capture(room, RenderEffects.None, resolution);
            byte[] without = Capture(room, RenderEffects.AmbientOcclusion, resolution);

            float corner = LineBrightness(with, BesideTheCorner);
            float cornerUnoccluded = LineBrightness(without, BesideTheCorner);
            float open = LineBrightness(with, OpenWall);
            float openUnoccluded = LineBrightness(without, OpenWall);
            Assert.True(cornerUnoccluded > 20f, $"The wall reads {cornerUnoccluded} unoccluded, too dark to show occlusion.");
            Assert.True(corner < cornerUnoccluded * 0.93f,
                $"By the corner the wall reads {corner} with occlusion and {cornerUnoccluded} without.");
            Assert.True(MathF.Abs(open - openUnoccluded) < openUnoccluded * 0.03f,
                $"The open wall reads {open} with occlusion and {openUnoccluded} without.");
        }
        finally
        {
            gpu.Renderer.Assets.DestroyMesh(quad.Mesh);
        }

        Assert.Equal(errors, gpu.ValidationErrors);
    }

    // A wall whose material takes no occlusion reads by the corner as it does with occlusion off, and the floor it
    // meets, which does take it, still darkens there.
    [Fact]
    public void A_material_that_takes_no_occlusion_is_not_darker_by_the_corner()
    {
        int errors = gpu.ValidationErrors;
        var quad = CreateQuad();
        var open = gpu.Renderer.Assets.CreateMaterial(
            new Material { BaseColor = new Vector4(0.5f, 0.5f, 0.5f, 1f), Roughness = 0.8f, Flags = MaterialFlags.NoOcclusion });
        try
        {
            DrawItem[] room = Room(quad, upright: false);
            DrawItem[] openWall = [room[0] with { Material = open }, room[1]];

            float unoccluded = LineBrightness(Capture(room, RenderEffects.AmbientOcclusion, OcclusionResolution.Full), BesideTheCorner);
            float taking = LineBrightness(Capture(room, RenderEffects.None, OcclusionResolution.Full), BesideTheCorner);
            float takingNone = LineBrightness(Capture(openWall, RenderEffects.None, OcclusionResolution.Full), BesideTheCorner);

            Assert.True(taking < unoccluded * 0.93f, $"By the corner the wall reads {taking} with occlusion and {unoccluded} without.");
            Assert.True(MathF.Abs(takingNone - unoccluded) < unoccluded * 0.03f,
                $"By the corner a wall that takes no occlusion reads {takingNone}, and {unoccluded} with occlusion off.");
        }
        finally
        {
            gpu.Renderer.Assets.DestroyMaterial(open);
            gpu.Renderer.Assets.DestroyMesh(quad.Mesh);
        }

        Assert.Equal(errors, gpu.ValidationErrors);
    }

    // The shade is multiplied by the strength and raised to the contrast, so a strength above 1 and a contrast below 1
    // each deepen the corner, and neither touches the open wall, which has no shade to deepen.
    [Theory]
    [InlineData(2f, 1f)]
    [InlineData(1f, 0.5f)]
    public void A_strength_above_1_or_a_contrast_below_1_deepens_the_corner_and_leaves_the_open_wall(float strength, float contrast)
    {
        int errors = gpu.ValidationErrors;
        var quad = CreateQuad();
        try
        {
            DrawItem[] room = Room(quad, upright: false);

            byte[] plain = Capture(room, RenderEffects.None, OcclusionResolution.Full, strength: 1f);
            byte[] deeper = Capture(room, RenderEffects.None, OcclusionResolution.Full, strength: strength, contrast: contrast);
            byte[] without = Capture(room, RenderEffects.AmbientOcclusion, OcclusionResolution.Full);

            float corner = LineBrightness(plain, BesideTheCorner);
            float cornerDeeper = LineBrightness(deeper, BesideTheCorner);
            float open = LineBrightness(deeper, OpenWall);
            float openUnoccluded = LineBrightness(without, OpenWall);
            Assert.True(cornerDeeper < corner * 0.93f,
                $"By the corner the wall reads {cornerDeeper} at strength {strength} and contrast {contrast}, and {corner} at 1 and 1.");
            Assert.True(MathF.Abs(open - openUnoccluded) < openUnoccluded * 0.03f,
                $"The open wall reads {open} at strength {strength} and contrast {contrast}, and {openUnoccluded} without occlusion.");
        }
        finally
        {
            gpu.Renderer.Assets.DestroyMesh(quad.Mesh);
        }

        Assert.Equal(errors, gpu.ValidationErrors);
    }

    // Every pixel of a line beside the corner is the same distance from it, so each has the same occlusion. What is left
    // between neighbours is the grain of the few directions each pixel looks in, which the blur is there to average
    // away. A level corner shows what it does across the picture, and an upright one what it does down it.
    [Theory]
    [InlineData(false, OcclusionResolution.Half)]
    [InlineData(true, OcclusionResolution.Half)]
    [InlineData(false, OcclusionResolution.Full)]
    [InlineData(true, OcclusionResolution.Full)]
    public void Occlusion_is_smooth_along_a_corner_level_or_upright(bool upright, OcclusionResolution resolution)
    {
        int errors = gpu.ValidationErrors;
        var quad = CreateQuad();
        try
        {
            byte[] with = Capture(Room(quad, upright), RenderEffects.None, resolution);
            byte[] without = Capture(Room(quad, upright), RenderEffects.AmbientOcclusion, resolution);

            float occluded = LineBrightness(with, BesideTheCorner, upright);
            float unoccluded = LineBrightness(without, BesideTheCorner, upright);
            Assert.True(occluded < unoccluded * 0.93f,
                $"By the corner the wall reads {occluded} with occlusion and {unoccluded} without, so there is no grain to smooth.");

            float roughest = 0f;
            for (int along = 65; along < 192; along++)
            {
                float here = Brightness(with, along, BesideTheCorner, upright);
                float before = Brightness(with, along - 1, BesideTheCorner, upright);
                roughest = MathF.Max(roughest, MathF.Abs(here - before));
            }

            Assert.True(roughest <= 3f, $"Neighbours along the corner differ by up to {roughest} of 255.");
        }
        finally
        {
            gpu.Renderer.Assets.DestroyMesh(quad.Mesh);
        }

        Assert.Equal(errors, gpu.ValidationErrors);
    }

    // A sun that casts a shadow lights the wall and the floor alike, with no sky. Its shadow map says nothing blocks it,
    // so the occlusion leaves the corner alone until the sun is given a share of it.
    [Fact]
    public void A_sun_that_casts_a_shadow_is_darkened_in_a_corner_only_by_its_direct_share()
    {
        int errors = gpu.ValidationErrors;
        var quad = CreateQuad();
        try
        {
            DrawItem[] room = Room(quad, upright: false);

            float unoccluded = LineBrightness(Capture(room, RenderEffects.AmbientOcclusion, OcclusionResolution.Full, sunDirect: 1f), BesideTheCorner);
            float none = LineBrightness(Capture(room, RenderEffects.None, OcclusionResolution.Full, sunDirect: 0f), BesideTheCorner);
            float half = LineBrightness(Capture(room, RenderEffects.None, OcclusionResolution.Full, sunDirect: 0.5f), BesideTheCorner);
            float all = LineBrightness(Capture(room, RenderEffects.None, OcclusionResolution.Full, sunDirect: 1f), BesideTheCorner);

            Assert.True(unoccluded > 20f, $"The wall reads {unoccluded} unoccluded, too dark to show occlusion.");
            Assert.True(MathF.Abs(none - unoccluded) < unoccluded * 0.02f,
                $"By the corner the sunlit wall reads {none} with no direct share and {unoccluded} without occlusion.");
            Assert.True(all < unoccluded * 0.93f, $"By the corner the sunlit wall reads {all} with a full direct share and {unoccluded} without occlusion.");
            Assert.True(half < none && half > all, $"By the corner the sunlit wall reads {none}, {half} and {all} with a share of 0, 0.5 and 1.");
        }
        finally
        {
            gpu.Renderer.Assets.DestroyMesh(quad.Mesh);
        }

        Assert.Equal(errors, gpu.ValidationErrors);
    }

    // Nothing shadows the corner, so how strong the sun's shadows are has nothing to lighten there, and the occlusion
    // the sun takes must stay as dark.
    [Fact]
    public void The_shadows_strength_does_not_weaken_a_suns_direct_share()
    {
        int errors = gpu.ValidationErrors;
        var quad = CreateQuad();
        try
        {
            DrawItem[] room = Room(quad, upright: false);

            float unoccluded = LineBrightness(Capture(room, RenderEffects.AmbientOcclusion, OcclusionResolution.Full, sunDirect: 1f), BesideTheCorner);
            float strong = LineBrightness(Capture(room, RenderEffects.None, OcclusionResolution.Full, sunDirect: 1f), BesideTheCorner);
            float weak = LineBrightness(
                Capture(room, RenderEffects.None, OcclusionResolution.Full, sunDirect: 1f, sunShadowStrength: 0.5f), BesideTheCorner);

            Assert.True(strong < unoccluded * 0.93f, $"By the corner the sunlit wall reads {strong} with a full direct share and {unoccluded} without occlusion.");
            Assert.True(MathF.Abs(weak - strong) < (unoccluded - strong) * 0.1f,
                $"By the corner the sunlit wall reads {weak} with shadows at half strength, {strong} at full and {unoccluded} without occlusion.");
        }
        finally
        {
            gpu.Renderer.Assets.DestroyMesh(quad.Mesh);
        }

        Assert.Equal(errors, gpu.ValidationErrors);
    }

    // At half resolution one pixel in four works out its occlusion and the rest take theirs from those, so the corner
    // must come out as dark as when every pixel works out its own.
    [Fact]
    public void Half_resolution_darkens_the_corner_as_much_as_full()
    {
        int errors = gpu.ValidationErrors;
        var quad = CreateQuad();
        try
        {
            DrawItem[] room = Room(quad, upright: false);

            float unoccluded = LineBrightness(Capture(room, RenderEffects.AmbientOcclusion, OcclusionResolution.Full), BesideTheCorner);
            float half = LineBrightness(Capture(room, RenderEffects.None, OcclusionResolution.Half), BesideTheCorner);
            float full = LineBrightness(Capture(room, RenderEffects.None, OcclusionResolution.Full), BesideTheCorner);

            Assert.True(full < unoccluded * 0.93f, $"By the corner the wall reads {full} at full resolution and {unoccluded} unoccluded.");
            Assert.True(MathF.Abs(half - full) < (unoccluded - full) * 0.1f,
                $"By the corner the wall reads {half} at half resolution, {full} at full and {unoccluded} unoccluded.");
        }
        finally
        {
            gpu.Renderer.Assets.DestroyMesh(quad.Mesh);
        }

        Assert.Equal(errors, gpu.ValidationErrors);
    }

    // At quarter resolution a cell is worked out for one pixel in sixteen, and once its history is full the lighting
    // reads it as its block's middle. The corner is then softer than at half resolution but must still be shaded, by
    // something like as much, and the open wall must not be.
    [Fact]
    public void Settled_quarter_resolution_shades_the_corner_much_as_half_does()
    {
        int errors = gpu.ValidationErrors;
        var quad = CreateQuad();
        try
        {
            DrawItem[] room = Room(quad, upright: false);

            byte[] without = Capture(room, RenderEffects.AmbientOcclusion, OcclusionResolution.Quarter);
            float half = LineBrightness(Capture(room, RenderEffects.None, OcclusionResolution.Half, SettledFrames), BesideTheCorner);
            byte[] settled = Capture(room, RenderEffects.None, OcclusionResolution.Quarter, SettledFrames);

            float unoccluded = LineBrightness(without, BesideTheCorner);
            float quarter = LineBrightness(settled, BesideTheCorner);
            float open = LineBrightness(settled, OpenWall);
            float openUnoccluded = LineBrightness(without, OpenWall);
            output.WriteLine($"By the corner the wall reads {quarter} at quarter resolution, {half} at half and {unoccluded} unoccluded.");
            Assert.True(half < unoccluded * 0.93f, $"By the corner the wall reads {half} at half resolution and {unoccluded} unoccluded.");
            Assert.InRange(unoccluded - quarter, (unoccluded - half) * 0.5f, (unoccluded - half) * 1.5f);
            Assert.True(MathF.Abs(open - openUnoccluded) < openUnoccluded * 0.03f,
                $"The open wall reads {open} at quarter resolution and {openUnoccluded} unoccluded.");
        }
        finally
        {
            gpu.Renderer.Assets.DestroyMesh(quad.Mesh);
        }

        Assert.Equal(errors, gpu.ValidationErrors);
    }

    // A panel hangs two metres in front of the corner, too far to shade it or be shaded by it, and covers the left half
    // of the picture up to column 128. At half resolution a pixel beside the panel's edge takes its occlusion from the
    // pixels round it that were worked out, some of them across the edge, and those must not count: counting them pulls
    // the two columns at the edge towards each other. So the step from the panel's last column to the wall beside it
    // must stay about as tall as when every pixel works out its own. The six lines of wall just above the corner are
    // the darkest behind the panel, and a column's mean over them evens out the grain.
    [Fact]
    public void At_half_resolution_occlusion_does_not_spill_across_the_edge_of_a_panel_in_front_of_the_corner()
    {
        const int Edge = 128;
        int errors = gpu.ValidationErrors;
        var quad = CreateQuad();
        try
        {
            var panel = quad with { Transform = Matrix4x4.CreateTranslation(-0.5f, 0f, 1f) };
            DrawItem[] scene = [.. Room(quad, upright: false), panel];

            byte[] half = Capture(scene, RenderEffects.None, OcclusionResolution.Half);
            byte[] full = Capture(scene, RenderEffects.None, OcclusionResolution.Full);

            float stepAtFull = AboveTheCorner(full, Edge - 1) - AboveTheCorner(full, Edge);
            float stepAtHalf = AboveTheCorner(half, Edge - 1) - AboveTheCorner(half, Edge);
            Assert.True(stepAtFull >= 3f,
                $"The panel's last column is {stepAtFull} brighter than the wall beside it, too alike to tell one spilling onto the other.");
            Assert.True(stepAtHalf >= stepAtFull * 0.75f,
                $"Across the panel's edge the picture steps by {stepAtHalf} at half resolution and {stepAtFull} at full.");
        }
        finally
        {
            gpu.Renderer.Assets.DestroyMesh(quad.Mesh);
        }

        Assert.Equal(errors, gpu.ValidationErrors);
    }

    // Each frame looks in new directions, so a pixel by the corner changes from one frame to the next by its grain.
    // Averaged over the frames before, it changes much less. Measured at half resolution, where the blur is as wide
    // with the history as without, so the history is all that differs. The picture's dither changes every frame too,
    // so what the wall changes by with no occlusion at all is taken off both.
    [Fact]
    public void With_history_the_corner_changes_less_from_frame_to_frame()
    {
        int errors = gpu.ValidationErrors;
        var quad = CreateQuad();
        try
        {
            DrawItem[] room = Room(quad, upright: false);

            float dither = ChangeBetweenFrames(room, RenderEffects.AmbientOcclusion);
            float steady = ChangeBetweenFrames(room, RenderEffects.None) - dither;
            float grainy = ChangeBetweenFrames(room, RenderEffects.OcclusionHistory) - dither;
            string changes = $"From one frame to the next the occlusion by the corner changes by {steady} with history and {grainy} without, "
                + $"over the {dither} the dither changes by.";
            output.WriteLine(changes);

            Assert.True(grainy > 0.2f, changes);
            Assert.True(steady < grainy * 0.3f, changes);
        }
        finally
        {
            gpu.Renderer.Assets.DestroyMesh(quad.Mesh);
        }

        Assert.Equal(errors, gpu.ValidationErrors);
    }

    // Slats two pixels wide hang in front of the corner every eight pixels, each across the line between two blocks of
    // sixteen, so every block takes in both a slat and the wall behind it, and traces one in some frames and the other in
    // the rest. The history counts while its
    // surface is anywhere in the block; dropped at every change of surface, such a block would show one frame's grain.
    [Fact]
    public void With_history_blocks_across_the_edges_of_thin_slats_change_less_from_frame_to_frame()
    {
        int errors = gpu.ValidationErrors;
        var quad = CreateQuad();
        try
        {
            // The slats are two metres from the camera, where the picture is this many metres across.
            float pixel = 2f * 2f * MathF.Tan(MathF.PI / 8f) / 256f;
            var slats = Enumerable.Range(0, 17).Select(slat => quad with
            {
                Transform = Matrix4x4.CreateScale(2f * pixel, 2f, 1f) * Matrix4x4.CreateTranslation((8f * slat - 60f) * pixel, 0f, 1f),
            });
            DrawItem[] scene = [.. Room(quad, upright: false), .. slats];

            float dither = ChangeBetweenFrames(scene, RenderEffects.AmbientOcclusion, OcclusionResolution.Quarter);
            float steady = ChangeBetweenFrames(scene, RenderEffects.None, OcclusionResolution.Quarter) - dither;
            float grainy = ChangeBetweenFrames(scene, RenderEffects.OcclusionHistory, OcclusionResolution.Quarter) - dither;
            string changes = $"From one frame to the next the occlusion behind the slats changes by {steady} with history and {grainy} without, "
                + $"over the {dither} the dither changes by.";
            output.WriteLine(changes);

            Assert.True(grainy > 0.2f, changes);
            Assert.True(steady < grainy * 0.3f, changes);
        }
        finally
        {
            gpu.Renderer.Assets.DestroyMesh(quad.Mesh);
        }

        Assert.Equal(errors, gpu.ValidationErrors);
    }

    // The history only averages, so the corner must come out as dark as the mean of many frames without it.
    [Theory]
    [InlineData(OcclusionResolution.Half)]
    [InlineData(OcclusionResolution.Full)]
    public void With_history_the_corner_is_as_dark_as_without(OcclusionResolution resolution)
    {
        int errors = gpu.ValidationErrors;
        var quad = CreateQuad();
        try
        {
            DrawItem[] room = Room(quad, upright: false);

            // With the bounce, whose light the history averages too. It reads the last frame's picture, so the frames
            // without history also follow one another.
            float unoccluded = LineBrightness(Capture(room, RenderEffects.AmbientOcclusion, resolution, bounce: true), BesideTheCorner);
            Capture(room, RenderEffects.OcclusionHistory, resolution, SettledFrames, bounce: true);
            float without = 0f;
            for (int frame = 0; frame < SettledFrames; frame++)
            {
                byte[] pixels = Capture(room, RenderEffects.OcclusionHistory, resolution, carryOn: true, bounce: true);
                without += LineBrightness(pixels, BesideTheCorner) / SettledFrames;
            }

            float with = LineBrightness(Capture(room, RenderEffects.None, resolution, SettledFrames, bounce: true), BesideTheCorner);
            output.WriteLine($"By the corner the wall reads {with} with history, {without} without and {unoccluded} unoccluded.");

            // Less than a single frame darkens it, since the floor's bounced light has had frames to build up.
            Assert.True(without < unoccluded - 2f, $"By the corner the wall reads {without} with occlusion and {unoccluded} without.");
            Assert.True(MathF.Abs(with - without) < (unoccluded - without) * 0.1f,
                $"By the corner the wall reads {with} with history, {without} without and {unoccluded} unoccluded.");
        }
        finally
        {
            gpu.Renderer.Assets.DestroyMesh(quad.Mesh);
        }

        Assert.Equal(errors, gpu.ValidationErrors);
    }

    // A panel hangs a metre in front of the corner for long enough to fill the history, and is then taken away. The
    // wall it hid has no history of its own, and must not take the panel's, which was hardly shaded: the first frame
    // without the panel must show the corner as dark as it is when the panel never hung there.
    [Fact]
    public void A_wall_uncovered_this_frame_does_not_keep_the_occlusion_of_what_covered_it()
    {
        int errors = gpu.ValidationErrors;
        var quad = CreateQuad();
        try
        {
            DrawItem[] room = Room(quad, upright: false);
            var panel = quad with { Transform = Matrix4x4.CreateScale(4f) * Matrix4x4.CreateTranslation(0f, 0f, 0f) };

            float never = LineBrightness(Capture(room, RenderEffects.None, OcclusionResolution.Half, SettledFrames), BesideTheCorner);
            float unoccluded = LineBrightness(Capture(room, RenderEffects.AmbientOcclusion, OcclusionResolution.Half), BesideTheCorner);
            Capture([.. room, panel], RenderEffects.None, OcclusionResolution.Half, SettledFrames);
            float uncovered = LineBrightness(Capture(room, RenderEffects.None, OcclusionResolution.Half, carryOn: true), BesideTheCorner);
            output.WriteLine($"By the corner the wall reads {uncovered} just uncovered, {never} never covered and {unoccluded} unoccluded.");

            Assert.True(never < unoccluded - 2f, $"By the corner the wall reads {never} with occlusion and {unoccluded} without.");
            Assert.True(MathF.Abs(uncovered - never) < (unoccluded - never) * 0.2f,
                $"By the corner the wall reads {uncovered} just uncovered, {never} never covered and {unoccluded} unoccluded.");
        }
        finally
        {
            gpu.Renderer.Assets.DestroyMesh(quad.Mesh);
        }

        Assert.Equal(errors, gpu.ValidationErrors);
    }

    // A roof two metres over the floor stands in the sun's shadow map for long enough to fill the history, and is then
    // taken away as the sun's shadows are turned off. The map and its matrix still hold the roof, as nothing draws over
    // them, and the occlusion, which looks up how much stands over a point, must not read them: the floor must be as
    // bright as when the roof never stood there.
    [Fact]
    public void With_the_sun_shadows_turned_off_the_floor_is_not_darkened_by_the_last_shadow_map()
    {
        int errors = gpu.ValidationErrors;
        var quad = CreateQuad();
        try
        {
            DrawItem[] room = Room(quad, upright: false);
            var roof = quad with
            {
                Transform = Matrix4x4.CreateScale(4f) * Matrix4x4.CreateRotationX(-MathF.PI / 2f) * Matrix4x4.CreateTranslation(0f, 1.5f, 0.5f),
            };

            float never = Floor(Capture(room, RenderEffects.None, OcclusionResolution.Half, SettledFrames, sunShadowRadius: 0f));
            Capture([.. room, roof], RenderEffects.None, OcclusionResolution.Half, SettledFrames, sunShadowRadius: 4f);
            float after = Floor(Capture(room, RenderEffects.None, OcclusionResolution.Half, SettledFrames, sunShadowRadius: 0f));
            output.WriteLine($"The floor reads {after} after the roof's shadows and {never} when the roof never stood there.");

            Assert.True(never > 20f, $"The floor reads {never}, too dark to show a difference.");
            Assert.True(MathF.Abs(after - never) < never * 0.03f,
                $"The floor reads {after} after the roof's shadows and {never} when the roof never stood there.");
        }
        finally
        {
            gpu.Renderer.Assets.DestroyMesh(quad.Mesh);
        }

        Assert.Equal(errors, gpu.ValidationErrors);
    }

    // The mean of the floor's lines nearest the camera, below the corner on line 166.
    private static float Floor(byte[] pixels)
    {
        float sum = 0f;
        for (int line = 200; line < 240; line++)
        {
            sum += LineBrightness(pixels, line);
        }

        return sum / 40f;
    }

    // How much the pixels of the lines above the corner change between two frames drawn one after the other, on
    // average, once the history has had frames enough to fill. The lines stop short of the corner on line 166: at half
    // resolution a block of four pixels that lies across it is traced for the wall one frame and the floor the next,
    // so what it shows changes with the frame whatever the history holds.
    private float ChangeBetweenFrames(DrawItem[] room, RenderEffects off, OcclusionResolution resolution = OcclusionResolution.Half)
    {
        byte[] first = Capture(room, off, resolution, 2 * SettledFrames);
        byte[] second = Capture(room, off, resolution, carryOn: true);
        float change = 0f;
        int pixels = 0;
        for (int line = 150; line <= 161; line++)
        {
            for (int along = 64; along < 192; along++)
            {
                change += MathF.Abs(Brightness(first, along, line, upright: false) - Brightness(second, along, line, upright: false));
                pixels++;
            }
        }

        return change / pixels;
    }

    // The mean of a column over the six lines above the corner, which is on line 166.
    private static float AboveTheCorner(byte[] pixels, int column)
    {
        float sum = 0f;
        for (int line = 160; line <= 165; line++)
        {
            sum += Brightness(pixels, column, line, upright: false);
        }

        return sum / 6f;
    }

    // Draws the frames asked for and returns the last. More than one gives the occlusion's history time to fill.
    // The history starts empty unless it is to carry on from the frames drawn before.
    // The bounce is left out unless asked for: its light comes from the last frame's picture, whatever that showed.
    // Given a shadow radius, a sun shines nearly straight down too, its shadows reaching that far, or none at 0.
    private byte[] Capture(
        DrawItem[] draws, RenderEffects off, OcclusionResolution resolution, int frames = 1, bool carryOn = false, bool bounce = false,
        float? sunShadowRadius = null, float? sunDirect = null, float sunShadowStrength = 1f, float? strength = null,
        float contrast = 1f)
    {
        var view = gpu.View(DebugView.None);
        view.ScreenSpace.Occlusion = view.ScreenSpace.Occlusion with
        {
            Strength = strength ?? view.ScreenSpace.Occlusion.Strength,
            Contrast = contrast,
        };
        // No anti-aliasing, so one frame is the whole picture, and no light probes, which shade a corner themselves.
        off |= RenderEffects.AntiAliasing | RenderEffects.LightProbes | (bounce ? RenderEffects.None : RenderEffects.ScreenBounce);
        view.Off = off;
        // Lit by the environment alone, which is the light occlusion takes away.
        view.Environment.Intensity = 1f;
        DirectionalLight[] suns = sunShadowRadius is null
            ? []
            : [new DirectionalLight { Direction = Vector3.Normalize(new Vector3(0.2f, 1f, 0.3f)), Radiance = Vector3.One, CastsShadow = true }];
        view.Lights = suns;
        view.Shadows = new ShadowSettings { Radius = sunShadowRadius ?? 0f };
        if (sunDirect is { } direct)
        {
            // Lit instead by a sun alone, up behind the camera, which takes that share of the occlusion. No contact
            // shadows, which look for the corner themselves.
            view.Environment.Intensity = 0f;
            view.Lights = new[]
            {
                new DirectionalLight { Direction = Vector3.Normalize(new Vector3(0f, 1f, 1f)), Radiance = new Vector3(3f), CastsShadow = true },
            };
            view.Shadows = new ShadowSettings { Radius = 4f, ContactLength = 0f, Strength = sunShadowStrength };
            view.ScreenSpace.Occlusion = view.ScreenSpace.Occlusion with { Direct = direct };
        }

        gpu.Renderer.Settings.OcclusionResolution = resolution;
        try
        {
            if (!carryOn)
            {
                // A frame without occlusion drops its history, so no test reads what the one before it left.
                view.Off |= RenderEffects.AmbientOcclusion;
                gpu.Renderer.Capture(view, draws, out _, out _);
                view.Off = off;
            }

            for (int frame = 1; frame < frames; frame++)
            {
                gpu.Renderer.Render(view, draws);
            }

            return gpu.Renderer.Capture(view, draws, out _, out _);
        }
        finally
        {
            gpu.Renderer.Settings.OcclusionResolution = OcclusionResolution.Half;
        }
    }

    // The mean of the middle half of a row, or of a column when the corner is upright, clear of the picture's edges.
    private static float LineBrightness(byte[] pixels, int line, bool upright = false)
    {
        float sum = 0f;
        for (int along = 64; along < 192; along++)
        {
            sum += Brightness(pixels, along, line, upright);
        }

        return sum / 128f;
    }

    private static float Brightness(byte[] pixels, int along, int line, bool upright)
    {
        int at = upright ? (along * 256 + line) * 4 : (line * 256 + along) * 4;
        return (pixels[at] + pixels[at + 1] + pixels[at + 2]) / 3f;
    }

    // Upright, the floor becomes a side wall on the right, and the corner runs down column 166 where it ran along row 166.
    private static DrawItem[] Room(DrawItem quad, bool upright)
    {
        var turn = Matrix4x4.CreateRotationZ(upright ? MathF.PI / 2f : 0f);
        var wall = quad with { Transform = Matrix4x4.CreateScale(4f) * Matrix4x4.CreateTranslation(0f, 0f, -1f) * turn };
        var floor = quad with
        {
            Transform = Matrix4x4.CreateScale(4f) * Matrix4x4.CreateRotationX(-MathF.PI / 2f)
                * Matrix4x4.CreateTranslation(0f, -0.5f, 1f) * turn,
        };

        return [wall, floor];
    }

    private DrawItem CreateQuad()
    {
        var (vertices, indices) = TestMeshes.Quad();
        var mesh = gpu.Renderer.Assets.CreateMesh(vertices, indices);
        return new DrawItem
        {
            Mesh = mesh,
            IndexCount = (uint)indices.Length,
            Material = gpu.Matte,
            Transform = Matrix4x4.Identity,
        };
    }
}
