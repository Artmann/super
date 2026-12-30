namespace Super.Ui;

/// <summary>How the mouse stands with something that can be clicked.</summary>
public readonly record struct PressState(bool Hovered, bool Pressed);

/// <summary>
/// Something clickable, drawn however a game likes: <paramref name="Content"/> describes
/// it for each state. A click is a left press and release on it. The click runs on the
/// next tick, just before Update, so it may change the game.
/// </summary>
public sealed record Pressable(Func<PressState, UiView> Content, Action? OnClick = null, bool Disabled = false) : UiView
{
    /// <summary>
    /// Whether Tab and the gamepad can move focus onto it. Turn it off for a mouse-only grid, such as an inventory, so
    /// the keys focus would take reach the game instead.
    /// </summary>
    public bool Focusable { get; init; } = true;

    /// <summary>The click instead of <see cref="OnClick"/>, told which modifier keys were held, for a list that picks a range on Shift.</summary>
    internal Action<ClickKeys>? Keyed { get; init; }

    // The only two a press makes, kept so a run of Body doesn't make one.
    private static readonly FocusKeys KeysOn = new();
    private static readonly FocusKeys KeysOff = new() { Disabled = true };

    public override UiView Body
    {
        get
        {
            var look = UseState(default(PressState));
            bool off = Disabled || Environment.Disabled;
            bool down = look.Value.Pressed && !off;
            // Squashes quickly while it's held and springs back when it's let go. With motion off it keeps its size.
            float held = Environment.Animates ? Environment.Theme.Motion.PressScale : 1f;
            float squash = UseAnimation(down ? held : 1f, down ? 0.06f : 0.3f, down ? Easing.Out : Easing.Spring);
            var click = new ClickModifier(new ScaleModifier(Content(off ? default : look.Value), squash), OnClick, look, off) { Keyed = Keyed };
            return Focusable ? new FocusModifier(click, off ? KeysOff : KeysOn) : click;
        }
    }
}

/// <summary>How a <see cref="Button"/> stands out, from the main action down to a link in a line of text.</summary>
public enum ButtonStyle
{
    /// <summary>Filled with the theme's primary colour, for the main action.</summary>
    Default,

    /// <summary>A quiet fill, for actions beside the main one.</summary>
    Secondary,

    /// <summary>Only an edge until the pointer is over it.</summary>
    Outline,

    /// <summary>Nothing until the pointer is over it, for toolbars and lists.</summary>
    Ghost,

    /// <summary>The theme's destructive colour, for what can't be undone.</summary>
    Destructive,

    /// <summary>Text that underlines under the pointer.</summary>
    Link,

    /// <summary>
    /// A row as wide as it's offered with its label at the start, and nothing behind it until the pointer or focus is on
    /// it, for a game's main menu or pause menu.
    /// </summary>
    Menu,
}

/// <summary>
/// A labeled button in the theme's colours and the control size around it, in one of the
/// <see cref="ButtonStyle"/>s, with an optional icon before the label. With an icon and an empty
/// label it's a square icon button. A disabled one, or one inside <c>.Disabled()</c>, is faded and
/// doesn't react, but still blocks the mouse.
/// </summary>
public sealed record Button(string Label, Action? OnClick = null, bool Disabled = false) : UiView
{
    public ButtonStyle Style { get; init; }

    public IconName? Icon { get; init; }

    /// <summary>Whether it stretches across the width it's offered, as the buttons of a dialog do, with its label in the middle.</summary>
    public bool FullWidth { get; init; }

    public override UiView Body
    {
        get
        {
            var environment = Environment;
            var theme = environment.Theme;
            var metrics = environment.Metrics;
            bool off = Disabled || environment.Disabled;
            var button = new Pressable(look => Panel(Framed(Face(look, theme, metrics), metrics), theme, look).Opacity(off ? 0.5f : 1f), OnClick, off);
            string name = Label.Length == 0 && Icon is { } icon ? icon.ToString() : Label;
            return new SemanticsModifier(button, new UiSemantics(UiRole.Button, name) { Disabled = off });
        }
    }

    /// <summary>A fill a little towards the background when hovered, and further when held.</summary>
    internal static Color Shade(Color fill, ThemeColors colors, PressState look) =>
        look.Pressed ? fill.Mix(colors.Background, 0.2f) : look.Hovered ? fill.Mix(colors.Background, 0.1f) : fill;

    /// <summary>The face on the theme's button picture, when it has one and this is a filled style, and on the style's box when not.</summary>
    private UiView Panel(UiView face, Theme theme, PressState look)
    {
        var fill = Fill(theme.Colors, look);
        bool filled = Style is ButtonStyle.Default or ButtonStyle.Secondary or ButtonStyle.Destructive;
        if (filled && theme.Panels.Button is { } art)
        {
            // Art in its own colours still darkens under the pointer and when held, whatever the theme's background.
            var tint = look.Pressed ? Color.White.Mix(Color.Black, 0.2f) : look.Hovered ? Color.White.Mix(Color.Black, 0.1f) : Color.White;
            return face.Background(art.Behind(fill, tint));
        }

        return face
            .Background(fill)
            .Border(Style == ButtonStyle.Outline ? 1f : 0f, theme.Colors.Input)
            .CornerRadius(theme.Radius);
    }

    /// <summary>The face at the control's height, square with no label, and a menu row stretched across with its label at the start.</summary>
    private UiView Framed(UiView face, ControlMetrics metrics)
    {
        bool menu = Style == ButtonStyle.Menu;
        float? height = Style == ButtonStyle.Link ? null : menu ? metrics.Height + metrics.Gap : metrics.Height;
        return face.Frame(
            maxWidth: FullWidth || menu ? UiExtensions.Infinity : null,
            alignment: menu ? Alignment.Leading : Alignment.Center,
            minWidth: Label.Length == 0 ? metrics.Height : null,
            minHeight: height);
    }

    /// <summary>The icon and label, in the style's text colour, padded at the sides.</summary>
    private UiView Face(PressState look, Theme theme, ControlMetrics metrics)
    {
        var text = TextColor(theme.Colors, look);
        UiView face = (Label.Length, Icon) switch
        {
            (0, { } icon) => new Icon(icon),
            (_, { } icon) => new Label(Label, new Icon(icon)),
            _ => new Text(Label),
        };
        face = face.FontSize(metrics.FontSize).Weight(FontWeight.Medium).Foreground(text).LineLimit(1);
        if (Style == ButtonStyle.Link)
        {
            // An underline that only shows under the pointer, there all along so nothing moves.
            return new VStack(Spacing: 1f) { face, new Rectangle().Fill(look.Hovered ? text : default).Frame(height: 1f) }.FixedSize();
        }

        return Label.Length == 0 ? face : face.Padding(metrics.Padding, 0f);
    }

    private Color TextColor(ThemeColors colors, PressState look) => Style switch
    {
        ButtonStyle.Default => colors.PrimaryForeground,
        ButtonStyle.Secondary => colors.SecondaryForeground,
        ButtonStyle.Destructive => colors.DestructiveForeground,
        ButtonStyle.Link => look.Pressed ? colors.MutedForeground : colors.Foreground,
        _ => colors.Foreground,
    };

    private Color Fill(ThemeColors colors, PressState look) => Style switch
    {
        ButtonStyle.Default => Shade(colors.Primary, colors, look),
        ButtonStyle.Secondary => Shade(colors.Secondary, colors, look),
        ButtonStyle.Destructive => Shade(colors.Destructive, colors, look),
        ButtonStyle.Outline or ButtonStyle.Ghost or ButtonStyle.Menu => look.Pressed ? colors.Hover.Mix(colors.Foreground, 0.06f) : look.Hovered ? colors.Hover : default,
        _ => default,
    };
}

/// <summary>A modifier the mouse can touch. It covers what its view draws, so a margin stays out of reach.</summary>
internal abstract record PointerModifier(UiView Child) : Modifier(Child)
{
    internal override bool Blocks => true;

    internal override UiRect HitArea(UiNode node) => ShownArea(Inner(node));
}

/// <summary>
/// A view that can be clicked, and the sound a click makes. <see cref="Keyed"/>, when there is one, is the click instead,
/// told which modifier keys were held.
/// </summary>
internal sealed record ClickModifier(UiView Child, Action? Click, State<PressState>? Look = null, bool Disabled = false, UiCue Cue = UiCue.Press) : PointerModifier(Child)
{
    public Action<ClickKeys>? Keyed { get; init; }

    /// <summary>What a click with these keys held does.</summary>
    public Action? With(ClickKeys keys) => Keyed is { } keyed ? () => keyed(keys) : Click;
}

/// <summary>Which modifier keys were held when a click went down, or when Enter or the gamepad pressed it. A finger holds none.</summary>
internal readonly record struct ClickKeys(bool Shift = false)
{
    public static ClickKeys Of(KeyFeed keys) => new(keys.Shift);
}

/// <summary>Lets the mouse through this view and everything inside it.</summary>
internal sealed record IgnoresPointerModifier(UiView Child) : Modifier(Child)
{
    internal override bool PassesPointer => true;
}

/// <summary>A drag source. With <paramref name="CancelOnInput"/> another button, a key or the wheel lets go of the drag without dropping it.</summary>
internal sealed record DragModifier(UiView Child, Func<DragStart, object?> Grab, Func<object, UiView?> Preview, bool CancelOnInput = false) : PointerModifier(Child);

/// <summary>How a drag began: the button pressed, and which modifier keys were held at that moment.</summary>
public readonly record struct DragStart(MouseButton Button, bool Shift = false, bool Control = false, bool Alt = false);

/// <summary>Lets the pointer offer a payload without knowing its type.</summary>
internal abstract record DropModifier(UiView Child) : PointerModifier(Child)
{
    public abstract bool Accepts(object payload);

    public abstract void Drop(object payload);
}

internal sealed record DropModifier<T>(UiView Child, Action<T> OnDrop, Func<T, bool>? CanDrop) : DropModifier(Child)
{
    public override bool Accepts(object payload) => payload is T value && (CanDrop?.Invoke(value) ?? true);

    public override void Drop(object payload) => OnDrop((T)payload);
}

/// <summary>A tooltip and how long, in seconds, the cursor rests on its view before it shows.</summary>
internal sealed record TooltipModifier(UiView Child, UiView Content, float Delay = UiHover.TooltipDelaySeconds) : PointerModifier(Child);

/// <summary>Follows a held left button across the view, as a fraction of its width.</summary>
internal sealed record SlideModifier(UiView Child, Action<float> Slide, float Inset, bool Disabled = false) : PointerModifier(Child)
{
    /// <summary>How far across this x is, from 0 at the leading inset to 1 at the trailing one.</summary>
    public float Fraction(UiNode node, float x)
    {
        var area = HitArea(node);
        float span = area.Width - 2f * Inset;
        return span <= 0f ? 0.5f : Math.Clamp((x - area.X - Inset) / span, 0f, 1f);
    }
}

/// <summary>Calls <paramref name="LongPress"/> when a finger holds still on the view for half a second.</summary>
internal sealed record LongPressModifier(UiView Child, Action LongPress) : PointerModifier(Child);
