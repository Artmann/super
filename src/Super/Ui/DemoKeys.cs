using System.Globalization;

namespace Super.Ui;

/// <summary>
/// The keys a demo listens for and the panel that lists them: one row a key, in the bottom-left corner, in bold
/// while what it switches is on. Add the keys once, call <see cref="Update"/> from the game's <c>Update</c> and
/// return <see cref="Panel"/> from its <c>Ui</c>.
/// </summary>
public sealed class DemoKeys
{
    private static readonly Color Muted = new(0.8f, 0.82f, 0.86f);
    private static readonly Color PanelColor = new(0.06f, 0.07f, 0.09f, 0.72f);

    private readonly List<Row> _rows = [];

    private readonly record struct Row(Key Key, Func<string> Text, Func<bool> On, Action Press);

    /// <summary><paramref name="key"/> switches something on and off. Its row is bold while it's on.</summary>
    public DemoKeys Toggle(Key key, string label, Func<bool> get, Action<bool> set) =>
        Add(key, () => label, get, () => set(!get()));

    /// <summary>
    /// <paramref name="key"/> picks <paramref name="value"/>. Its row is bold while that is the value, so a few of
    /// these on the same <paramref name="get"/> and <paramref name="set"/> make a choice of one, a key each.
    /// </summary>
    public DemoKeys Choice<T>(Key key, string label, T value, Func<T> get, Action<T> set) =>
        Add(key, () => label, () => EqualityComparer<T>.Default.Equals(get(), value), () => set(value));

    /// <summary>
    /// <paramref name="key"/> steps to the next of <paramref name="choices"/>, and from the last to the first. Its
    /// row shows the current one after the label, written by <paramref name="name"/> when there is one.
    /// </summary>
    public DemoKeys Cycle<T>(Key key, string label, IReadOnlyList<T> choices, Func<T> get, Action<T> set, Func<T, string>? name = null)
    {
        if (choices.Count == 0)
        {
            throw new ArgumentException($"The cycle \"{label}\" has no choices. Give it at least one.", nameof(choices));
        }

        name ??= value => string.Create(CultureInfo.InvariantCulture, $"{value}");
        return Add(key, () => $"{label}: {name(get())}", () => false, () =>
        {
            // A value that isn't one of the choices counts as before the first.
            int at = -1;
            var current = get();
            for (int i = 0; i < choices.Count && at < 0; i++)
            {
                if (EqualityComparer<T>.Default.Equals(choices[i], current))
                {
                    at = i;
                }
            }

            set(choices[(at + 1) % choices.Count]);
        });
    }

    /// <summary>
    /// Keys 1, 2 and 3 for a scene with a bake: live lighting as if nothing were baked, the bake, and direct light
    /// with no bake and no bounced light.
    /// </summary>
    public DemoKeys Lighting(Graphics graphics)
    {
        (bool Baked, bool Probes) Now() => (graphics.Baking.BakedLighting, graphics.Lighting.LightProbes);
        void Use((bool Baked, bool Probes) mode)
        {
            graphics.Baking.BakedLighting = mode.Baked;
            graphics.Lighting.LightProbes = mode.Probes;
        }

        return Choice(Key.D1, "Live lighting", (false, true), Now, Use)
            .Choice(Key.D2, "Baked lighting", (true, true), Now, Use)
            .Choice(Key.D3, "Direct light only", (false, false), Now, Use);
    }

    /// <summary>Does what each key pressed this tick stands for. Call it from the game's <c>Update</c>.</summary>
    public void Update(Input input)
    {
        foreach (var row in _rows)
        {
            if (input.Pressed(row.Key))
            {
                row.Press();
            }
        }
    }

    /// <summary>The panel, with a row for each key in the order they were added.</summary>
    public UiView Panel
    {
        get
        {
            var lines = new VStack(HorizontalAlignment.Leading, 4f);
            foreach (var row in _rows)
            {
                // A row keeps its words whatever its state where it can, so switching makes no new letters.
                var text = new Text($"{PromptGlyphs.KeyName(row.Key)}  {row.Text()}");
                lines.Add(row.On() ? text.Bold() : text.Foreground(Muted));
            }

            return lines
                .Padding(12f)
                .Background(PanelColor)
                .CornerRadius(8f)
                .Padding(20f)
                .Frame(maxWidth: UiExtensions.Infinity, maxHeight: UiExtensions.Infinity, alignment: Alignment.BottomLeading);
        }
    }

    private DemoKeys Add(Key key, Func<string> text, Func<bool> on, Action press)
    {
        _rows.Add(new Row(key, text, on, press));
        return this;
    }
}
