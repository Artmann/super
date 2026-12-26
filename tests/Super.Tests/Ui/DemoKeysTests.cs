using System.Globalization;
using Super.Ui;

namespace Super.Tests.Ui;

public sealed class DemoKeysTests
{
    private static Input Create() => new() { Tick = { Readable = true } };

    private static void Press(DemoKeys keys, Input input, Key key)
    {
        input.KeyDown(key);
        input.Roll();
        keys.Update(input);
        input.KeyUp(key);
        input.Roll();
        keys.Update(input);
    }

    private static IReadOnlyList<ShownText> Shown(DemoKeys keys)
    {
        var tree = new UiTree();
        tree.Update(keys.Panel, 1280, 720);
        return tree.ShownText;
    }

    [Fact]
    public void Pressing_the_key_flips_the_value_once_a_press()
    {
        bool fog = false;
        int sets = 0;
        var keys = new DemoKeys().Toggle(Key.V, "Fog", () => fog, value => { fog = value; sets++; });
        var input = Create();

        input.KeyDown(Key.V);
        for (int tick = 0; tick < 3; tick++)
        {
            input.Roll();
            keys.Update(input);
        }

        Assert.True(fog);
        Assert.Equal(1, sets);

        input.KeyUp(Key.V);
        input.Roll();
        keys.Update(input);
        Press(keys, input, Key.V);

        Assert.False(fog);
        Assert.Equal(2, sets);
    }

    [Fact]
    public void Another_key_changes_nothing()
    {
        bool fog = false;
        var keys = new DemoKeys().Toggle(Key.V, "Fog", () => fog, value => fog = value);

        Press(keys, Create(), Key.B);

        Assert.False(fog);
    }

    [Fact]
    public void Cycle_steps_through_the_choices_and_wraps_to_the_first()
    {
        string size = "small";
        var keys = new DemoKeys().Cycle(Key.S, "Size", ["small", "medium", "large"], () => size, value => size = value);
        var input = Create();

        Press(keys, input, Key.S);
        Assert.Equal("medium", size);
        Press(keys, input, Key.S);
        Assert.Equal("large", size);
        Press(keys, input, Key.S);
        Assert.Equal("small", size);
    }

    [Fact]
    public void Cycle_starts_at_the_first_choice_from_a_value_that_is_not_one()
    {
        string size = "huge";
        var keys = new DemoKeys().Cycle(Key.S, "Size", ["small", "medium"], () => size, value => size = value);

        Press(keys, Create(), Key.S);

        Assert.Equal("small", size);
    }

    [Fact]
    public void A_cycle_with_no_choices_is_refused()
    {
        var thrown = Assert.Throws<ArgumentException>(() => new DemoKeys().Cycle(Key.S, "Size", Array.Empty<int>(), () => 0, _ => { }));

        Assert.StartsWith("The cycle \"Size\" has no choices. Give it at least one.", thrown.Message);
    }

    [Fact]
    public void Each_choice_key_picks_its_own_value()
    {
        int level = 1;
        var keys = new DemoKeys()
            .Choice(Key.D1, "Low", 1, () => level, value => level = value)
            .Choice(Key.D2, "High", 2, () => level, value => level = value);
        var input = Create();

        Press(keys, input, Key.D2);
        Assert.Equal(2, level);
        Press(keys, input, Key.D2);
        Assert.Equal(2, level);
        Press(keys, input, Key.D1);
        Assert.Equal(1, level);
    }

    [Fact]
    public void The_panel_has_a_row_per_key_with_its_label_and_value()
    {
        bool fog = true;
        bool rain = false;
        float volume = 0.5f;
        int level = 2;
        var keys = new DemoKeys()
            .Toggle(Key.V, "Fog", () => fog, value => fog = value)
            .Toggle(Key.R, "Rain", () => rain, value => rain = value)
            .Cycle(Key.D4, "Volume", [1f, 0.5f], () => volume, value => volume = value)
            .Cycle(Key.Space, "Loud", [1f, 0.5f], () => volume, value => volume = value, value => value > 0.6f ? "yes" : "no")
            .Choice(Key.D1, "Low", 1, () => level, value => level = value)
            .Choice(Key.D2, "High", 2, () => level, value => level = value);

        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("sv-SE");
        IReadOnlyList<ShownText> shown;
        try
        {
            shown = Shown(keys);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }

        Assert.Equal(
            [("V  Fog", true), ("R  Rain", false), ("4  Volume: 0.5", false), ("Space  Loud: no", false), ("1  Low", false), ("2  High", true)],
            shown.Select(text => (text.Text, text.Bold)));
        for (int i = 1; i < shown.Count; i++)
        {
            Assert.True(shown[i].Frame.Y > shown[i - 1].Frame.Y, "Each row is below the one before.");
            Assert.Equal(shown[0].Frame.X, shown[i].Frame.X);
        }

        Assert.True(shown[^1].Frame.Y > 360f, "The panel is in the bottom half.");
        Assert.True(shown[0].Frame.X < 100f, "The panel is at the left edge.");
    }

    [Fact]
    public void Lighting_switches_between_live_baked_and_direct()
    {
        var graphics = new Graphics();
        var keys = new DemoKeys().Lighting(graphics);
        var input = Create();
        Assert.Equal(["1  Live lighting", "2  Baked lighting", "3  Direct light only"], Shown(keys).Select(text => text.Text));
        Assert.Equal([false, true, false], Shown(keys).Select(text => text.Bold));

        Press(keys, input, Key.D1);
        Assert.Equal((false, true), (graphics.Baking.BakedLighting, graphics.Lighting.LightProbes));
        Assert.Equal([true, false, false], Shown(keys).Select(text => text.Bold));

        Press(keys, input, Key.D3);
        Assert.Equal((false, false), (graphics.Baking.BakedLighting, graphics.Lighting.LightProbes));
        Assert.Equal([false, false, true], Shown(keys).Select(text => text.Bold));

        Press(keys, input, Key.D2);
        Assert.Equal((true, true), (graphics.Baking.BakedLighting, graphics.Lighting.LightProbes));
    }
}
