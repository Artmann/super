using Microsoft.Extensions.Time.Testing;

namespace Super.Tests.Reloading;

public class ReloadStatusTests
{
    private readonly FakeTimeProvider _time = new();
    private readonly ReloadStatus _status;

    public ReloadStatusTests() => _status = new ReloadStatus(_time);

    private void Watch(CodeReloads code = CodeReloads.DotnetWatch, bool restarted = false)
    {
        _status.Watch(code, restarted);
        _status.Saves.Running("Player.cs", 1);
        _status.Saves.Ready = true;
    }

    private void Save(string file = "Player.cs", ulong text = 2) => _status.Saves.Saved(file, text, _time.GetTimestamp());

    private void Apply() => _status.Saves.Applied(_time.GetTimestamp());

    private void Wait(double seconds) => _time.Advance(TimeSpan.FromSeconds(seconds));

    private string? Text => _status.Line?.Text;

    [Fact]
    public void Nothing_is_shown_and_no_key_is_taken_until_the_sources_are_watched()
    {
        Assert.Null(_status.Line);
        Assert.False(_status.TakeKey(Key.F2, pressed: true));
        Assert.True(_status.Shown);

        Watch();

        Assert.Equal("Up to date · started just now", Text);
    }

    [Fact]
    public void Nothing_is_claimed_until_the_sources_were_read()
    {
        _status.Watch(CodeReloads.DotnetWatch, restarted: false);
        Assert.Null(_status.Line);

        _status.Saves.Ready = true;
        Assert.NotNull(_status.Line);
    }

    [Fact]
    public void F2_hides_the_line_and_shows_it_again_on_press()
    {
        Watch();

        Assert.True(_status.TakeKey(Key.F2, pressed: true));
        Assert.True(_status.TakeKey(Key.F2, pressed: false));
        Assert.Null(_status.Line);

        Assert.True(_status.TakeKey(Key.F2, pressed: true));
        Assert.NotNull(_status.Line);
        Assert.False(_status.TakeKey(Key.F3, pressed: true));
    }

    [Theory]
    [InlineData("off", false)]
    [InlineData(null, true)]
    public void The_line_starts_hidden_when_asked_to_and_F2_still_shows_it(string? value, bool shown)
    {
        Watch();
        LiveReloads.HideIfAsked(_status, value);
        Assert.Equal(shown, _status.Line is not null);

        _status.TakeKey(Key.F2, pressed: true);
        Assert.Equal(!shown, _status.Line is not null);
    }

    [Fact]
    public void Without_a_toggle_key_every_key_goes_to_the_game()
    {
        Watch();
        _status.ToggleKey = null;

        Assert.False(_status.TakeKey(Key.F2, pressed: true));
        Assert.NotNull(_status.Line);
    }

    [Fact]
    public void A_save_is_applying_until_its_update_lands()
    {
        Watch();
        Wait(60);

        Save();
        Assert.Equal(new ReloadLine(ReloadTone.Busy, "Applying Player.cs…"), _status.Line);

        Apply();
        Assert.Equal(new ReloadLine(ReloadTone.Good, "Up to date · code updated just now"), _status.Line);
    }

    [Fact]
    public void A_save_no_update_follows_is_not_applied()
    {
        Watch();
        Save();

        Wait(4.9);
        Assert.Equal(ReloadTone.Busy, _status.Line!.Value.Tone);

        Wait(0.2);
        Assert.Equal(new ReloadLine(ReloadTone.Bad, "Player.cs not applied · check the dotnet watch console"), _status.Line);

        Save("Player.cs", 1);
        Assert.Equal(ReloadTone.Good, _status.Line!.Value.Tone);
    }

    [Fact]
    public void In_an_ide_the_line_points_at_hot_reload()
    {
        Watch(CodeReloads.Ide);
        Save();
        Wait(6);

        Assert.Equal("Player.cs changed · apply it with hot reload", Text);
    }

    [Fact]
    public void Without_hot_reload_a_save_needs_a_restart_at_once()
    {
        Watch(CodeReloads.Never);
        Save();

        Assert.Equal(new ReloadLine(ReloadTone.Bad, "Player.cs changed · restart to use it"), _status.Line);
    }

    [Fact]
    public void Other_waiting_files_are_counted()
    {
        Watch(CodeReloads.Never);
        Save();
        Save("Enemy.cs");
        Wait(1);
        Save("Boss.cs");

        Assert.Equal("Boss.cs and 2 more changed · restart to use them", Text);
    }

    [Theory]
    [InlineData(9.9, "just now")]
    [InlineData(10, "10 s ago")]
    [InlineData(59, "50 s ago")]
    [InlineData(60, "1 min ago")]
    [InlineData(3599, "59 min ago")]
    [InlineData(7300, "2 h ago")]
    public void The_age_goes_up_in_steps(double seconds, string age)
    {
        Watch();
        Wait(seconds);

        Assert.Equal("Up to date · started " + age, Text);
    }

    [Fact]
    public void After_a_restart_the_line_says_so()
    {
        Watch(restarted: true);

        Assert.Equal("Up to date · restarted just now", Text);
    }

    [Fact]
    public void The_newest_update_is_the_one_named()
    {
        Watch();
        Apply();
        Wait(5);
        _status.Updated(ReloadPart.Shaders);
        Assert.Equal("Up to date · shaders updated just now", Text);

        Wait(5);
        _status.Updated(ReloadPart.Content);
        Assert.Equal("Up to date · content updated just now", Text);

        Wait(5);
        Apply();
        Assert.Equal("Up to date · code updated just now", Text);
    }

    [Fact]
    public void A_broken_shader_stays_on_the_line_until_it_is_fixed()
    {
        Watch();
        _status.BrokenShaders = ["terrain.frag"];
        Wait(100);
        Assert.Equal(new ReloadLine(ReloadTone.Bad, "terrain.frag not reloaded · see the console"), _status.Line);

        _status.BrokenShaders = ["terrain.frag", "water.frag"];
        Assert.Equal("terrain.frag and 1 more not reloaded · see the console", Text);

        _status.BrokenShaders = [];
        Assert.Equal(ReloadTone.Good, _status.Line!.Value.Tone);
    }

    [Fact]
    public void Shaders_from_another_commit_need_a_restart()
    {
        Watch();
        _status.ShadersNeedRestart = true;

        Assert.Equal(new ReloadLine(ReloadTone.Bad, "Shaders are from another commit · restart to use them"), _status.Line);
    }

    [Fact]
    public void Broken_content_stays_on_the_line_until_it_is_fixed()
    {
        Watch();
        _status.ContentBroken = true;
        Wait(100);
        Assert.Equal(new ReloadLine(ReloadTone.Bad, "Content not reloaded · see the console"), _status.Line);

        _status.ContentBroken = false;
        Assert.Equal(ReloadTone.Good, _status.Line!.Value.Tone);
    }

    [Fact]
    public void Code_that_is_not_applied_comes_before_a_broken_shader_and_one_applying_after_it()
    {
        Watch();
        _status.BrokenShaders = ["terrain.frag"];
        Save();
        Assert.Equal("terrain.frag not reloaded · see the console", Text);

        Wait(6);
        Assert.Equal("Player.cs not applied · check the dotnet watch console", Text);
    }

    [Fact]
    public void Asking_again_with_nothing_new_makes_no_garbage()
    {
        Watch();
        Save();
        _ = _status.Line;

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++)
        {
            _ = _status.Line;
        }

        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }
}
