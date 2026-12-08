using Super.Ui;
using Super.UiBench;

namespace Super.Tests.Ui;

/// <summary>The sample interface the bench and the allocation tests measure shows what it says it does.</summary>
public sealed class BenchHudTests
{
    [Fact]
    public void The_rebuilt_hud_shows_each_units_health_and_the_wood()
    {
        var game = new BenchGame { Wood = 7 };
        game.Health[3] = 42;
        var tree = new UiTree();
        tree.Update(BenchHud.Rebuilt(game), 1280, 2000);

        Assert.Contains(tree.ShownText, shown => shown.Text == "Wood 7");
        Assert.Single(tree.ShownText, shown => shown.Text == "42");
        Assert.Equal(39, tree.ShownText.Count(shown => shown.Text == "100"));
        Assert.Equal(8, tree.Elements.Count(element => element.Role == UiRole.Button));
    }

    [Fact]
    public void The_rows_hud_has_no_buttons()
    {
        var tree = new UiTree();
        tree.Update(BenchHud.Rows(new BenchGame()), 1280, 2000);

        Assert.Equal(40, tree.ShownText.Count(shown => shown.Text == "100"));
        Assert.DoesNotContain(tree.Elements, element => element.Role == UiRole.Button);
    }
}
