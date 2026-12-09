using System.Reflection;
using Super.Ui;

namespace Super.Tests.Ui;

/// <summary>A component describes itself in <c>Body</c>, or in <c>Build()</c>, the same thing written as a method.</summary>
public sealed class BuildTests
{
    private sealed record Counter(State<int> Count) : UiView
    {
        protected override UiView Build()
        {
            var clicks = UseState(0);
            return new Text($"Count {Count.Value} {clicks.Value}");
        }
    }

    private sealed record Blank : UiView;

    [Fact]
    public void A_view_written_with_Build_shows_and_runs_again_when_its_state_changes()
    {
        var count = new State<int>(1);
        var view = new Counter(count);
        var tree = new UiTree();
        tree.Update(view, 800, 600);
        Assert.Contains(tree.ShownText, shown => shown.Text == "Count 1 0");

        count.Value = 2;
        tree.Update(view, 800, 600);

        Assert.Contains(tree.ShownText, shown => shown.Text == "Count 2 0");
    }

    [Fact]
    public void A_view_with_neither_Body_nor_Build_says_so_by_name()
    {
        var thrown = Assert.Throws<InvalidOperationException>(() => new UiTree().Update(new Blank(), 800, 600));

        Assert.Equal("Blank overrides neither Body nor Build.", thrown.Message);
    }

    [Fact]
    public void Every_view_in_Super_overrides_Body_or_Build()
    {
        var build = typeof(UiView).GetMethod("Build", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var body = typeof(UiView).GetProperty(nameof(UiView.Body))!.GetMethod!;
        var missing = typeof(UiView).Assembly.GetTypes()
            .Where(type => type.IsSubclassOf(typeof(UiView)) && !type.IsAbstract)
            .Where(type => type.GetMethod(body.Name, BindingFlags.Instance | BindingFlags.Public)!.DeclaringType == typeof(UiView)
                && type.GetMethod(build.Name, BindingFlags.Instance | BindingFlags.NonPublic, Type.EmptyTypes)!.DeclaringType == typeof(UiView))
            .Select(type => type.FullName)
            .ToList();

        Assert.Empty(missing);
    }
}
