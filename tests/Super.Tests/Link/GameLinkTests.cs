using System.Net.Sockets;
using System.Numerics;
using Super.Testing;

namespace Super.Tests.Link;

[Collection(LinkCollection.Name)]
[Trait("Speed", "Slow")]
public class GameLinkTests
{
    /// <summary>Speakers that never have room for more.</summary>
    private sealed class Silence : IAudioSink
    {
        public int Free() => 0;

        public void Queue(ReadOnlySpan<float> samples)
        {
        }

        public void KeepPlaying()
        {
        }

        public void Dispose()
        {
        }
    }

    [Fact]
    public void Says_who_it_is_first_with_the_version_of_what_is_said()
    {
        using var stage = new LinkStage();
        using var program = stage.Call();

        Assert.Equal(["super-link 1", "game \"My \\\"game\\\"\" 50", "playing"], program.Until("playing"));
    }

    [Fact]
    public void Tells_of_nothing_until_it_is_asked()
    {
        using var stage = new LinkStage();
        stage.World.Spawn(Transform.Identity);
        using var program = stage.Call();
        program.Until("playing");

        for (int i = 0; i < 5; i++)
        {
            stage.Frame();
        }

        program.Send("unwatch entities");
        Assert.Equal("ok 1", program.Next());
    }

    [Fact]
    public void Pauses_steps_and_goes_on()
    {
        using var stage = new LinkStage();
        using var program = stage.Call();
        program.Until("playing");

        program.Send("pause");
        Assert.Equal(["paused", "ok 1"], program.Until("ok"));
        long paused = stage.Host.Time.Tick;
        Assert.Equal(0, stage.Frame());
        Assert.True(stage.Link.Paused);
        // What's drawn is where the last tick left things, and not somewhere before it.
        Assert.Equal(1f, stage.Clock.Blend);

        program.Send("step");
        program.Until("ok 2");
        Assert.Equal(paused + 1, stage.Host.Time.Tick);

        program.Send("step 7");
        program.Until("ok 3");
        Assert.Equal(paused + 8, stage.Host.Time.Tick);
        Assert.True(stage.Link.Paused);

        program.Send("resume");
        Assert.Equal(["playing", "ok 4"], program.Until("ok"));
        Assert.False(stage.Link.Paused);
        stage.Frame();
        stage.Frame();
        Assert.True(stage.Host.Time.Tick > paused + 8);
    }

    [Fact]
    public void Step_pauses_a_game_that_plays()
    {
        using var stage = new LinkStage();
        using var program = stage.Call();
        program.Until("playing");

        program.Send("step");
        Assert.Equal(["paused", "ok 1"], program.Until("ok"));

        Assert.True(stage.Link.Paused);
    }

    [Fact]
    public void Goes_on_when_the_program_that_paused_it_leaves_and_takes_the_next_call()
    {
        using var stage = new LinkStage();
        var program = stage.Call();
        program.Send("pause");
        program.Until("ok 1");
        Assert.True(stage.Link.Paused);

        program.Dispose();
        var limit = DateTime.UtcNow.AddSeconds(20);
        while (stage.Link.Paused)
        {
            Assert.True(DateTime.UtcNow < limit, "The game stayed paused.");
            stage.Frame();
            Thread.Sleep(1);
        }

        using var next = stage.Call();
        Assert.Equal("playing", next.Until("playing")[^1]);
    }

    [Fact]
    public void Takes_one_program_at_a_time()
    {
        using var stage = new LinkStage();
        using var first = stage.Call();
        first.Until("playing");

        using var second = stage.Call();

        Assert.Equal("super-link 1", second.Next());
        Assert.Equal("refused 0 \"Another program is on this game's link.\"", second.Next());
        Assert.Null(second.Next());
        first.Send("pause");
        first.Until("ok 1");
    }

    [Theory]
    [InlineData("dance", "There's no request dance. This game knows watch, unwatch, pause, step, resume, set, files, hold, release and capture.")]
    [InlineData("", "There's no request here. This game knows watch, unwatch, pause, step, resume, set, files, hold, release and capture.")]
    [InlineData("step 0", "step takes a number of ticks from 1 to 10000.")]
    [InlineData("step 10001", "step takes a number of ticks from 1 to 10000.")]
    [InlineData("step far", "step takes a number of ticks from 1 to 10000.")]
    [InlineData("watch birds", "There's nothing called birds to watch. There is log and entities.")]
    public void Refuses_what_it_does_not_know_and_goes_on(string request, string why)
    {
        using var stage = new LinkStage();
        using var program = stage.Call();
        program.Until("playing");

        program.Send(request);
        program.Send("super-link 2 from the future");

        Assert.Equal($"refused 1 \"{why}\"", program.Next());
        Assert.Equal("ok 2", program.Next());
        Assert.False(stage.Link.Paused);
    }

    [Fact]
    public void Tells_what_the_game_prints_and_still_prints_it()
    {
        var (before, printed) = (Console.Out, new StringWriter());
        Console.SetOut(printed);
        try
        {
            using var stage = new LinkStage();
            using var program = stage.Call();
            program.Until("playing");
            Console.WriteLine("before");
            program.Send("watch log");
            program.Until("ok 1");

            Console.Write("one ");
            Console.WriteLine("line");
            Console.Error.WriteLine("a \"bad\"\ttwo\r\nlines");
            Console.WriteLine(12);

            Assert.Equal(
                ["log \"one line\"", "error \"a \\\"bad\\\"\\ttwo\"", "error \"lines\"", "log \"12\""],
                Enumerable.Range(0, 4).Select(_ => program.Next()));
            Assert.Equal($"before{Environment.NewLine}one line{Environment.NewLine}12{Environment.NewLine}", printed.ToString());
        }
        finally
        {
            Console.SetOut(before);
        }
    }

    [Fact]
    public void Never_waits_for_a_program_that_does_not_read_which_then_gets_the_world_as_it_is()
    {
        var before = Console.Error;
        Console.SetError(TextWriter.Null);
        using var stage = new LinkStage();
        var entities = Enumerable.Range(0, 2000).Select(_ => stage.World.Spawn(Transform.Identity)).ToArray();
        stage.Host.Game.Each = () =>
        {
            foreach (var entity in entities)
            {
                stage.World.Get<Transform>(entity).Position.X += 1f;
            }
        };
        var program = stage.Call();
        program.Send("watch entities");
        program.Send("watch log");
        program.Until("ok 2");

        // Far more than a socket holds: 300 worlds of 2000 lines each, and more lines printed than wait their turn.
        for (int i = 0; i < 300; i++)
        {
            stage.Frame();
        }

        for (int i = 0; i < LinkOutbox.Most + 500; i++)
        {
            Console.Error.WriteLine("so much");
        }

        Console.SetError(before);
        stage.Host.Game.Each = null;
        stage.Frame();
        float last = stage.World.Get<Transform>(entities[0]).Position.X;
        long tick = stage.Host.Time.Tick;

        string id = LinkLines.Id(entities[0]);
        string? told = null;
        bool dropped = false;
        int worlds = 0;
        for (string line = program.Next()!; ; line = program.Next()!)
        {
            dropped |= line.StartsWith("dropped ", StringComparison.Ordinal);
            told = line.StartsWith($"set {id} transform ", StringComparison.Ordinal) ? line : told;
            worlds += line.StartsWith("tick ", StringComparison.Ordinal) ? 1 : 0;
            if (line.StartsWith("tick ", StringComparison.Ordinal) && long.Parse(line[5..]) >= tick)
            {
                break;
            }
        }

        Assert.Contains($"\"position\":[{last},0,0]", told);
        Assert.True(dropped, "It wasn't told that lines were dropped.");
        Assert.InRange(worlds, 1, 100);
    }

    [Fact]
    public void Takes_its_file_away_and_hangs_up_when_the_game_ends()
    {
        using var stage = new LinkStage();
        using var program = stage.Call();
        program.Until("playing");
        Assert.True(Path.Exists(stage.Path));

        stage.Link.Dispose();

        Assert.False(Path.Exists(stage.Path));
        Assert.Throws<AggregateException>(() => program.Next() ?? throw new AggregateException());
    }

    /// <summary>Closing the line under a thread that's still sending could hold up the end of the game.</summary>
    [Fact]
    public async Task Ends_at_once_while_a_program_that_does_not_read_is_still_being_told()
    {
        using var stage = new LinkStage();
        for (int i = 0; i < 20_000; i++)
        {
            stage.World.Spawn(Transform.Identity);
        }

        using var program = stage.Call();
        program.Send("watch entities");
        program.Until("ok 1");
        stage.Frame();
        stage.Frame();

        await Task.Run(stage.Link.Dispose).WaitAsync(TimeSpan.FromSeconds(20));
    }

    /// <summary>An error on a thread of the link's own would end the game, so the test run itself is what fails.</summary>
    [Fact]
    public void Lives_through_a_line_that_is_cut_before_its_threads_start()
    {
        using var stage = new LinkStage();
        string path = stage.Path + "2";
        using var listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        listener.Bind(new UnixDomainSocketEndPoint(path));
        listener.Listen();
        for (int i = 0; i < 20; i++)
        {
            using var program = new LinkProgram(path, () => { });
            var caller = new LinkCaller(listener.Accept(), LinkValues.Options(stage.Host.Content), "hello");
            caller.Dispose();
            caller.Start();
        }

        using var next = stage.Call();
        next.Send("pause");
        next.Until("ok 1");
    }

    [Fact]
    public async Task Goes_on_with_its_frames_while_a_program_asks_faster_than_it_can_answer()
    {
        using var stage = new LinkStage();
        stage.Host.Game.Each = () => Thread.Sleep(1);
        using var program = stage.Call();
        program.Until("playing");
        using var done = new CancellationTokenSource();
        var asking = Task.Run(() =>
        {
            while (!done.IsCancellationRequested)
            {
                program.Send("step");
            }
        });
        var reading = Task.Run(() =>
        {
            program.Meanwhile = () => { };
            while (!done.IsCancellationRequested)
            {
                program.Next();
            }
        });
        try
        {
            for (int i = 0; i < 10; i++)
            {
                await Task.Run(stage.Frame).WaitAsync(TimeSpan.FromSeconds(10));
            }
        }
        finally
        {
            done.Cancel();
            stage.Link.Dispose();
            await Task.WhenAll(asking, reading).ContinueWith(_ => { }, TaskScheduler.Default);
        }
    }

    [Fact]
    public void Refuses_to_step_a_game_that_an_error_stopped_and_tells_what_the_failed_tick_changed()
    {
        using var stage = new LinkStage(keepsRunning: true);
        var entity = stage.World.Spawn(new Health(1));
        var (program, _) = stage.Watch();
        program.Send("pause");
        program.Until("ok 2");
        stage.Host.Game.Each = () =>
        {
            stage.World.Get<Health>(entity).Amount = 7;
            throw new InvalidOperationException("bad day");
        };

        program.Send("step 3");

        Assert.Equal("refused 3 \"An error stopped the game after 0 of the 3 ticks, until its code or content changes: bad day\"", program.Until("refused")[^1]);
        Assert.Contains($"set {LinkLines.Id(entity)} health {{\"amount\":7}}", program.Until("tick"));
    }

    [Fact]
    public async Task Sends_the_last_lines_the_game_printed_before_it_ended()
    {
        var before = Console.Out;
        Console.SetOut(TextWriter.Null);
        using var stage = new LinkStage();
        using var program = stage.Call();
        program.Send("watch log");
        program.Until("ok 1");
        program.Meanwhile = () => { };

        // More than a socket holds, so some still wait when the game ends.
        string much = new('x', 500);
        for (int i = 0; i < 2000; i++)
        {
            Console.Out.WriteLine($"{much} {i}");
        }

        var ending = Task.Run(stage.Link.Dispose);
        var told = program.Rest();
        await ending;
        Console.SetOut(before);

        Assert.Equal($"log \"{much} 1999\"", told[^1]);
        Assert.Equal(2000, told.Count);
    }

    [Fact]
    public void Takes_a_program_that_hangs_up_and_calls_again_at_once()
    {
        using var stage = new LinkStage();
        for (int i = 0; i < 100; i++)
        {
            using var program = stage.Call();
            program.Next();
            Assert.StartsWith("game ", program.Next());
        }
    }

    [Fact]
    public void Answers_a_program_that_has_no_more_to_ask_and_then_hangs_up()
    {
        using var stage = new LinkStage();
        var entity = stage.World.Spawn(new Health(4));
        using var program = stage.Call();
        program.Send("step 10");
        program.Send("watch entities");
        program.EndAsking();

        var told = program.Rest();

        Assert.Equal(["playing", "paused", "ok 1", "ok 2"], told.Skip(2).Take(4));
        Assert.Contains($"set {LinkLines.Id(entity)} health {{\"amount\":4}}", told);
        Assert.StartsWith("tick ", told[^1]);
        stage.Frame();
        Assert.False(stage.Link.Paused);
    }

    [Fact]
    public void Ends_in_peace_when_the_folder_of_its_file_is_gone()
    {
        using var stage = new LinkStage();
        string folder = Directory.CreateTempSubdirectory("link").FullName;
        using var console = new LinkConsole();
        var link = GameLink.Open(Path.Combine(folder, "game"), "Game", stage.Host, stage.Scenes, console);
        Directory.Delete(folder, recursive: true);

        link.Dispose();
    }

    [Fact]
    public void Takes_over_the_file_of_a_game_that_was_killed()
    {
        using var stage = new LinkStage();
        string path = stage.Path + "2";
        using (var killed = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified))
        {
            // A socket that's closed takes its file away. Under another name it finds none.
            killed.Bind(new UnixDomainSocketEndPoint(path + "3"));
            killed.Listen();
            File.Move(path + "3", path);
        }

        Assert.True(Path.Exists(path));
        using var console = new LinkConsole();
        using var link = GameLink.Open(path, "Game", stage.Host, stage.Scenes, console);
        using var program = new LinkProgram(path, () => link.Step(stage.Clock, 0));

        Assert.Equal("playing", program.Until("playing")[^1]);
    }

    [Fact]
    public void Leaves_the_file_of_a_game_that_still_listens()
    {
        using var stage = new LinkStage();
        using var console = new LinkConsole();

        Assert.Throws<ArgumentException>(() => GameLink.Open(stage.Path, "Game", stage.Host, stage.Scenes, console));

        using var program = stage.Call();
        Assert.Equal("playing", program.Until("playing")[^1]);
    }

    [Fact]
    public void A_pause_and_a_recording_each_keep_the_sound_until_both_are_over()
    {
        using var stage = new LinkStage();
        var device = stage.Host.Audio.Device;
        device.UseOutput(new Silence(), TextWriter.Null);
        using var program = stage.Call();
        program.Send("pause");
        program.Until("ok 1");
        device.StartRecording(new AudioRecording(new MemoryStream()));

        // Once with the pause first, and once with the recording first.
        program.Send("resume");
        program.Until("ok 2");
        Assert.True(device.Manual, "The recording lost its sound.");
        program.Send("pause");
        program.Send("resume");
        program.Until("ok 4");
        Assert.True(device.Manual, "The recording lost its sound.");

        program.Send("pause");
        program.Until("ok 5");
        device.StopRecording();
        Assert.True(device.Manual, "The speakers play while the game is paused.");

        program.Send("resume");
        program.Until("ok 6");
        Assert.False(device.Manual);
    }

    [Fact]
    public void Leaves_a_file_alone_that_is_at_its_path_already()
    {
        using var stage = new LinkStage();
        string path = stage.Path + "-save.json";
        File.WriteAllText(path, "precious");
        using var console = new LinkConsole();

        var error = Assert.Throws<ArgumentException>(() => GameLink.Open(path, "Game", stage.Host, stage.Scenes, console));

        Assert.Contains($"--link can't listen at '{path}'", error.Message);
        Assert.Equal("precious", File.ReadAllText(path));
    }

    [Fact]
    public void Is_not_there_for_a_game_that_was_not_run_from_source()
    {
        string folder = Directory.CreateTempSubdirectory("link").FullName;
        try
        {
            string content = Directory.CreateDirectory(Path.Combine(folder, "content")).FullName;

            var error = Assert.Throws<ArgumentException>(() => LinkListener.RequireSource(new CookedFolder(content)));
            Assert.Contains("A published game has no link.", error.Message);

            new DevSettings([content], "super-cook.dll", "desktop").Write(Path.Combine(folder, DevSettings.FileName));
            LinkListener.RequireSource(new CookedFolder(content));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
