namespace Super.Tests.Reloading;

public class SourceSavesTests
{
    private readonly SourceSaves _saves = new();

    [Fact]
    public void A_save_waits_until_an_update_is_applied_after_it()
    {
        _saves.Running("Player.cs", 1);

        _saves.Saved("Player.cs", 2, at: 10);
        Assert.Equal(new PendingSaves("Player.cs", 1, 10), _saves.Pending);

        _saves.Applied(at: 20);
        Assert.Null(_saves.Pending);
        Assert.Equal(20, _saves.AppliedAt);
    }

    [Fact]
    public void Saving_what_already_runs_waits_for_nothing()
    {
        _saves.Running("Player.cs", 1);

        _saves.Saved("Player.cs", 1, at: 10);

        Assert.Null(_saves.Pending);
    }

    [Fact]
    public void Undoing_an_edit_that_was_never_applied_clears_it()
    {
        _saves.Running("Player.cs", 1);
        _saves.Saved("Player.cs", 2, at: 10);

        _saves.Saved("Player.cs", 1, at: 20);

        Assert.Null(_saves.Pending);
    }

    [Fact]
    public void Undoing_an_edit_that_was_applied_waits_again()
    {
        _saves.Running("Player.cs", 1);
        _saves.Saved("Player.cs", 2, at: 10);
        _saves.Applied(at: 20);

        _saves.Saved("Player.cs", 1, at: 30);

        Assert.Equal(new PendingSaves("Player.cs", 1, 30), _saves.Pending);
    }

    [Fact]
    public void A_save_read_only_after_its_update_was_applied_is_in_it()
    {
        _saves.Running("Player.cs", 1);
        _saves.Applied(at: 20);

        _saves.Saved("Player.cs", 2, at: 10);
        Assert.Null(_saves.Pending);

        _saves.Saved("Player.cs", 1, at: 30);
        Assert.NotNull(_saves.Pending);
    }

    [Fact]
    public void A_save_made_after_the_update_is_not_in_it()
    {
        _saves.Running("Player.cs", 1);
        _saves.Saved("Player.cs", 2, at: 30);

        _saves.Applied(at: 20);

        Assert.NotNull(_saves.Pending);
    }

    [Fact]
    public void Touching_a_waiting_file_does_not_make_it_a_new_save()
    {
        _saves.Running("Player.cs", 1);
        _saves.Saved("Player.cs", 2, at: 10);

        _saves.Saved("Player.cs", 2, at: 30);
        Assert.Equal(10, _saves.Pending!.SavedAt);

        _saves.Applied(at: 20);
        Assert.Null(_saves.Pending);
    }

    [Fact]
    public void Several_waiting_files_are_counted_and_the_newest_save_is_named()
    {
        _saves.Running("Player.cs", 1);
        _saves.Running("Enemy.cs", 1);
        _saves.Saved("Player.cs", 2, at: 20);
        _saves.Saved("Enemy.cs", 2, at: 10);
        _saves.Saved("New.cs", 2, at: 15);

        Assert.Equal(new PendingSaves("Player.cs", 3, 20), _saves.Pending);
    }

    [Fact]
    public void A_file_whose_running_code_is_unknown_waits_until_an_update()
    {
        _saves.Running("Player.cs", null);
        _saves.Saved("Player.cs", 1, at: 10);
        Assert.NotNull(_saves.Pending);

        _saves.Applied(at: 20);
        Assert.Null(_saves.Pending);

        _saves.Saved("Player.cs", 2, at: 30);
        _saves.Saved("Player.cs", 1, at: 40);
        Assert.Null(_saves.Pending);
    }

    [Fact]
    public void A_new_file_with_no_code_in_it_waits_for_nothing()
    {
        _saves.Saved("New.cs", CodeText.Hash("// Soon."), at: 10);

        Assert.Null(_saves.Pending);
    }
}
