using Rendition;

namespace Super.Tests;

public class GameArgumentsTests
{
    [Fact]
    public void Nothing_means_nothing_was_asked_for()
    {
        Assert.Equal(new GameArguments(null, null, null), GameArguments.Parse([]));
    }

    [Fact]
    public void Reads_seed_ticks_and_screenshot()
    {
        var arguments = GameArguments.Parse(["--seed", "42", "--ticks", "6000", "--screenshot", "day.png"]);

        Assert.Equal(new GameArguments(42, 6000, "day.png"), arguments);
    }

    [Fact]
    public void Reads_a_script()
    {
        Assert.Equal("craft", GameArguments.Parse(["--script", "craft"]).ScriptName);
    }

    [Fact]
    public void Probe_frames_cap_a_screenshots_wait_for_the_light_probes()
    {
        Assert.Equal(128, GameArguments.Parse(["--screenshot", "a.png", "--probe-frames", "128"]).ProbeFrames);
        Assert.Equal(0, GameArguments.Parse(["--screenshot", "a.png", "--probe-frames", "0"]).ProbeFrames);
        Assert.Null(GameArguments.Parse(["--screenshot", "a.png"]).ProbeFrames);
    }

    [Fact]
    public void Probe_frames_need_a_screenshot()
    {
        var error = Assert.Throws<ArgumentException>(() => GameArguments.Parse(["--record", "a.mp4", "--seconds", "1", "--probe-frames", "128"]));
        Assert.Equal("--probe-frames needs --screenshot, since only a screenshot waits for the light probes.", error.Message);
    }

    [Fact]
    public void Probe_frames_cant_be_negative()
    {
        var error = Assert.Throws<ArgumentException>(() => GameArguments.Parse(["--screenshot", "a.png", "--probe-frames", "-1"]));
        Assert.Equal("--probe-frames can't be negative.", error.Message);
    }

    [Fact]
    public void A_script_needs_a_name()
    {
        var thrown = Assert.Throws<ArgumentException>(() => GameArguments.Parse(["--script"]));
        Assert.Equal("--script needs a value.", thrown.Message);
    }

    [Fact]
    public void Reads_a_saves_folder()
    {
        Assert.Equal("somewhere", GameArguments.Parse(["--saves", "somewhere", "--screenshot", "a.png"]).SavesFolder);
    }

    [Fact]
    public void Reads_a_parent_window()
    {
        Assert.Equal(1234L, GameArguments.Parse(["--parent-window", "1234"]).ParentWindow);
    }

    [Fact]
    public void Reads_where_to_listen_for_another_program()
    {
        Assert.Equal("/tmp/game", GameArguments.Parse(["--link", "/tmp/game"]).LinkPath);
        Assert.Null(GameArguments.Parse([]).LinkPath);
    }

    [Theory]
    [InlineData("--screenshot", "a.png")]
    [InlineData("--profile", "a.txt")]
    [InlineData("--record", "a.mp4", "--seconds", "2")]
    public void A_link_needs_a_window_to_play_in(params string[] run)
    {
        var error = Assert.Throws<ArgumentException>(() => GameArguments.Parse(["--link", "game", .. run]));
        Assert.Equal("--link only works when playing in a window, so it can't run with --screenshot, --record or --profile.", error.Message);
    }

    [Theory]
    [InlineData("--bake")]
    [InlineData("--bake-check")]
    [InlineData("--check-content")]
    public void A_link_cant_run_with_a_run_of_its_own(string run)
    {
        var error = Assert.Throws<ArgumentException>(() => GameArguments.Parse(["--link", "game", run]));
        Assert.Equal($"{run} can't run with --link.", error.Message);
    }

    [Theory]
    [InlineData("stereo", Speakers.Stereo)]
    [InlineData("headphones", Speakers.Headphones)]
    [InlineData("quad", Speakers.Quad)]
    [InlineData("5.1", Speakers.Surround51)]
    [InlineData("7.1", Speakers.Surround71)]
    public void Reads_the_speakers(string text, Speakers expected)
    {
        Assert.Equal(expected, GameArguments.Parse(["--speakers", text]).Speakers);
    }

    [Fact]
    public void Unknown_speakers_explain()
    {
        var error = Assert.Throws<ArgumentException>(() => GameArguments.Parse(["--speakers", "mono"]));

        Assert.Equal("--speakers needs stereo, headphones, quad, 5.1 or 7.1, not 'mono'.", error.Message);
    }

    [Fact]
    public void Reads_a_user_data_folder()
    {
        Assert.Equal("saves/test", GameArguments.Parse(["--user-data", "saves/test", "--screenshot", "a.png"]).UserDataFolder);
    }

    [Fact]
    public void A_user_data_folder_needs_a_path()
    {
        var error = Assert.Throws<ArgumentException>(() => GameArguments.Parse(["--user-data"]));

        Assert.Equal("--user-data needs a value.", error.Message);
    }

    [Fact]
    public void Reads_a_recording()
    {
        var arguments = GameArguments.Parse(
            ["--seed", "42", "--ticks", "60", "--record", "clip.mp4", "--seconds", "2.5", "--fps", "30", "--size", "640x360"]);

        Assert.Equal(new GameArguments(42, 60, null, "clip.mp4", 2.5, 30, 640, 360), arguments);
    }

    [Fact]
    public void Recordings_default_to_60_frames_a_second()
    {
        Assert.Equal(60, GameArguments.Parse(["--record", "clip.mp4", "--seconds", "1"]).FramesPerSecond);
    }

    [Fact]
    public void Reads_no_trace()
    {
        Assert.True(GameArguments.Parse(["--no-trace"]).NoTrace);
        Assert.False(GameArguments.Parse([]).NoTrace);
    }

    [Fact]
    public void Reads_no_validate()
    {
        Assert.True(GameArguments.Parse(["--no-validate"]).NoValidate);
        Assert.False(GameArguments.Parse([]).NoValidate);
    }

    [Fact]
    public void Reads_the_trace_debug_view()
    {
        Assert.Equal(Rendition.DebugView.Trace, GameArguments.Parse(["--debug-view", "trace"]).DebugView);
        Assert.Equal(Rendition.DebugView.None, GameArguments.Parse([]).DebugView);
    }

    [Fact]
    public void Debug_view_probes_is_accepted()
    {
        Assert.Equal(Rendition.DebugView.Probes, GameArguments.Parse(["--debug-view", "probes"]).DebugView);
    }

    [Fact]
    public void Debug_view_hidden_is_accepted()
    {
        Assert.Equal(Rendition.DebugView.Hidden, GameArguments.Parse(["--debug-view", "hidden"]).DebugView);
    }

    [Fact]
    public void Debug_view_unlit_is_accepted()
    {
        Assert.Equal(Rendition.DebugView.Unlit, GameArguments.Parse(["--debug-view", "unlit"]).DebugView);
    }

    [Fact]
    public void Debug_view_wireframe_is_accepted()
    {
        Assert.Equal(Rendition.DebugView.Wireframe, GameArguments.Parse(["--debug-view", "wireframe"]).DebugView);
    }

    [Fact]
    public void An_unknown_debug_view_names_every_choice()
    {
        var error = Assert.Throws<ArgumentException>(() => GameArguments.Parse(["--debug-view", "nope"]));
        Assert.Equal("--debug-view doesn't know 'nope'. It knows: trace, probes, hidden, unlit, wireframe.", error.Message);
    }

    [Fact]
    public void The_wireframe_view_on_a_GPU_that_cant_draw_lines_names_the_reason()
    {
        Assert.Equal(
            "--debug-view wireframe needs a GPU that can draw triangles as lines, and this one can't (no fillModeNonSolid).",
            GameArguments.DebugViewError(Rendition.DebugView.Wireframe, canTrace: true, null, "no fillModeNonSolid"));
    }

    [Fact]
    public void The_wireframe_and_unlit_views_need_no_tracing()
    {
        Assert.Null(GameArguments.DebugViewError(Rendition.DebugView.Wireframe, canTrace: false, "turned off with --no-trace"));
        Assert.Null(GameArguments.DebugViewError(Rendition.DebugView.Unlit, canTrace: false, "turned off with --no-trace", "no fillModeNonSolid"));
    }

    [Fact]
    public void The_probe_view_needs_no_tracing()
    {
        Assert.Null(GameArguments.DebugViewError(Rendition.DebugView.Probes, canTrace: false, "turned off with --no-trace"));
    }

    [Fact]
    public void Needs_a_name_after_debug_view()
    {
        var error = Assert.Throws<ArgumentException>(() => GameArguments.Parse(["--debug-view"]));
        Assert.Equal("--debug-view needs a value.", error.Message);
    }

    [Fact]
    public void The_trace_view_on_a_GPU_that_cant_trace_names_the_reason()
    {
        Assert.Equal(
            "--debug-view trace needs a GPU that can trace rays, and this one can't (turned off with --no-trace).",
            GameArguments.DebugViewError(Rendition.DebugView.Trace, canTrace: false, "turned off with --no-trace"));
    }

    [Fact]
    public void The_trace_view_on_a_GPU_that_can_trace_is_no_error()
    {
        Assert.Null(GameArguments.DebugViewError(Rendition.DebugView.Trace, canTrace: true, null));
    }

    [Fact]
    public void No_debug_view_is_no_error_even_without_tracing()
    {
        Assert.Null(GameArguments.DebugViewError(Rendition.DebugView.None, canTrace: false, "no VK_KHR_ray_query"));
    }

    [Fact]
    public void Reads_vsync()
    {
        Assert.True(GameArguments.Parse(["--vsync"]).Vsync);
        Assert.False(GameArguments.Parse([]).Vsync);
    }

    [Fact]
    public void Reads_stats_in_a_window_and_with_a_screenshot()
    {
        Assert.True(GameArguments.Parse(["--stats"]).Stats);
        Assert.True(GameArguments.Parse(["--stats", "--screenshot", "day.png"]).Stats);
        Assert.False(GameArguments.Parse([]).Stats);
    }

    [Fact]
    public void Log_input_is_an_argument()
    {
        Assert.True(GameArguments.Parse(["--log-input"]).LogInput);
        Assert.False(GameArguments.Parse([]).LogInput);
    }

    [Fact]
    public void Reads_debug_channels_split_by_commas()
    {
        Assert.Equal(["ai", "physics"], GameArguments.Parse(["--debug", "ai, physics,"]).DebugChannels);
        Assert.Null(GameArguments.Parse([]).DebugChannels);
    }

    [Fact]
    public void Debug_with_no_channels_says_how_to_name_them()
    {
        Assert.Equal(
            "--debug needs the debug channels to show, split by commas, such as ai,physics, not ' , '.",
            Assert.Throws<ArgumentException>(() => GameArguments.Parse(["--debug", " , "])).Message);
    }

    [Fact]
    public void Stats_cant_run_with_a_profile()
    {
        Assert.Equal(
            "--stats can't run with --profile, which measures the frames itself and writes what it found to its report.",
            Assert.Throws<ArgumentException>(() => GameArguments.Parse(["--stats", "--profile", "reef.txt"])).Message);
    }

    [Fact]
    public void Reads_no_materials_in_a_window_and_with_a_screenshot()
    {
        Assert.True(GameArguments.Parse(["--no-materials"]).NoMaterials);
        Assert.True(GameArguments.Parse(["--no-materials", "--screenshot", "day.png"]).NoMaterials);
        Assert.False(GameArguments.Parse(["--screenshot", "day.png"]).NoMaterials);
    }

    [Fact]
    public void Vsync_is_only_for_playing_in_a_window()
    {
        const string Message = "--vsync only works when playing in a window, so it can't run with --screenshot, --record or --profile.";

        Assert.Equal(Message, Assert.Throws<ArgumentException>(() => GameArguments.Parse(["--vsync", "--profile", "reef.txt"])).Message);
        Assert.Equal(Message, Assert.Throws<ArgumentException>(() => GameArguments.Parse(["--vsync", "--screenshot", "day.png"])).Message);
        Assert.Equal(
            Message,
            Assert.Throws<ArgumentException>(() => GameArguments.Parse(["--vsync", "--record", "clip.mp4", "--seconds", "1"])).Message);
    }

    [Fact]
    public void Reads_a_profile()
    {
        var arguments = GameArguments.Parse(["--seed", "7", "--ticks", "300", "--profile", "reef.txt", "--frames", "120"]);

        Assert.Equal(new GameArguments(7, 300, null, ProfilePath: "reef.txt", Frames: 120), arguments);
    }

    [Fact]
    public void Profiles_default_to_60_frames()
    {
        Assert.Equal(60, GameArguments.Parse(["--profile", "reef.txt"]).Frames);
    }

    [Fact]
    public void Leaves_the_games_own_options_alone()
    {
        Assert.Equal(new GameArguments(42, null, null), GameArguments.Parse(["--god-mode", "--seed", "42"]));
    }

    [Theory]
    [InlineData("--seed needs a value.", "--seed")]
    [InlineData("--seed needs a whole number, not 'soon'.", "--seed", "soon")]
    [InlineData("--seed needs a whole number, not '99999999999'.", "--seed", "99999999999")]
    [InlineData("--ticks needs a whole number, not 'many'.", "--ticks", "many", "--screenshot", "a.png")]
    [InlineData("--ticks can't be negative.", "--ticks", "-1", "--screenshot", "a.png")]
    [InlineData(
        "--ticks needs --screenshot, --record, --profile, --bake or --bake-check, because those are the only runs without a window so far.",
        "--ticks", "10")]
    [InlineData("--screenshot needs a value.", "--screenshot")]
    [InlineData("--record needs --seconds.", "--record", "clip.mp4")]
    [InlineData("--record needs a path ending in .mp4.", "--record", "clip.avi", "--seconds", "1")]
    [InlineData("--seconds needs a number above zero, not '0'.", "--record", "clip.mp4", "--seconds", "0")]
    [InlineData("--seconds needs a number above zero, not 'soon'.", "--record", "clip.mp4", "--seconds", "soon")]
    [InlineData("--fps must be above zero.", "--record", "clip.mp4", "--seconds", "1", "--fps", "0")]
    [InlineData(
        "--fps needs a whole number, not '99999999999'.", "--record", "clip.mp4", "--seconds", "1", "--fps", "99999999999")]
    [InlineData(
        "--screenshot, --record and --profile can't run together.",
        "--record", "clip.mp4", "--seconds", "1", "--screenshot", "a.png")]
    [InlineData("--seconds needs --record.", "--seconds", "1")]
    [InlineData("--frames needs --profile.", "--frames", "60")]
    [InlineData("--frames must be above zero.", "--profile", "reef.txt", "--frames", "0")]
    [InlineData("--frames needs a whole number, not '99999999999'.", "--profile", "reef.txt", "--frames", "99999999999")]
    [InlineData("--screenshot, --record and --profile can't run together.", "--profile", "reef.txt", "--screenshot", "a.png")]
    [InlineData(
        "--screenshot, --record and --profile can't run together.",
        "--profile", "reef.txt", "--record", "clip.mp4", "--seconds", "1")]
    [InlineData("--size needs a size like 1920x1080, not 'big'.", "--size", "big", "--screenshot", "a.png")]
    [InlineData("--size needs a size like 1920x1080, not '0x10'.", "--size", "0x10", "--screenshot", "a.png")]
    public void Refuses_a_bad_command_line_and_says_why(string message, params string[] args)
    {
        var thrown = Assert.Throws<ArgumentException>(() => GameArguments.Parse(args));
        Assert.Equal(message, thrown.Message);
    }

    [Fact]
    public void Reads_an_interface_scale_with_a_point_whatever_the_language()
    {
        var original = System.Globalization.CultureInfo.CurrentCulture;
        System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("sv-SE");
        try
        {
            Assert.Equal(1.5f, GameArguments.Parse(["--ui-scale", "1.5"]).UiScale);
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = original;
        }
    }

    [Fact]
    public void Render_scale_is_parsed_from_the_command_line()
    {
        var original = System.Globalization.CultureInfo.CurrentCulture;
        System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("sv-SE");
        try
        {
            Assert.Equal(1.5f, GameArguments.Parse(["--render-scale", "1.5", "--screenshot", "a.png"]).RenderScale);
            Assert.Equal(0.5f, GameArguments.Parse(["--render-scale", "0.5"]).RenderScale);
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = original;
        }
    }

    [Fact]
    public void No_render_scale_leaves_it_to_the_game()
    {
        Assert.Null(GameArguments.Parse([]).RenderScale);
    }

    [Theory]
    [InlineData("0.4")]
    [InlineData("3")]
    [InlineData("1,5")]
    [InlineData("big")]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    public void A_render_scale_must_be_from_half_to_two(string scale)
    {
        var error = Assert.Throws<ArgumentException>(() => GameArguments.Parse(["--render-scale", scale]));

        Assert.Equal($"--render-scale needs a number from 0.5 to 2, such as 1.5, not '{scale}'.", error.Message);
    }

    [Fact]
    public void Upscaler_is_parsed_from_the_command_line()
    {
        Assert.Equal(Upscaler.Fsr, GameArguments.Parse(["--upscaler", "fsr", "--screenshot", "a.png"]).Upscaler);
        Assert.Equal(Upscaler.Taa, GameArguments.Parse(["--upscaler", "taa"]).Upscaler);
        Assert.Equal(Upscaler.Stretch, GameArguments.Parse(["--upscaler", "stretch"]).Upscaler);
        Assert.Null(GameArguments.Parse([]).Upscaler);
    }

    [Theory]
    [InlineData("dlss")]
    [InlineData("FSR")]
    [InlineData("")]
    public void An_upscaler_must_be_taa_fsr_or_stretch(string name)
    {
        var error = Assert.Throws<ArgumentException>(() => GameArguments.Parse(["--upscaler", name]));

        Assert.Equal($"--upscaler needs taa, fsr or stretch, not '{name}'.", error.Message);
    }

    [Fact]
    public void An_upscaler_needs_a_value()
    {
        var error = Assert.Throws<ArgumentException>(() => GameArguments.Parse(["--upscaler"]));

        Assert.Equal("--upscaler needs a value.", error.Message);
    }

    [Fact]
    public void A_render_scale_needs_a_value()
    {
        var error = Assert.Throws<ArgumentException>(() => GameArguments.Parse(["--render-scale"]));

        Assert.Equal("--render-scale needs a value.", error.Message);
    }

    [Fact]
    public void No_interface_scale_leaves_it_to_the_game()
    {
        Assert.Null(GameArguments.Parse([]).UiScale);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-2")]
    [InlineData("big")]
    [InlineData("Infinity")]
    public void An_interface_scale_must_be_a_number_above_zero(string scale)
    {
        var error = Assert.Throws<ArgumentException>(() => GameArguments.Parse(["--ui-scale", scale]));

        Assert.Equal($"--ui-scale needs a number above zero, such as 2 or 1.5, not '{scale}'.", error.Message);
    }

    [Fact]
    public void Bake_is_parsed()
    {
        var arguments = GameArguments.Parse(["--bake", "--ticks", "30", "--seed", "1"]);

        Assert.True(arguments.Bake);
        Assert.False(arguments.BakeCheck);
        Assert.Equal(30, arguments.Ticks);
        Assert.Equal(1, arguments.Seed);
        Assert.Equal(BakeQuality.Final, arguments.BakeQuality);
        Assert.False(GameArguments.Parse([]).Bake);
    }

    [Fact]
    public void Bake_check_is_parsed_with_ticks()
    {
        var arguments = GameArguments.Parse(["--bake-check", "--ticks", "30"]);

        Assert.True(arguments.BakeCheck);
        Assert.False(arguments.Bake);
        Assert.Equal(30, arguments.Ticks);
        Assert.False(GameArguments.Parse([]).BakeCheck);
    }

    [Theory]
    [InlineData("preview", BakeQuality.Preview)]
    [InlineData("final", BakeQuality.Final)]
    public void Bake_quality_reads_preview_and_final(string name, BakeQuality expected)
    {
        Assert.Equal(expected, GameArguments.Parse(["--bake", "--bake-quality", name]).BakeQuality);
    }

    [Fact]
    public void An_unknown_bake_quality_throws()
    {
        var error = Assert.Throws<ArgumentException>(() => GameArguments.Parse(["--bake", "--bake-quality", "draft"]));

        Assert.Equal("--bake-quality needs preview or final, not 'draft'.", error.Message);
    }

    [Fact]
    public void Bake_with_screenshot_throws()
    {
        var error = Assert.Throws<ArgumentException>(() => GameArguments.Parse(["--bake", "--screenshot", "day.png"]));

        Assert.Equal("--bake can't run with --screenshot.", error.Message);
    }

    [Theory]
    [InlineData("--bake", "--record", "clip.mp4", "--seconds", "1")]
    [InlineData("--bake", "--profile", "reef.txt")]
    [InlineData("--bake", "--bake-check")]
    [InlineData("--bake-check", "--screenshot", "day.png")]
    [InlineData("--check-content", "--screenshot", "day.png")]
    [InlineData("--check-content", "--bake")]
    [InlineData("--check-content", "--bake-check")]
    public void Bake_or_bake_check_with_another_run_names_both(params string[] args)
    {
        var error = Assert.Throws<ArgumentException>(() => GameArguments.Parse(args));

        Assert.Equal($"{args[0]} can't run with {args[1]}.", error.Message);
    }

    [Theory]
    [InlineData(null, 60, 120)]
    [InlineData(null, 30, 60)]
    [InlineData(5L, 60, 5)]
    public void Bake_plays_two_seconds_unless_ticks_are_given(long? ticks, int ticksPerSecond, long played)
    {
        Assert.Equal(played, Game.BakeTicks(ticks, ticksPerSecond));
    }

    [Fact]
    public void A_bake_that_cannot_be_made_prints_its_message_on_one_line_instead_of_throwing()
    {
        var error = new StringWriter();

        bool made = Game.TryBake(() => throw new InvalidOperationException("--bake found nothing."), error);

        Assert.False(made);
        Assert.Equal("--bake found nothing." + Environment.NewLine, error.ToString());
    }

    [Fact]
    public void A_bake_that_is_made_prints_nothing()
    {
        var error = new StringWriter();
        int ran = 0;

        bool made = Game.TryBake(() => ran++, error);

        Assert.True(made);
        Assert.Equal(1, ran);
        Assert.Equal("", error.ToString());
    }

    [Fact]
    public void A_bake_that_fails_another_way_is_not_hidden()
    {
        var error = Assert.Throws<IOException>(() => Game.TryBake(() => throw new IOException("disk full"), new StringWriter()));

        Assert.Equal("disk full", error.Message);
    }

    [Fact]
    public void A_gpu_lost_while_baking_is_not_hidden()
    {
        var error = new StringWriter();

        Assert.Throws<GpuLostException>(() => Game.TryBake(() => throw new GpuLostException(), error));

        Assert.Equal("", error.ToString());
    }

    [Fact]
    public void Bake_quality_without_bake_throws()
    {
        var error = Assert.Throws<ArgumentException>(() => GameArguments.Parse(["--bake-quality", "preview"]));

        Assert.Equal("--bake-quality needs --bake.", error.Message);
    }

    [Theory]
    [InlineData("low")]
    [InlineData("medium")]
    [InlineData("high")]
    [InlineData("ultra")]
    [InlineData("fastest")]
    [InlineData("auto")]
    [InlineData("profiles/mine.json")]
    public void Reads_a_graphics_profile(string name)
    {
        Assert.Equal(name, GameArguments.Parse(["--graphics", name]).GraphicsProfile);
    }

    [Fact]
    public void A_graphics_profile_it_does_not_know_is_refused()
    {
        var error = Assert.Throws<ArgumentException>(() => GameArguments.Parse(["--graphics", "potato"]));

        Assert.Equal("--graphics needs low, medium, high, ultra, fastest, auto or a profile ending in .json, not 'potato'.", error.Message);
    }

    [Fact]
    public void Flags_win_over_the_graphics_profile()
    {
        var graphics = new Graphics();
        var arguments = GameArguments.Parse(["--graphics", "low", "--render-scale", "1", "--vsync"]);

        Game.ApplyGraphicsArguments(graphics, arguments, gpu: null);

        Assert.Equal(1024, graphics.Shadowing.ShadowResolution);
        Assert.False(graphics.Lighting.Reflections);
        Assert.Equal(1f, graphics.Screen.RenderScale);
        Assert.True(graphics.Screen.Vsync);
    }

    [Fact]
    public void Auto_graphics_waits_for_the_gpu()
    {
        var graphics = new Graphics();
        var arguments = GameArguments.Parse(["--graphics", "auto", "--no-materials"]);

        Game.ApplyGraphicsArguments(graphics, arguments, gpu: null);

        Assert.Equal(2048, graphics.Shadowing.ShadowResolution);
        Assert.True(graphics.Lighting.Reflections);
        Assert.False(graphics.Surfaces.Materials);
    }

    [Fact]
    public void Auto_graphics_picks_low_for_a_gpu_built_into_the_processor()
    {
        var graphics = new Graphics();
        var arguments = GameArguments.Parse(["--graphics", "auto"]);

        Game.ApplyGraphicsArguments(graphics, arguments, new GpuInfo("Laptop GPU", GpuKind.Integrated, 1L << 30, false, GpuBackend.Vulkan));

        Assert.Equal(0.75f, graphics.Screen.RenderScale);
        Assert.Equal(1024, graphics.Shadowing.ShadowResolution);
        Assert.False(graphics.Lighting.Reflections);
    }

    [Fact]
    public void A_graphics_profile_file_is_read()
    {
        string folder = Directory.CreateTempSubdirectory("super-arguments-").FullName;
        try
        {
            string path = Path.Combine(folder, "mine.json");
            File.WriteAllText(path, """{ "Picture": { "Bloom": false }, "Shadowing": { "ShadowCascades": 1 } }""");
            var graphics = new Graphics();

            Game.ApplyGraphicsArguments(graphics, GameArguments.Parse(["--graphics", path]), gpu: null);

            Assert.False(graphics.Picture.Bloom);
            Assert.Equal(1, graphics.Shadowing.ShadowCascades);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Theory]
    [InlineData("fastest")]
    [InlineData("low")]
    [InlineData("ultra")]
    public void A_graphics_preset_keeps_the_games_vsync_and_frame_limits(string preset)
    {
        var graphics = new Graphics { Screen = { Vsync = true, MaxFramesPerSecond = 120, UnfocusedMaxFramesPerSecond = 0 } };

        Game.ApplyGraphicsArguments(graphics, GameArguments.Parse(["--graphics", preset]), gpu: null);

        Assert.True(graphics.Screen.Vsync);
        Assert.Equal(120, graphics.Screen.MaxFramesPerSecond);
        Assert.Equal(0, graphics.Screen.UnfocusedMaxFramesPerSecond);
    }

    [Theory]
    [InlineData("low")]
    [InlineData("high")]
    public void A_graphics_preset_keeps_whether_the_game_draws_on_demand(string preset)
    {
        var on = new Graphics { Screen = { DrawOnDemand = true } };
        var off = new Graphics();

        Game.ApplyGraphicsArguments(on, GameArguments.Parse(["--graphics", preset]), gpu: null);
        Game.ApplyGraphicsArguments(off, GameArguments.Parse(["--graphics", preset]), gpu: null);

        Assert.True(on.Screen.DrawOnDemand);
        Assert.False(off.Screen.DrawOnDemand);
    }

    [Theory]
    [InlineData("""{ "Screen": { "RenderScale": 1 } }""", true)]
    [InlineData("""{ "Screen": { "DrawOnDemand": false } }""", false)]
    public void A_graphics_profile_file_changes_drawing_on_demand_only_when_it_names_it(string profile, bool expected)
    {
        string folder = Directory.CreateTempSubdirectory("super-arguments-").FullName;
        try
        {
            string path = Path.Combine(folder, "mine.json");
            File.WriteAllText(path, profile);
            var graphics = new Graphics { Screen = { DrawOnDemand = true } };

            Game.ApplyGraphicsArguments(graphics, GameArguments.Parse(["--graphics", path]), gpu: null);

            Assert.Equal(expected, graphics.Screen.DrawOnDemand);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void Auto_graphics_keeps_the_games_frame_limits_once_the_gpu_is_known()
    {
        var graphics = new Graphics { Screen = { MaxFramesPerSecond = 120, UnfocusedMaxFramesPerSecond = 0 } };

        Game.ApplyGraphicsArguments(graphics, GameArguments.Parse(["--graphics", "auto"]), new GpuInfo("Laptop GPU", GpuKind.Integrated, 1L << 30, false, GpuBackend.Vulkan));

        Assert.Equal(0.75f, graphics.Screen.RenderScale);
        Assert.Equal(120, graphics.Screen.MaxFramesPerSecond);
        Assert.Equal(0, graphics.Screen.UnfocusedMaxFramesPerSecond);
    }

    [Fact]
    public void A_graphics_profile_file_changes_only_the_frame_limits_it_names()
    {
        string folder = Directory.CreateTempSubdirectory("super-arguments-").FullName;
        try
        {
            string path = Path.Combine(folder, "mine.json");
            File.WriteAllText(path, """{ "Extends": "Low", "Screen": { "MaxFramesPerSecond": 60, "RenderScale": 1 } }""");
            var graphics = new Graphics { Screen = { Vsync = true, MaxFramesPerSecond = 120, UnfocusedMaxFramesPerSecond = 0 } };

            Game.ApplyGraphicsArguments(graphics, GameArguments.Parse(["--graphics", path]), gpu: null);

            Assert.Equal(60, graphics.Screen.MaxFramesPerSecond);
            Assert.Equal(1f, graphics.Screen.RenderScale);
            Assert.True(graphics.Screen.Vsync);
            Assert.Equal(0, graphics.Screen.UnfocusedMaxFramesPerSecond);
            Assert.Equal(1024, graphics.Shadowing.ShadowResolution);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void A_missing_graphics_profile_file_is_named()
    {
        var arguments = GameArguments.Parse(["--graphics", "nowhere/mine.json"]);

        var error = Assert.Throws<ArgumentException>(() => Game.ApplyGraphicsArguments(new Graphics(), arguments, gpu: null));

        Assert.Equal("--graphics can't find the profile 'nowhere/mine.json'.", error.Message);
    }
}
