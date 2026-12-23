namespace Super.Ui;

/// <summary>How a hold stands: whether the mouse is over it or holding it, and how full it is, from 0 to 1.</summary>
public readonly record struct HoldState(bool Hovered, bool Pressed, float Progress);

/// <summary>
/// Something that has to be held, drawn however a game likes: <paramref name="Content"/> describes it for each
/// <see cref="HoldState"/>, such as a bar filling across a button. It fills while the mouse, a finger, Enter, Space or
/// the gamepad's South button holds it, and once it's full <paramref name="OnHold"/> runs on the next tick, with the
/// confirm sound. Letting go before then empties it again and does nothing. Holding on after it's full doesn't run it
/// again. The progress <paramref name="Content"/> sees is eased, so it moves smoothly between ticks and drains when
/// let go. With a <see cref="Key"/>, holding that key fills it too.
/// </summary>
public sealed record Holdable(Func<HoldState, UiView> Content, Action? OnHold = null, float Seconds = 1f, bool Disabled = false) : UiView
{
    /// <summary>What it's called, for tests and anything else that reads the interface by meaning.</summary>
    public string Label { get; init; } = string.Empty;

    /// <summary>
    /// A key that holds it too, without focus, such as Delete for a button that deletes a save. The key holds the one
    /// inside the focused control, or else the first in focus's layer: the top popup that traps focus, such as a
    /// dialog, or else the screen. A focused text field gets the key instead. The hold takes the key before focus
    /// does, so Escape, Tab or an arrow as its key no longer closes popups or moves focus there. The game doesn't see
    /// the key go down or repeat while it holds, though a letter key still sends its character as text. One press
    /// holds one hold: holding on after it has run, or after a popup opens over it, holds nothing more.
    /// </summary>
    public Key? Key { get; init; }

    protected override UiView Build()
    {
        var held = UseState(0f);
        var look = UseState(default(PressState));
        bool off = Disabled || Environment.Disabled;
        // Quick while it fills, so it keeps up with the hold, and slower as it drains.
        float shown = UseAnimation(held.Value, held.Value > 0f ? 0.05f : 0.25f);
        var state = off ? new HoldState(false, false, shown) : new HoldState(look.Value.Hovered, look.Value.Pressed, shown);
        var hold = new HoldModifier(new ClickModifier(Content(state), null, look, off), OnHold, Seconds, held, off) { Key = Key };
        var meaning = new SemanticsModifier(hold, new UiSemantics(UiRole.Button, Label, UiSemantics.Number(held.Value)) { Disabled = off });

        // Enter and South start the hold, which the hold itself finishes, so pressing them does nothing more.
        return new FocusModifier(meaning, new FocusKeys { Activate = static () => { }, Disabled = off });
    }
}

/// <summary>
/// A button that has to be held, for what shouldn't happen by accident, such as quitting or skipping a scene: a
/// <see cref="Holdable"/> with a label and a ring that fills.
/// </summary>
public sealed record HoldButton(string Label, Action? OnHold = null, float Seconds = 1f) : UiView
{
    public bool Disabled { get; init; }

    /// <summary>A key that holds it too, without focus, as <see cref="Holdable.Key"/>.</summary>
    public Key? Key { get; init; }

    protected override UiView Build()
    {
        var environment = Environment;
        var theme = environment.Theme;
        var metrics = environment.Metrics;
        bool off = Disabled || environment.Disabled;
        return new Holdable(state => new HStack(Spacing: metrics.Gap)
        {
            Ring(state.Progress, theme.Colors, metrics.FontSize * 1.25f),
            new Text(Label).FontSize(metrics.FontSize).Weight(FontWeight.Medium).Foreground(theme.Colors.SecondaryForeground).LineLimit(1),
        }
            .Padding(metrics.Padding, 0f)
            .Frame(minHeight: metrics.Height)
            .Background(Button.Shade(theme.Colors.Secondary, theme.Colors, new PressState(state.Hovered, state.Pressed)))
            .CornerRadius(theme.Radius)
            .Opacity(off ? 0.5f : 1f), OnHold, Seconds, Disabled) { Label = Label, Key = Key };
    }

    private static UiView Ring(float fraction, ThemeColors colors, float side) => new ZStack
    {
        new Arc(0f, 1f, 2.5f).Fill(colors.SecondaryForeground with { A = 0.25f }),
        fraction > 0f ? new Arc(0f, fraction, 2.5f).Fill(colors.Primary) : null,
    }.Frame(side, side);
}

/// <summary>What a hold fills: <paramref name="Progress"/>, from 0 to 1, which <see cref="UiHolds"/> moves a tick at a time.</summary>
internal sealed record HoldModifier(UiView Child, Action? Done, float Seconds, State<float> Progress, bool Disabled) : Modifier(Child)
{
    /// <summary>The key that holds it without focus, or null.</summary>
    public Key? Key { get; init; }

    /// <summary>The hold <paramref name="key"/> holds: the one inside <paramref name="focused"/>, or else the first in <paramref name="layer"/>.</summary>
    public static UiNode? ForKey(UiNode? focused, UiNode? layer, Key key) => WithKey(focused, key) ?? WithKey(layer, key);

    /// <summary>The first hold under <paramref name="node"/> that's on and that <paramref name="key"/> holds. A popup is a place of its own, searched only from its top.</summary>
    private static UiNode? WithKey(UiNode? node, Key key)
    {
        if (node is null)
        {
            return null;
        }

        if (node is { View: HoldModifier { Disabled: false } hold, Environment.Disabled: false } && hold.Key == key)
        {
            return node;
        }

        for (int i = 0; i < node.Children.Count; i++)
        {
            if (node.Children[i] is { View: not LayerView } child && IsShown(node, i) && WithKey(child, key) is { } found)
            {
                return found;
            }
        }

        return null;
    }
}

/// <summary>
/// The keys focus uses while they're held: the ones it has taken, which the game sees no part of until they're let go,
/// and the ones a text field shares with the game. Also the view the last one activated, so a hold button knows it's
/// still being held.
/// </summary>
internal sealed class UiTakenKeys(GamepadInput pad)
{
    private readonly HashSet<Key> _keys = [];
    private readonly Dictionary<Key, UiNode> _shared = [];
    private UiNode? _activated;
    private UiNode? _keyed;
    private Key? _keyedBy;
    private Key? _spent;

    public void Add(Key key) => _keys.Add(key);

    /// <summary>Notes that <paramref name="field"/> used this press of <paramref name="key"/>, which the game sees too.</summary>
    public void Share(Key key, UiNode field) => _shared[key] = field;

    /// <summary>Lets go of a key, and of the hold it held. Returns whether it was taken, so the game doesn't see it come up.</summary>
    public bool Remove(Key key)
    {
        if (key == _keyedBy)
        {
            _keyed = null;
            _keyedBy = null;
        }

        if (key == _spent)
        {
            _spent = null;
        }

        _shared.Remove(key);
        return _keys.Remove(key);
    }

    /// <summary>
    /// Whether a repeat of <paramref name="key"/> presses it again: it's taken, or the field that shared it is still the
    /// <paramref name="focused"/> one and still edits with it, and its press wasn't spent.
    /// </summary>
    public bool Repeats(Key key, UiNode? focused) =>
        key != _spent && (_keys.Contains(key) || _shared.TryGetValue(key, out var field) && field == focused && EditsWith(key, field));

    /// <summary>Whether <paramref name="key"/> still edits this field, which may have changed since the key went down.</summary>
    private static bool EditsWith(Key key, UiNode field) =>
        field is { View: FocusModifier { Keys.Text: { } text } } && !UiTextKeys.LeavesField(key, text);

    /// <summary>Notes that this press of <paramref name="key"/> has done all it does, so its repeats do nothing until it's let go.</summary>
    public void Spend(Key key) => _spent = key;

    /// <summary>Notes the view a key or South just activated.</summary>
    public void Activated(UiNode node) => _activated = node;

    /// <summary>Notes the hold <paramref name="key"/> just took, by its <see cref="HoldModifier.Key"/>.</summary>
    public void HoldsWith(UiNode hold, Key key)
    {
        _keyed = hold;
        _keyedBy = key;
    }

    /// <summary>
    /// Lets go of the hold a key holds, as when a popup opens over it. The key holds nothing more until it's let go,
    /// as after its hold has run.
    /// </summary>
    public void DropKeyedHold() => _keyed = null;

    /// <summary>
    /// Whether a repeat of <paramref name="key"/> has a hold to fill, so it presses nothing: the focused hold button it
    /// activated, or any hold it took by its own key during this press, even one that has run or been let go.
    /// </summary>
    public bool Holds(Key key, UiNode? focused) => key == _keyedBy || Holding(focused) is not null;

    /// <summary>
    /// The hold button in <paramref name="focused"/>, while the key or South button that activated it is still held, or
    /// else the hold its own key took, while that key is still held. That's how a <see cref="HoldButton"/> is held
    /// without the mouse.
    /// </summary>
    public UiNode? Holding(UiNode? focused) =>
        _activated is { } node && node == focused
        && (_keys.Contains(Key.Enter) || _keys.Contains(Key.KeyPadEnter) || _keys.Contains(Key.Space) || pad.Buttons.Physical((int)GamepadButton.South))
            ? UiFocusStops.Below<HoldModifier>(node)
            : _keyed is { Mounted: true } keyed && _keyedBy is { } by && _keys.Contains(by) ? keyed : null;
}

/// <summary>
/// Counts how long the view under a hold has been held, a tick at a time so a replay holds the same, and runs it
/// once it's held long enough. One hold at a time: whatever holds it, the mouse, a finger or a key.
/// </summary>
internal sealed class UiHolds(UiTree tree, List<Action> callbacks, int ticksPerSecond)
{
    private UiNode? _node;
    private int _ticks;

    /// <summary>Once a tick: what's held down this tick, or null when nothing is.</summary>
    public void Tick(UiNode? held)
    {
        var node = UiPointerSearch.Find<HoldModifier>(held) is { View: HoldModifier { Disabled: false }, Environment.Disabled: false } found ? found : null;
        if (node != _node)
        {
            if (_node is { View: HoldModifier old })
            {
                old.Progress.Value = 0f;
            }

            _node = node;
            _ticks = 0;
        }

        if (node is not { View: HoldModifier hold })
        {
            return;
        }

        int needed = Math.Max(1, (int)MathF.Round(hold.Seconds * ticksPerSecond));
        if (_ticks >= needed)
        {
            return;
        }

        _ticks++;
        hold.Progress.Value = _ticks / (float)needed;
        if (_ticks == needed)
        {
            if (hold.Done is { } done)
            {
                callbacks.Add(done);
            }

            tree.Cues.Raise(node, UiCue.Confirm);
        }
    }
}
