using System.Numerics;
using Super.Testing;
using Super.Ui;

namespace Super.Tests.Ui;

/// <summary>Typing into text and secure fields, and what the game sees meanwhile.</summary>
public sealed class TextFieldTests
{
    private sealed class Form
    {
        public string Name = "";
        public string Password = "";
        public readonly List<string> Changes = [];
        public readonly List<string> Submitted = [];
        public bool Off;
        public bool ClearsOnEscape;
        public bool SelectsOnFocus;
        public Func<string, string>? Filter;
    }

    private static HeadlessRun<PointerGame> Run(Form form, bool secure = false)
    {
        var run = HeadlessGame.Create<PointerGame>(1);
        run.Game.Screen = _ => new VStack
        {
            secure
                ? new SecureField("Password", form.Password, text => form.Password = text).Id("password")
                : new TextField("Name", form.Name, text => { form.Name = text; form.Changes.Add(text); }, form.Off)
                {
                    OnSubmit = text => form.Submitted.Add(text),
                    ClearsOnEscape = form.ClearsOnEscape,
                    SelectsOnFocus = form.SelectsOnFocus,
                    Filter = form.Filter,
                }.Id("name"),
            new Button("Next", () => { }).Id("next"),
        }.Frame(width: 300f).Frame(maxWidth: UiExtensions.Infinity, maxHeight: UiExtensions.Infinity, alignment: Alignment.TopLeading);
        run.Ticks(1);
        return run;
    }

    private static void Press(HeadlessRun<PointerGame> run, Key key)
    {
        run.Input.Press(key);
        run.Ticks(2);
    }

    private static void Type(HeadlessRun<PointerGame> run, string text)
    {
        run.Input.Type(text);
        run.Ticks(2);
    }

    /// <summary>Holds Ctrl, or Command on a Mac, for one key.</summary>
    private static void Command(HeadlessRun<PointerGame> run, Key key)
    {
        var command = OperatingSystem.IsMacOS() ? Key.LeftSuper : Key.LeftControl;
        run.Input.Hold(command);
        run.Input.Press(key);
        run.Input.Release(command);
        run.Ticks(2);
    }

    private static void Focus(HeadlessRun<PointerGame> run, object id)
    {
        run.Input.Click(id);
        run.Ticks(2);
    }

    private static GameClipboard Clipboard(HeadlessRun<PointerGame> run) => run.Service<Input>().Keys.Clipboard;

    [Fact]
    public void Multiline_paste_preserves_line_breaks_and_enter_inserts_one()
    {
        string text = "";
        using var run = PointerGame.Show(_ => new TextField("Notes", text, value => text = value) { Lines = 3 }.Id("notes").Frame(140f));
        Focus(run, "notes");
        Clipboard(run).Text = "First\r\nSecond\nThird";
        Command(run, Key.V);
        Press(run, Key.Enter);
        Type(run, "Fourth");

        Assert.Equal("First\nSecond\nThird\nFourth", text);
        Command(run, Key.A);
        Command(run, Key.C);
        Assert.Equal(text, Clipboard(run).Text);
    }

    [Fact]
    public void Shift_up_extends_the_selection_across_visually_wrapped_rows()
    {
        string text = "";
        using var run = PointerGame.Show(_ => new TextField("Notes", text, value => text = value) { Lines = 3 }.Id("notes").Frame(90f));
        Focus(run, "notes");
        Type(run, "AAAAA BBBBB CCCCC");
        Press(run, Key.Home);
        run.Input.Hold(Key.LeftShift);
        run.Input.Press(Key.Up);
        run.Input.Release(Key.LeftShift);
        run.Ticks(2);
        Command(run, Key.C);
        Assert.Equal("BBBBB ", Clipboard(run).Text);
        Press(run, Key.Delete);

        Assert.Equal("AAAAA CCCCC", text);
    }

    private const string TenLines = "0\n1\n2\n3\n4\n5\n6\n7\n8\n9";

    private static HeadlessRun<PointerGame> Notes(Form form) => PointerGame.Show(
        _ => new TextField("Notes", form.Name, text => form.Name = text) { Lines = 3 }.Id("notes").Frame(width: 300f));

    /// <summary>Clicks this far in from the field's leading and top edges.</summary>
    private static void ClickIn(HeadlessRun<PointerGame> run, float x, float y)
    {
        var frame = run.FrameOf("notes");
        run.Input.Click(MouseButton.Left, new Vector2(frame.X + x, frame.Y + y) * run.UiScale);
        run.Ticks(2);
    }

    [Fact]
    public void The_wheel_scrolls_a_focused_multiline_field_and_leaves_the_caret()
    {
        var form = new Form { Name = TenLines };
        using var run = Notes(form);
        ClickIn(run, 2f, 12f);
        var frame = run.FrameOf("notes");
        run.Input.MoveMouse(new Vector2(frame.X + 20f, frame.Y + 20f) * run.UiScale);
        run.Ticks(1);

        run.Input.Scroll(-100f);
        run.Ticks(3);
        ClickIn(run, 2f, frame.Height - 12f);
        Type(run, ">");

        Assert.Equal(TenLines.Replace("9", ">9"), form.Name);
    }

    [Fact]
    public void Typing_after_the_wheel_brings_the_caret_back_into_view()
    {
        var form = new Form { Name = TenLines };
        using var run = Notes(form);
        ClickIn(run, 2f, 12f);
        run.Input.Scroll(-100f);
        run.Ticks(2);

        Type(run, "a");
        ClickIn(run, 2f, 12f);
        Type(run, "b");

        Assert.Equal("ba" + TenLines, form.Name);
    }

    [Fact]
    public void Moving_down_scrolls_the_caret_into_view()
    {
        var form = new Form { Name = TenLines };
        using var run = Notes(form);
        ClickIn(run, 2f, 12f);
        for (int i = 0; i < 9; i++)
        {
            Press(run, Key.Down);
        }

        ClickIn(run, 2f, 12f);
        Type(run, ">");

        Assert.Equal(TenLines.Replace("7", ">7"), form.Name);
    }

    [Fact]
    public void Pressing_a_multiline_fields_bar_scrolls_it_without_moving_the_caret()
    {
        var form = new Form { Name = TenLines };
        using var run = Notes(form);
        ClickIn(run, 2f, 12f);
        var frame = run.FrameOf("notes");

        ClickIn(run, frame.Width - 4f, frame.Height - 4f);
        Assert.True(run.Element("notes").Focused);
        Type(run, "a");
        Assert.Equal("a" + TenLines, form.Name);

        ClickIn(run, frame.Width - 4f, frame.Height - 4f);
        ClickIn(run, 2f, frame.Height - 12f);
        Type(run, ">");
        Assert.Equal("a" + TenLines.Replace("9", ">9"), form.Name);
    }

    [Fact]
    public void Pressing_a_multiline_fields_bar_in_a_moved_canvas_leaves_the_caret()
    {
        var form = new Form { Name = TenLines };
        var canvas = new PanZoomState { Pan = new Vector2(100f, 50f) };
        using var run = PointerGame.Show(_ => new PanZoom(
            new TextField("Notes", form.Name, text => form.Name = text) { Lines = 3 }.Id("notes").Frame(width: 300f), canvas).Frame(600f, 400f));
        ClickIn(run, 2f, 12f);
        var frame = run.FrameOf("notes");

        ClickIn(run, frame.Width - 4f, frame.Height - 4f);
        Type(run, "a");
        Assert.Equal("a" + TenLines, form.Name);

        // The bar scrolled the text to its end.
        ClickIn(run, frame.Width - 4f, frame.Height - 4f);
        ClickIn(run, 2f, frame.Height - 12f);
        Type(run, ">");
        Assert.Equal("a" + TenLines.Replace("9", ">9"), form.Name);
    }

    [Fact]
    public void A_multiline_fields_first_line_starts_where_a_single_line_fields_does()
    {
        var tree = new UiTree();
        UiView Field(int lines) => new TextField("Notes", "Ag") { Lines = lines }.Frame(width: 200f)
            .Frame(maxWidth: UiExtensions.Infinity, maxHeight: UiExtensions.Infinity, alignment: Alignment.TopLeading);

        tree.Update(Field(1), 800, 600);
        float single = tree.ShownText.Single().Frame.Y;
        tree.Update(Field(4), 800, 600);
        float multi = tree.ShownText.Single().Frame.Y;

        Assert.True(single > 4f, $"The single line starts at {single}.");
        Assert.InRange(multi, single - 2f, single + 2f);
    }

    [Fact]
    public void A_field_describes_itself_by_its_prompt_and_text()
    {
        var form = new Form { Name = "Ada" };
        using var run = Run(form);

        var field = run.Element("name");

        Assert.Equal(UiRole.TextField, field.Role);
        Assert.Equal("Name", field.Label);
        Assert.Equal("Ada", field.Value);
        Assert.False(field.Focused);
    }

    [Fact]
    public void A_click_focuses_a_field_and_typing_reaches_OnChange()
    {
        var form = new Form();
        using var run = Run(form);

        Focus(run, "name");
        Assert.True(run.Element("name").Focused);
        Type(run, "Ada");

        Assert.Equal("Ada", form.Name);
        Assert.Equal("Ada", run.Element("name").Value);
    }

    [Fact]
    public void Letters_typed_inside_one_tick_reach_the_game_as_one_change()
    {
        var form = new Form();
        using var run = Run(form);
        Focus(run, "name");

        Type(run, "Grace");

        Assert.Equal(["Grace"], form.Changes);
    }

    [Fact]
    public void Control_characters_the_window_sends_with_Ctrl_arent_typed()
    {
        var form = new Form();
        using var run = Run(form);
        Focus(run, "name");

        // Windows sends Ctrl+A as U+0001 and Backspace as U+0008, next to their keys.
        Type(run, "A\u0001\bda");

        Assert.Equal("Ada", form.Name);
    }

    [Fact]
    public void Typing_into_a_field_doesnt_also_move_the_player()
    {
        var form = new Form();
        using var run = Run(form);
        Focus(run, "name");
        run.Game.Watch = input => input.Typed.Length > 0 || input.Pressed(Key.W) || input.Down(Key.W) || input.Pressed(Key.Space);

        run.Input.Press(Key.W);
        run.Input.Type("w");
        run.Input.Press(Key.Space);
        run.Input.Type(" ");
        run.Ticks(2);

        Assert.Equal("w ", form.Name);
        Assert.Equal(0, run.Game.Reads);
    }

    [Fact]
    public void Function_keys_and_modifiers_still_reach_the_game_from_a_field()
    {
        var form = new Form();
        using var run = Run(form);
        Focus(run, "name");
        run.Game.Watch = input => input.Pressed(Key.F5) || input.Pressed(Key.LeftShift);

        Press(run, Key.F5);
        Press(run, Key.LeftShift);

        Assert.Equal(2, run.Game.Reads);
    }

    /// <summary>A field that shares its keys above a button, with Tab left to the game.</summary>
    private static HeadlessRun<PointerGame> Shared(Form form)
    {
        var run = PointerGame.Show(_ => new VStack
        {
            new TextField("Command", form.Name, text => form.Name = text) { SharesKeys = true }.Id("command"),
            new Button("Run", () => { }).Id("run"),
        }.Frame(width: 300f));
        run.Game.Input.TabMovesFocus = false;
        Focus(run, "command");
        return run;
    }

    [Fact]
    public void A_field_that_shares_its_keys_edits_with_them_and_the_game_sees_them_too()
    {
        var form = new Form();
        using var run = Shared(form);
        Type(run, "sea");
        run.Game.Watch = input => input.Pressed(Key.Left) || input.Pressed(Key.Backspace);

        Press(run, Key.Left);
        Press(run, Key.Backspace);

        Assert.Equal("sa", form.Name);
        Assert.Equal(2, run.Game.Reads);
    }

    [Fact]
    public void Holding_a_key_in_a_field_that_shares_its_keys_goes_on_editing_and_is_one_press_to_the_game()
    {
        var form = new Form();
        using var run = Shared(form);
        Type(run, "season");
        int pressed = 0;
        int released = 0;
        run.Game.Watch = input =>
        {
            pressed += input.Pressed(Key.Backspace) ? 1 : 0;
            released += input.Released(Key.Backspace) ? 1 : 0;
            return input.Down(Key.Backspace);
        };

        run.Input.Hold(Key.Backspace);
        run.Ticks(1);
        run.Input.Repeat(Key.Backspace);
        run.Input.Repeat(Key.Backspace);
        run.Ticks(2);

        Assert.Equal("sea", form.Name);
        Assert.Equal(3, run.Game.Reads);

        run.Input.Release(Key.Backspace);
        run.Ticks(1);
        run.Input.Repeat(Key.Backspace);
        run.Ticks(2);

        Assert.Equal("sea", form.Name);
        Assert.Equal((1, 1), (pressed, released));
    }

    [Fact]
    public void Holding_Enter_in_a_field_that_shares_its_keys_submits_once()
    {
        int submits = 0;
        using var run = PointerGame.Show(_ => new TextField("Command", "") { SharesKeys = true, OnSubmit = _ => submits++ }.Id("command"));
        Focus(run, "command");

        run.Input.Hold(Key.Enter);
        run.Ticks(1);
        run.Input.Repeat(Key.Enter);
        run.Input.Repeat(Key.Enter);
        run.Ticks(2);

        Assert.Equal(1, submits);
    }

    [Fact]
    public void A_key_held_in_a_field_that_shares_its_keys_edits_no_other_field()
    {
        var form = new Form { Name = "sea" };
        string other = "Ada";
        using var run = PointerGame.Show(_ => new VStack
        {
            new TextField("Command", form.Name, text => form.Name = text) { SharesKeys = true }.Id("command"),
            new TextField("Other", other, text => other = text).Id("other"),
        }.Frame(width: 300f));
        Focus(run, "command");
        run.Input.Hold(Key.Backspace);
        run.Ticks(1);

        Focus(run, "other");
        run.Input.Repeat(Key.Backspace);
        run.Ticks(2);

        Assert.Equal(("se", "Ada"), (form.Name, other));
    }

    [Fact]
    public void Holding_Enter_in_a_multiline_field_that_shares_its_keys_adds_lines_until_its_let_go()
    {
        var form = new Form();
        using var run = PointerGame.Show(_ => new TextField("Notes", form.Name, text => form.Name = text) { SharesKeys = true, Lines = 4 }.Id("notes").Frame(width: 300f));
        Focus(run, "notes");

        run.Input.Hold(Key.Enter);
        run.Ticks(1);
        run.Input.Repeat(Key.Enter);
        run.Input.Repeat(Key.Enter);
        run.Input.Release(Key.Enter);
        run.Input.Repeat(Key.Enter);
        run.Ticks(2);

        Assert.Equal("\n\n\n", form.Name);
    }

    [Fact]
    public void Holding_Escape_in_a_field_that_shares_its_keys_and_clears_keeps_focus()
    {
        var form = new Form { Name = "sea" };
        using var run = PointerGame.Show(_ => new TextField("Find", form.Name, text => form.Name = text) { SharesKeys = true, ClearsOnEscape = true }.Id("find").Frame(width: 300f));
        Focus(run, "find");

        run.Input.Hold(Key.Escape);
        run.Ticks(1);
        run.Input.Repeat(Key.Escape);
        run.Ticks(2);
        run.Input.Release(Key.Escape);
        Type(run, "a");

        Assert.Equal("a", form.Name);
    }

    [Fact]
    public void A_key_held_as_a_field_stops_sharing_its_keys_does_not_move_focus()
    {
        var form = new Form { Name = "sea" };
        bool shares = true;
        using var run = PointerGame.Show(_ => new VStack
        {
            new TextField("Find", form.Name, text => form.Name = text) { SharesKeys = shares }.Id("find"),
            new TextField("Other", "").Id("other"),
        }.Frame(width: 300f));
        Focus(run, "find");
        run.Input.Hold(Key.Down);
        run.Ticks(1);

        shares = false;
        run.Ticks(2);
        run.Input.Repeat(Key.Down);
        run.Ticks(2);
        Type(run, "s");

        Assert.Equal("seas", form.Name);
    }

    [Fact]
    public void Enter_held_as_a_field_that_shares_its_keys_shrinks_to_one_line_does_not_submit()
    {
        var form = new Form { Name = "sea" };
        int lines = 3;
        int submits = 0;
        using var run = PointerGame.Show(_ => new TextField("Chat", form.Name, text => form.Name = text)
        {
            SharesKeys = true,
            Lines = lines,
            OnSubmit = _ => submits++,
        }.Id("chat").Frame(width: 300f));
        Focus(run, "chat");
        run.Input.Hold(Key.Enter);
        run.Ticks(1);

        lines = 1;
        run.Ticks(2);
        run.Input.Repeat(Key.Enter);
        run.Input.Repeat(Key.Enter);
        run.Ticks(2);

        Assert.Equal(0, submits);
    }

    [Fact]
    public void A_field_that_shares_its_keys_hands_Tab_to_the_game_and_keeps_focus()
    {
        var form = new Form();
        using var run = Shared(form);
        run.Game.Watch = input => input.Pressed(Key.Tab);

        Press(run, Key.Tab);

        Assert.Equal(1, run.Game.Reads);
        Assert.True(run.Element("command").Focused);
    }

    [Fact]
    public void Up_and_Down_reach_the_game_from_a_field_that_shares_its_keys_without_moving_focus()
    {
        var form = new Form();
        using var run = Shared(form);
        run.Game.Watch = input => input.Pressed(Key.Up) || input.Pressed(Key.Down);

        Press(run, Key.Down);
        Press(run, Key.Up);

        Assert.Equal(2, run.Game.Reads);
        Assert.True(run.Element("command").Focused);
    }

    [Fact]
    public void A_field_that_does_not_share_its_keys_keeps_Tab_from_the_game()
    {
        var form = new Form();
        using var run = Run(form);
        run.Game.Input.TabMovesFocus = false;
        Focus(run, "name");
        run.Game.Watch = input => input.Pressed(Key.Tab);

        Press(run, Key.Tab);

        Assert.Equal(0, run.Game.Reads);
        Assert.True(run.Element("name").Focused);
    }

    [Fact]
    public void Text_the_game_puts_in_the_field_has_the_caret_at_its_end()
    {
        var form = new Form();
        using var run = Run(form);
        Focus(run, "name");
        Type(run, "s");
        Press(run, Key.Home);

        form.Name = "season";
        run.Ticks(2);
        Type(run, "!");

        Assert.Equal("season!", form.Name);
    }

    [Fact]
    public void A_caret_moved_in_text_the_game_put_there_stays_where_it_was_moved()
    {
        var form = new Form();
        using var run = Run(form);
        Focus(run, "name");
        Type(run, "s");
        form.Name = "season";
        run.Ticks(2);

        Press(run, Key.Left);
        run.Ticks(2);
        Type(run, "!");

        Assert.Equal("seaso!n", form.Name);
    }

    /// <summary>The caret's quad in a focused, empty field 100 wide whose top left is at (10.25, 20.25).</summary>
    private static Rendition.OverlayQuad Caret(Theme theme, float scale = 1f)
    {
        var tree = new UiTree { Scale = scale };
        var field = new TextInputView("", "", 0, 0, Focused: true).Frame(width: 100f).Offset(10.25f, 20.25f)
            .Frame(maxWidth: UiExtensions.Infinity, maxHeight: UiExtensions.Infinity, alignment: Alignment.TopLeading);
        tree.Update(field.Theme(theme), 800, 600);
        return tree.Quads[^1];
    }

    /// <summary>A colour as a box filled with it is drawn.</summary>
    private static Vector4 Drawn(Color color)
    {
        var tree = new UiTree();
        tree.Update(new Spacer().Frame(10f, 10f).Background(color), 800, 600);
        return tree.Quads[^1].Color;
    }

    [Fact]
    public void The_caret_is_a_thin_line_in_the_colour_of_the_text_until_the_theme_says_otherwise()
    {
        var caret = Caret(Theme.Dark);

        Assert.Equal(1.5f, caret.Size.X);
        Assert.Equal(10.25f, caret.Position.X);
        Assert.Equal(Drawn(Theme.Dark.Colors.Foreground), caret.Color);
    }

    [Fact]
    public void A_theme_sets_how_wide_the_caret_is_and_its_colour()
    {
        var green = new Color(0f, 1f, 0f, 1f);

        var caret = Caret(Theme.Dark with { Caret = new ThemeCaret { Width = 4f, Color = green } });

        Assert.Equal(4f, caret.Size.X);
        Assert.Equal(Drawn(green), caret.Color);
    }

    [Fact]
    public void A_snapped_caret_has_its_edges_on_whole_pixels()
    {
        var plain = Caret(Theme.Dark with { Caret = new ThemeCaret { Width = 2.4f } });
        var snapped = Caret(Theme.Dark with { Caret = new ThemeCaret { Width = 2.4f, Snapped = true } });

        Assert.Equal(new Vector2(10.25f, 20.25f), plain.Position);
        Assert.Equal(new Vector2(10f, 20f), snapped.Position);
        Assert.Equal(2f, snapped.Size.X);
        float bottom = snapped.Position.Y + snapped.Size.Y;
        Assert.Equal(MathF.Round(bottom), bottom);
        Assert.InRange(snapped.Size.Y - plain.Size.Y, -1f, 1f);
    }

    [Fact]
    public void A_snapped_caret_keeps_to_pixels_and_not_to_units_in_a_scaled_interface()
    {
        // At 2 pixels a unit a 1.6 wide caret is 3.2 pixels: 3 on whole pixels, where whole units would make it 4.
        var caret = Caret(Theme.Dark with { Caret = new ThemeCaret { Width = 1.6f, Snapped = true } }, scale: 2f);

        Assert.Equal(3f, caret.Size.X);
        Assert.Equal(MathF.Round(caret.Position.X), caret.Position.X);
        Assert.Equal(MathF.Round(caret.Position.Y), caret.Position.Y);
    }

    [Fact]
    public void A_snapped_caret_thinner_than_a_pixel_is_one_pixel_wide()
    {
        var caret = Caret(Theme.Dark with { Caret = new ThemeCaret { Width = 0.2f, Snapped = true } });

        Assert.Equal(1f, caret.Size.X);
    }

    [Fact]
    public void Tab_moves_from_a_field_to_the_next_control_with_the_text_kept()
    {
        var form = new Form();
        using var run = Run(form);
        Press(run, Key.Tab);
        Assert.True(run.Element("name").Focused);
        Type(run, "Ada");

        Press(run, Key.Tab);

        Assert.True(run.Element("next").Focused);
        Assert.Equal("Ada", form.Name);
    }

    [Fact]
    public void Backspace_takes_a_letter_and_with_Ctrl_a_word()
    {
        var form = new Form { Name = "Ada Lovelace" };
        using var run = Run(form);
        Press(run, Key.Tab);

        Press(run, Key.Backspace);
        Assert.Equal("Ada Lovelac", form.Name);
        Command(run, Key.Backspace);
        Assert.Equal("Ada ", form.Name);
    }

    [Fact]
    public void Delete_takes_the_letter_after_the_caret()
    {
        var form = new Form { Name = "Ada" };
        using var run = Run(form);
        Press(run, Key.Tab);

        Press(run, Key.Home);
        Press(run, Key.Delete);

        Assert.Equal("da", form.Name);
    }

    [Fact]
    public void Typing_over_a_selection_made_with_Shift_replaces_it()
    {
        var form = new Form { Name = "Hello" };
        using var run = Run(form);
        Press(run, Key.Tab);

        run.Input.Hold(Key.LeftShift);
        run.Input.Press(Key.Left);
        run.Input.Press(Key.Left);
        run.Input.Release(Key.LeftShift);
        run.Ticks(2);
        Type(run, "p!");

        Assert.Equal("Help!", form.Name);
    }

    [Fact]
    public void Ctrl_A_and_C_copy_the_whole_text_and_V_pastes_it_at_the_caret()
    {
        var form = new Form { Name = "Ada" };
        using var run = Run(form);
        Press(run, Key.Tab);

        Command(run, Key.A);
        Command(run, Key.C);
        Assert.Equal("Ada", Clipboard(run).Text);
        Press(run, Key.End);
        Command(run, Key.V);

        Assert.Equal("AdaAda", form.Name);
    }

    [Fact]
    public void Ctrl_X_cuts_the_selection_to_the_clipboard()
    {
        var form = new Form { Name = "Ada" };
        using var run = Run(form);
        Press(run, Key.Tab);

        Command(run, Key.A);
        Command(run, Key.X);

        Assert.Equal("Ada", Clipboard(run).Text);
        Assert.Equal("", form.Name);
    }

    [Fact]
    public void A_paste_becomes_one_line()
    {
        var form = new Form();
        using var run = Run(form);
        Press(run, Key.Tab);
        Clipboard(run).Text = "Ada\r\nLovelace\t!";

        Command(run, Key.V);

        Assert.Equal("Ada Lovelace!", form.Name);
    }

    [Fact]
    public void Enter_submits_the_text_and_keeps_focus()
    {
        var form = new Form();
        using var run = Run(form);
        Press(run, Key.Tab);
        Type(run, "Ada");

        Press(run, Key.Enter);

        Assert.Equal(["Ada"], form.Submitted);
        Assert.True(run.Element("name").Focused);
    }

    [Fact]
    public void Escape_lets_go_of_a_field_and_the_game_has_the_keys_back()
    {
        var form = new Form();
        using var run = Run(form);
        Press(run, Key.Tab);
        Press(run, Key.Escape);
        run.Game.Watch = input => input.Pressed(Key.W);

        Press(run, Key.W);

        Assert.False(run.Element("name").Focused);
        Assert.Equal(1, run.Game.Reads);
    }

    [Fact]
    public void Escape_empties_a_field_that_clears_on_it_and_lets_go_once_its_empty()
    {
        var form = new Form { ClearsOnEscape = true };
        using var run = Run(form);
        Press(run, Key.Tab);
        Type(run, "Ada");
        run.Game.Watch = input => input.Pressed(Key.Escape);

        Press(run, Key.Escape);

        Assert.Equal("", form.Name);
        Assert.True(run.Element("name").Focused);
        Assert.Equal(0, run.Game.Reads);

        Press(run, Key.Escape);

        Assert.False(run.Element("name").Focused);
        Assert.Equal(0, run.Game.Reads);
    }

    [Fact]
    public void Holding_Escape_empties_the_field_and_does_nothing_more_until_its_let_go()
    {
        var form = new Form { ClearsOnEscape = true };
        using var run = Run(form);
        Press(run, Key.Tab);
        Type(run, "Ada");
        run.Game.Watch = input => input.Down(Key.Escape);

        run.Input.Hold(Key.Escape);
        run.Ticks(2);
        run.Input.Repeat(Key.Escape);
        run.Input.Repeat(Key.Escape);
        run.Ticks(2);

        Assert.Equal("", form.Name);
        Assert.True(run.Element("name").Focused);
        Assert.Equal(0, run.Game.Reads);

        run.Input.Release(Key.Escape);
        run.Ticks(1);
        Press(run, Key.Escape);

        Assert.False(run.Element("name").Focused);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void The_prompt_starts_after_the_caret(int lines)
    {
        var tree = new UiTree();
        var theme = Theme.Dark with { Caret = new ThemeCaret { Width = 4f } };
        UiView Field(string text) => new TextField("Search", text) { Lines = lines }.Frame(width: 200f).Theme(theme);

        tree.Update(Field("Search"), 800, 600);
        float text = tree.ShownText.Single().Frame.X;
        tree.Update(Field(""), 800, 600);
        float prompt = tree.ShownText.Single().Frame.X;

        Assert.Equal(text + 6f, prompt);
    }

    [Fact]
    public void A_click_puts_the_caret_where_it_lands()
    {
        var form = new Form { Name = "Ada" };
        using var run = Run(form);
        var frame = run.FrameOf("name");

        // Left of the first letter, inside the field's padding.
        run.Input.Click(MouseButton.Left, new Vector2(frame.X + 2f, frame.Y + frame.Height / 2f) * run.UiScale);
        run.Ticks(2);
        Type(run, ">");

        Assert.Equal(">Ada", form.Name);
    }

    [Fact]
    public void A_click_selects_all_of_a_field_that_selects_on_focus_so_typing_takes_its_place()
    {
        var form = new Form { Name = "Ada", SelectsOnFocus = true };
        using var run = Run(form);
        var frame = run.FrameOf("name");

        // Left of the first letter, where the caret would go.
        run.Input.Click(MouseButton.Left, new Vector2(frame.X + 2f, frame.Y + frame.Height / 2f) * run.UiScale);
        run.Ticks(2);
        Command(run, Key.C);
        Assert.Equal("Ada", Clipboard(run).Text);

        Type(run, "Grace");

        Assert.Equal("Grace", form.Name);
    }

    [Fact]
    public void A_second_click_in_a_field_that_selects_on_focus_puts_the_caret_where_it_lands()
    {
        var form = new Form { Name = "Ada", SelectsOnFocus = true };
        using var run = Run(form);
        var frame = run.FrameOf("name");
        var start = new Vector2(frame.X + 2f, frame.Y + frame.Height / 2f) * run.UiScale;

        run.Input.Click(MouseButton.Left, start);
        run.Ticks(2);
        run.Input.Click(MouseButton.Left, start);
        run.Ticks(2);
        Type(run, ">");

        Assert.Equal(">Ada", form.Name);
    }

    [Fact]
    public void Tab_selects_all_of_a_field_that_selects_on_focus()
    {
        var form = new Form { Name = "Ada", SelectsOnFocus = true };
        using var run = Run(form);
        Press(run, Key.Tab);
        Assert.True(run.Element("name").Focused);
        Type(run, "Grace");

        Assert.Equal("Grace", form.Name);
    }

    [Fact]
    public void A_field_that_selects_on_focus_selects_again_each_time_focus_comes_back()
    {
        var form = new Form { Name = "Ada", SelectsOnFocus = true };
        using var run = Run(form);
        Focus(run, "name");
        Press(run, Key.End);
        Type(run, "!");
        Assert.Equal("Ada!", form.Name);

        Press(run, Key.Escape);
        Assert.False(run.Element("name").Focused);
        Focus(run, "name");
        Type(run, "Grace");

        Assert.Equal("Grace", form.Name);
    }

    private static string Digits(string text) => string.Concat(text.Where(char.IsAsciiDigit));

    [Fact]
    public void A_character_the_filter_takes_out_never_shows()
    {
        var form = new Form { Name = "12", Filter = Digits };
        using var run = Run(form);
        Focus(run, "name");

        run.Input.Type("a");
        for (int tick = 0; tick < 4; tick++)
        {
            run.Ticks(1);
            Assert.Equal("12", run.Element("name").Value);
        }

        Assert.Empty(form.Changes);
    }

    [Fact]
    public void The_filter_keeps_the_rest_of_what_is_pasted_and_the_caret_after_it()
    {
        var form = new Form { Name = "19", Filter = Digits };
        using var run = Run(form);
        Focus(run, "name");
        Press(run, Key.Left);
        Clipboard(run).Text = "a2b3c";

        Command(run, Key.V);
        Type(run, "4");

        Assert.Equal(["1239", "12349"], form.Changes);
    }

    [Fact]
    public void A_character_the_filter_takes_out_leaves_the_caret_where_it_was()
    {
        var form = new Form { Name = "19", Filter = Digits };
        using var run = Run(form);
        Focus(run, "name");
        Press(run, Key.Left);

        Type(run, "x");
        Type(run, "5");

        Assert.Equal("159", form.Name);
    }

    [Fact]
    public void A_filter_can_limit_the_length()
    {
        var form = new Form { Filter = text => text.Length > 3 ? text[..3] : text };
        using var run = Run(form);
        Focus(run, "name");

        Type(run, "abcdef");

        Assert.Equal("abc", run.Element("name").Value);
        Assert.Equal(["abc"], form.Changes);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void What_the_filter_takes_out_leaves_the_selection_it_was_put_over(bool pasted)
    {
        var form = new Form { Name = "123", Filter = Digits, SelectsOnFocus = true };
        using var run = Run(form);
        Focus(run, "name");

        if (pasted)
        {
            Clipboard(run).Text = "abc";
            Command(run, Key.V);
        }
        else
        {
            Type(run, "a");
        }

        Assert.Empty(form.Changes);
        Type(run, "4");
        Assert.Equal("4", form.Name);
    }

    [Fact]
    public void A_selection_can_be_deleted_in_a_field_with_a_filter()
    {
        var form = new Form { Name = "123", Filter = Digits, SelectsOnFocus = true };
        using var run = Run(form);
        Focus(run, "name");

        Press(run, Key.Backspace);

        Assert.Equal([""], form.Changes);
    }

    [Fact]
    public void Pasting_what_filters_to_the_same_text_puts_the_caret_after_it()
    {
        var form = new Form { Name = "12", Filter = Digits, SelectsOnFocus = true };
        using var run = Run(form);
        Focus(run, "name");
        Clipboard(run).Text = "12 ";

        Command(run, Key.V);
        Type(run, "3");

        Assert.Equal("123", form.Name);
    }

    [Fact]
    public void Typing_what_the_filter_puts_in_an_empty_field_replaces_the_selection()
    {
        var form = new Form { Name = "5", Filter = text => text.Length == 0 ? "0" : text, SelectsOnFocus = true };
        using var run = Run(form);
        Focus(run, "name");

        Type(run, "0");

        Assert.Equal("0", form.Name);
    }

    [Theory]
    [InlineData("ab", "ab")]
    [InlineData("a", "a\U0001F600")]
    public void An_emoji_goes_through_a_length_filter_whole(string before, string after)
    {
        var form = new Form { Name = before, Filter = text => text.Length > 3 ? text[..3] : text };
        using var run = Run(form);
        Focus(run, "name");

        Type(run, "\U0001F600");

        Assert.Equal(after, form.Name);
    }

    [Fact]
    public void A_filter_that_checks_whole_characters_takes_a_typed_emoji()
    {
        var form = new Form { Filter = text => string.Concat(text.EnumerateRunes().Where(rune => rune.Value == 0x1F600)) };
        using var run = Run(form);
        Focus(run, "name");

        Type(run, "a\U0001F600");

        Assert.Equal("\U0001F600", form.Name);
    }

    [Fact]
    public void Escape_leaves_a_field_whose_filter_puts_back_what_it_clears()
    {
        var form = new Form { Name = "5", ClearsOnEscape = true, Filter = text => text.Length == 0 ? "0" : text };
        using var run = Run(form);
        Focus(run, "name");

        Press(run, Key.Escape);
        Assert.Equal("0", form.Name);
        Assert.True(run.Element("name").Focused);

        Press(run, Key.Escape);
        Assert.False(run.Element("name").Focused);
    }

    [Fact]
    public void A_turned_off_field_takes_no_focus()
    {
        var form = new Form { Off = true };
        using var run = Run(form);

        Focus(run, "name");
        Type(run, "Ada");

        Assert.False(run.Element("name").Focused);
        Assert.Equal("", form.Name);
    }

    [Fact]
    public void A_secure_field_shows_dots_and_gives_the_game_the_text()
    {
        var form = new Form();
        using var run = Run(form, secure: true);
        Focus(run, "password");

        Type(run, "hunter2");

        Assert.Equal("hunter2", form.Password);
        Assert.Equal("•••••••", run.Element("password").Value);
        Assert.DoesNotContain(run.ShownText, shown => shown.Text.Contains("hunter2"));
    }

    [Fact]
    public void A_secure_field_wont_copy_or_cut()
    {
        var form = new Form { Password = "hunter2" };
        using var run = Run(form, secure: true);
        Focus(run, "password");
        Clipboard(run).Text = "before";

        Command(run, Key.A);
        Command(run, Key.C);
        Command(run, Key.X);

        Assert.Equal("before", Clipboard(run).Text);
        Assert.Equal("hunter2", form.Password);
    }

    /// <summary>The quads of a field 200 wide, drawn without focus and then with it.</summary>
    private static (Rendition.OverlayQuad[] Resting, Rendition.OverlayQuad[] Focused) FieldQuads(Theme theme)
    {
        var tree = new UiTree();
        var view = new TextField("Name", "", _ => { }).Frame(width: 200f).Offset(20f, 20f)
            .Frame(maxWidth: UiExtensions.Infinity, maxHeight: UiExtensions.Infinity, alignment: Alignment.TopLeading)
            .Animations(false).Theme(theme);
        tree.Update(view, 800, 600);
        var resting = tree.Quads.ToArray();

        tree.Focus.Node = FocusStop(tree.Root!);
        tree.RequestLayout();
        tree.Update(view, 800, 600);
        return (resting, tree.Quads.ToArray());
    }

    private static UiNode FocusStop(UiNode node)
    {
        if (node.View is FocusModifier)
        {
            return node;
        }

        return node.Children.OfType<UiNode>().Select(FocusStop).First();
    }

    [Theory]
    [InlineData(FocusLook.Highlight)]
    [InlineData(FocusLook.Ring)]
    public void A_focused_field_shows_a_thin_edge_and_a_soft_band_in_the_ring_colour_with_no_glow(FocusLook look)
    {
        var theme = Theme.Dark with { Focus = look };
        var ring = theme.Colors.Ring;

        var (resting, focused) = FieldQuads(theme);

        Assert.DoesNotContain(focused, quad => quad.Kind == Rendition.OverlayKind.Shadow);
        Assert.Equal(resting.Length + 2, focused.Length);
        var band = focused[^2];
        var edge = focused[^1];
        Assert.Equal(3f, band.BorderWidth);
        Assert.Equal(Drawn(ring with { A = ring.A * 0.35f }).W, band.BorderColor.W, 3);
        Assert.Equal(1f, edge.BorderWidth);
        Assert.Equal(Drawn(ring), edge.BorderColor);
        Assert.Equal(edge.Position - new Vector2(3f), band.Position);
    }

    [Fact]
    public void A_resting_field_is_filled_with_a_light_tint_of_the_input_colour()
    {
        var input = Theme.Dark.Colors.Input;

        var box = FieldQuads(Theme.Dark).Resting[0];

        Assert.Equal(Drawn(input with { A = input.A * 0.2f }), box.Color);
        Assert.Equal(Drawn(input), box.BorderColor);
    }
}
