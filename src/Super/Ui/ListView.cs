namespace Super.Ui;

/// <summary>
/// A scrolling list you can pick from. <paramref name="Row"/> describes an item, and this
/// handles how rows look under the mouse and when selected. Items name their rows, so
/// they should differ from each other. Hand it a new list when the items change: a list
/// changed in place looks the same as the last one, so the rows wouldn't update.
/// </summary>
/// <remarks>
/// It picks one row, <paramref name="Selected"/>, and calls <paramref name="OnSelect"/> with a row that's clicked. To pick
/// several, set <see cref="OnSelectItems"/>: then each row shows a box, a click turns a row on or off, and Shift with a
/// click turns on every row from the last one clicked. <see cref="SelectedItems"/> are the rows shown picked.
/// </remarks>
public sealed record ListView<T>(IReadOnlyList<T> Items, Func<T, UiView> Row, T? Selected = null, Action<T>? OnSelect = null) : UiView
    where T : class
{
    private static readonly Color Clear = new(0f, 0f, 0f, 0f);
    private static readonly Color Hovered = new(1f, 1f, 1f, 0.07f);
    private static readonly Color Held = new(1f, 1f, 1f, 0.04f);
    private static readonly Color Chosen = new(0.36f, 0.52f, 0.78f, 0.45f);

    /// <summary>The rows shown picked when the list picks several. The game keeps them and passes them back.</summary>
    public IReadOnlySet<T>? SelectedItems { get; init; }

    /// <summary>Makes the list pick several rows, and is called with the rows picked after each click.</summary>
    public Action<IReadOnlySet<T>>? OnSelectItems { get; init; }

    public override UiView Body
    {
        get
        {
            var picks = new UiPicks<T>(Selected, OnSelect, SelectedItems, OnSelectItems, UseState<T?>(null));
            var environment = Environment;
            var scroll = new ScrollView();
            foreach (var item in Items)
            {
                var row = new Pressable(look => Describe(picks, environment, item, look)) { Keyed = keys => picks.Click(Items, item, keys) };
                scroll.Add(picks.Described(row, item).Id(item));
            }

            return scroll;
        }
    }

    private UiView Describe(UiPicks<T> picks, UiEnvironment environment, T item, PressState look)
    {
        bool picked = picks.IsPicked(item);
        var color = picked ? Chosen : look.Pressed ? Held : look.Hovered ? Hovered : Clear;
        var row = Row(item);
        if (picks.Many)
        {
            row = new HStack(Spacing: environment.Metrics.Gap) { Toggle.Box(environment.Theme, environment.Metrics, picked), row };
        }

        return row
            .Frame(maxWidth: UiExtensions.Infinity, alignment: Alignment.Leading)
            .Padding(10f, 6f)
            .Background(color)
            .CornerRadius(4f);
    }
}
