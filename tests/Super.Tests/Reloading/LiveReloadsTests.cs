using Microsoft.Extensions.Time.Testing;
using Rendition;
using Super.Testing;

namespace Super.Tests.Reloading;

// Real shaders are compiled in a temp folder, and only what puts them on the GPU is stood in for.
public sealed class LiveReloadsTests : IDisposable
{
    private const string Good = "#version 460\nlayout(location = 0) out vec4 color;\nvoid main() { color = vec4(1.0); }\n";
    private const string Wrong = "#version 460\nvoid main() { missing; }\n";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "super-live-reloads-" + Guid.NewGuid().ToString("N"));
    private readonly FakeTimeProvider _time = new();
    private readonly MemoryContent _files = new() { ["items/axe.json"] = LiveReloadTests.Axe(1) };
    private readonly List<string> _log = [];
    private readonly List<string> _swapped = [];
    private readonly ReloadStatus _status;
    private readonly Content _content;
    private readonly ShaderWatch _shaders;
    private readonly LiveReloads _reloads;
    private string? _refuses;
    private bool _losesGpu;

    public LiveReloadsTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "src"));
        Directory.CreateDirectory(Path.Combine(_root, "out"));
        string[] real = File.ReadAllLines(Path.Combine(ShaderWatch.DefaultFolder, "Rendition.sources"));
        File.WriteAllLines(Path.Combine(_root, "out", "Test.sources"), [real[0], real[1], Path.Combine(_root, "src"), Path.Combine(_root, "src")]);
        _shaders = ShaderWatch.Open(Path.Combine(_root, "out"), _ => { })!;

        _content = new Content(_files);
        _content.LoadAll<LiveReloadTests.Item>("items");
        _status = new ReloadStatus(_time);
        _status.Watch(CodeReloads.DotnetWatch, restarted: false);
        _status.Saves.Ready = true;
        _reloads = new LiveReloads(_status, _content.Data.Live, _shaders, Swap, _log.Add);
    }

    private string? Text => _status.Line?.Text;

    public void Dispose()
    {
        _reloads.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    private void Swap(IReadOnlySet<string> names)
    {
        if (_losesGpu)
        {
            throw new GpuLostException();
        }

        if (_refuses is not null)
        {
            throw new InvalidOperationException(_refuses);
        }

        _swapped.AddRange(names);
    }

    private void SaveShader(string name, string text)
    {
        string path = Path.Combine(_root, "src", name);
        File.WriteAllText(path, text);
        _shaders.Compile([path]);
    }

    private void SaveItem(string text)
    {
        _files["items/axe.json"] = text;
        _content.Data.Reload(TextWriter.Null);
    }

    [Fact]
    public void Nothing_saved_asks_for_no_frame_and_changes_nothing()
    {
        Assert.False(_reloads.Poll());

        Assert.Equal("Up to date · started just now", Text);
    }

    [Fact]
    public void A_saved_shader_is_swapped_in_and_asks_for_a_frame()
    {
        SaveShader("plain.frag", Good);

        Assert.True(_reloads.Poll());

        Assert.Equal(["plain.frag"], _swapped);
        Assert.Equal("Up to date · shaders updated just now", Text);
        Assert.False(_reloads.Poll());
    }

    [Fact]
    public void A_shader_that_does_not_compile_is_named_until_it_does()
    {
        SaveShader("plain.frag", Wrong);
        _reloads.Poll();
        Assert.Equal("plain.frag not reloaded · see the console", Text);

        SaveShader("plain.frag", Good);
        _reloads.Poll();
        Assert.Equal("Up to date · shaders updated just now", Text);
    }

    // Shaders compile on another thread, so the game can look at any moment between two of its steps.
    [Fact]
    public async Task A_shader_that_compiles_again_is_never_up_to_date_before_it_is_in()
    {
        const int Rounds = 20_000;
        using var next = new Barrier(2);
        var compiler = Task.Run(() =>
        {
            for (int round = 0; round < Rounds; round++)
            {
                _shaders.Results.Failed("plain.frag");
                next.SignalAndWait();

                // A little later each round, so it lands in every part of the game's look.
                Thread.SpinWait(round % 100);
                _shaders.Results.Compiled("plain.frag");
                next.SignalAndWait();
            }
        });
        var seen = new HashSet<string?>();
        for (int round = 0; round < Rounds; round++)
        {
            next.SignalAndWait();
            _time.Advance(TimeSpan.FromSeconds(20));
            do
            {
                _reloads.Poll();
            }
            while (Text == "plain.frag not reloaded · see the console");

            seen.Add(Text);
            next.SignalAndWait();
            _reloads.Poll();
        }

        await compiler;
        Assert.Equal(["Up to date · shaders updated just now"], seen);
    }

    [Fact]
    public void A_shader_the_game_cannot_take_in_is_named_until_it_can()
    {
        _refuses = "No such texture.";
        SaveShader("plain.frag", Good);

        Assert.True(_reloads.Poll());

        Assert.Equal("plain.frag not reloaded · see the console", Text);
        Assert.Equal(["Could not swap in plain.frag, so the game keeps the old one: No such texture."], _log);

        // Another shader that goes in doesn't make this one right.
        _refuses = null;
        SaveShader("other.frag", Good);
        _reloads.Poll();
        Assert.Equal("plain.frag not reloaded · see the console", Text);

        SaveShader("plain.frag", Good);
        _reloads.Poll();
        Assert.Equal("Up to date · shaders updated just now", Text);
    }

    [Fact]
    public void A_gpu_lost_while_a_shader_goes_in_ends_the_game_rather_than_keeping_the_old_shader()
    {
        _losesGpu = true;
        SaveShader("plain.frag", Good);

        Assert.Throws<GpuLostException>(() => _reloads.Poll());

        Assert.Empty(_log);
    }

    [Fact]
    public void A_shader_that_fails_both_ways_is_counted_once()
    {
        _refuses = "No such texture.";
        SaveShader("plain.frag", Good);
        _reloads.Poll();
        SaveShader("plain.frag", Wrong);

        _reloads.Poll();

        Assert.Equal("plain.frag not reloaded · see the console", Text);
    }

    [Fact]
    public void Shaders_from_another_commit_ask_for_a_restart()
    {
        _shaders.Results.NeedsRestart = true;

        Assert.False(_reloads.Poll());

        Assert.Equal("Shaders are from another commit · restart to use them", Text);
    }

    [Fact]
    public void Saved_content_says_whether_the_game_has_it()
    {
        SaveItem("{ \"id\": \"axe\", \"power\": \"lots\" }");
        _reloads.Poll();
        Assert.Equal("Content not reloaded · see the console", Text);

        SaveItem(LiveReloadTests.Axe(2));
        _reloads.Poll();
        Assert.Equal("Up to date · content updated just now", Text);

        // One reload is told of once, so it grows old.
        _time.Advance(TimeSpan.FromSeconds(20));
        _reloads.Poll();
        Assert.Equal("Up to date · content updated 20 s ago", Text);
    }

    [Theory]
    [InlineData("1", true, "DotnetWatch")]
    [InlineData("2", false, "DotnetWatch")]
    [InlineData(null, true, "Ide")]
    [InlineData(null, false, "Never")]
    public void Knows_how_saved_code_gets_in(string? watchIteration, bool hotReload, string expected)
    {
        Assert.Equal(expected, LiveReloads.CodeGetsIn(watchIteration, hotReload).ToString());
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("1", false)]
    [InlineData("2", true)]
    public void Knows_a_restart_by_dotnet_watch(string? watchIteration, bool restarted)
    {
        Assert.Equal(restarted, LiveReloads.WasRestarted(watchIteration));
    }
}
