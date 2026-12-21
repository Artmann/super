namespace Super.Ui;

/// <summary>One column of a <see cref="Table{T}"/>: the title over it, and the cell it shows for each item.</summary>
/// <remarks>The title also names the column in a <see cref="TableSort"/>, so give each column its own.</remarks>
public sealed record TableColumn<T>(string Title, Func<T, UiView> Cell)
{
    /// <summary>
    /// What the column sorts by, such as <c>unit =&gt; unit.Health</c>. With one, a click on the column's title sorts
    /// the table by it, and another click turns the order round.
    /// </summary>
    public Func<T, IComparable?>? SortBy { get; init; }

    /// <summary>How wide it is, in units. The columns without a width share the room the others leave.</summary>
    public float? Width { get; init; }

    /// <summary>Where its title and cells sit across it. Numbers read best at the trailing edge.</summary>
    public HorizontalAlignment Alignment { get; init; } = HorizontalAlignment.Leading;
}

/// <summary>The column a <see cref="Table{T}"/> is sorted by, named by its title, and which way.</summary>
public readonly record struct TableSort(string Column, bool Descending = false);

/// <summary>
/// Rows of items in columns, under titles that stay put while the rows scroll, such as a server browser, a unit roster
/// or a shop. Each <see cref="TableColumn{T}"/> says what its cells show and, with <see cref="TableColumn{T}.SortBy"/>,
/// what a click on its title sorts by. Every row is <see cref="RowHeight"/> tall, and only the rows near the screen are
/// made, so a table of thousands costs what a short one does. It fills the room it's offered.
/// </summary>
/// <remarks>
/// It picks rows as a <see cref="ListView{T}"/> does: one with <see cref="OnSelect"/>, or several with
/// <see cref="OnSelectItems"/>, which adds a column of boxes and a box over it that picks every row. Items name their
/// rows, so they should differ from each other. It sorts again only when the items, the sort or a sort key change, so a list
/// filtered again each frame, such as by a <see cref="SearchField"/>, costs a look down it and not a sort.
/// </remarks>
public sealed record Table<T>(IReadOnlyList<T> Items, IReadOnlyList<TableColumn<T>> Columns) : UiView
    where T : class
{
    /// <summary>The row shown picked when the table picks one.</summary>
    public T? Selected { get; init; }

    /// <summary>Called with a row that's clicked.</summary>
    public Action<T>? OnSelect { get; init; }

    /// <summary>The rows shown picked when the table picks several. The game keeps them and passes them back.</summary>
    public IReadOnlySet<T>? SelectedItems { get; init; }

    /// <summary>Makes the table pick several rows, and is called with the rows picked after each click.</summary>
    public Action<IReadOnlySet<T>>? OnSelectItems { get; init; }

    /// <summary>
    /// How the rows are sorted. Without <see cref="OnSort"/> it's only where the table starts, and the table keeps the
    /// sort the player clicks. With it, it's the sort shown, which the game keeps and passes back.
    /// </summary>
    public TableSort? Sort { get; init; }

    /// <summary>Called with the new sort when the player clicks a column's title.</summary>
    public Action<TableSort>? OnSort { get; init; }

    /// <summary>How tall each row is, in units. Null is the height of a control.</summary>
    public float? RowHeight { get; init; }

    public override UiView Body
    {
        get
        {
            var environment = Environment;
            var metrics = environment.Metrics;
            var kept = UseState(Sort);
            var sort = OnSort is null ? kept.Value : Sort;
            var rows = UseState(new UiTableOrder<T>()).Value.Sorted(Items, Columns, sort);
            var picks = new UiPicks<T>(Selected, OnSelect, SelectedItems, OnSelectItems, UseState<T?>(null));
            var look = new UiTableLook<T>(Columns, UiTableColumns.For(Columns, picks.Many, metrics), picks, environment);
            var onSort = OnSort;
            Action<TableSort> sorted = onSort ?? (next => kept.Value = next);
            float height = RowHeight ?? metrics.Height;
            return new UiTableFrame(rows.Count, height)
            {
                look.Header(rows, sort, sorted),
                new Rectangle().Fill(environment.Theme.Colors.Border).Frame(height: 1f),
                new ScrollView { new LazyVStack<T>(rows, item => look.Row(rows, item), height) },
            };
        }
    }
}

/// <summary>How a table draws its title row and its rows, in its columns.</summary>
internal sealed record UiTableLook<T>(IReadOnlyList<TableColumn<T>> Columns, UiTableColumns Layout, UiPicks<T> Picks, UiEnvironment Environment)
    where T : class
{
    private float Inset => Environment.Metrics.Padding * 0.75f;

    public UiView Header(IReadOnlyList<T> rows, TableSort? sort, Action<TableSort> sorted)
    {
        var line = new UiTableRow(Layout);
        if (Picks.Many)
        {
            var picks = Picks;
            bool all = picks.AllPicked(rows);
            line.Add(new SemanticsModifier(
                new Pressable(_ => Toggle.Box(Environment.Theme, Environment.Metrics, all), () => picks.ClickAll(rows)).Frame(maxHeight: UiExtensions.Infinity),
                new UiSemantics(UiRole.Checkbox, "Select all", Checked: all)));
        }

        foreach (var column in Columns)
        {
            line.Add(Title(column, sort, sorted));
        }

        return line.Padding(Inset, 0f).Frame(height: Environment.Metrics.Height, maxWidth: UiExtensions.Infinity);
    }

    public UiView Row(IReadOnlyList<T> rows, T item)
    {
        var picks = Picks;
        return picks.Described(new Pressable(look => Cells(item, look)) { Keyed = keys => picks.Click(rows, item, keys) }, item);
    }

    private UiView Cells(T item, PressState look)
    {
        var colors = Environment.Theme.Colors;
        bool picked = Picks.IsPicked(item);
        var line = new UiTableRow(Layout);
        if (Picks.Many)
        {
            line.Add(Toggle.Box(Environment.Theme, Environment.Metrics, picked));
        }

        foreach (var column in Columns)
        {
            line.Add(Cell(column.Cell(item), column.Alignment));
        }

        var fill = picked ? colors.Primary with { A = colors.Primary.A * 0.3f } : look.Hovered || look.Pressed ? colors.Hover : default;
        return line
            .Padding(Inset, 0f)
            .Frame(maxWidth: UiExtensions.Infinity, maxHeight: UiExtensions.Infinity)
            .Background(fill)
            .CornerRadius(Environment.Theme.RadiusSmall);
    }

    private UiView Title(TableColumn<T> column, TableSort? sort, Action<TableSort> sorted)
    {
        if (column.SortBy is null)
        {
            return TitleFace(column, null, default);
        }

        // Null when the table isn't sorted by this column, or else whether it's sorted down it.
        bool? down = sort is { } now && now.Column == column.Title ? now.Descending : null;
        var next = new TableSort(column.Title, down == false);
        var press = new Pressable(look => TitleFace(column, down, look), () => sorted(next)).Frame(maxHeight: UiExtensions.Infinity);
        string? order = down switch
        {
            true => "Descending",
            false => "Ascending",
            null => null,
        };
        return new SemanticsModifier(press, new UiSemantics(UiRole.Button, column.Title, order));
    }

    private UiView TitleFace(TableColumn<T> column, bool? down, PressState look)
    {
        var colors = Environment.Theme.Colors;
        var text = new Text(column.Title).Weight(FontWeight.Medium).Foreground(down is not null || look.Hovered ? colors.Foreground : colors.MutedForeground);
        UiView face = down is { } descending
            ? new HStack(Spacing: 4f) { text, new Icon(descending ? IconName.ChevronDown : IconName.ChevronUp).Foreground(colors.Foreground) }
            : text;
        return Cell(face, column.Alignment);
    }

    private UiView Cell(UiView content, HorizontalAlignment alignment) => content
        .FontSize(Environment.Metrics.FontSize)
        .LineLimit(1)
        .Frame(maxWidth: UiExtensions.Infinity, maxHeight: UiExtensions.Infinity, alignment: alignment switch
        {
            HorizontalAlignment.Center => Alignment.Center,
            HorizontalAlignment.Trailing => Alignment.Trailing,
            _ => Alignment.Leading,
        });
}

/// <summary>
/// The widths of a table's columns: a number for a column with a width of its own, and null for one that shares the
/// room left. They compare by what they hold, so the rows of a table built again match the ones before.
/// </summary>
internal sealed record UiTableColumns(float?[] Widths, float Gap)
{
    public static UiTableColumns For<T>(IReadOnlyList<TableColumn<T>> columns, bool boxes, ControlMetrics metrics)
    {
        int first = boxes ? 1 : 0;
        var widths = new float?[columns.Count + first];
        if (boxes)
        {
            widths[0] = MathF.Round(metrics.FontSize * 8f / 7f);
        }

        for (int i = 0; i < columns.Count; i++)
        {
            widths[first + i] = columns[i].Width;
        }

        return new UiTableColumns(widths, metrics.Gap * 1.5f);
    }

    /// <summary>How wide each column without a width of its own is, across this much room.</summary>
    public float Share(float room)
    {
        float taken = Gap * Math.Max(Widths.Length - 1, 0);
        int sharing = 0;
        foreach (var width in Widths)
        {
            taken += width ?? 0f;
            sharing += width is null ? 1 : 0;
        }

        return sharing == 0 ? 0f : Math.Max(room - taken, 0f) / sharing;
    }

    public bool Equals(UiTableColumns? other) =>
        other is not null && Gap == other.Gap && Widths.AsSpan().SequenceEqual(other.Widths);

    public override int GetHashCode() => HashCode.Combine(Gap, Widths.Length);
}

/// <summary>
/// A table's title row, the line under it and its scrolling rows, top to bottom. When the rows overflow, the scroll bar
/// takes a lane at the side of them, so the title row is narrowed by the same lane and its titles stay over their cells.
/// </summary>
internal sealed record UiTableFrame(int Rows, float RowHeight) : Container
{
    internal override UiSize Measure(UiNode node, Proposal proposal)
    {
        var (header, line) = Tops(node, proposal.Width);
        float? room = proposal.Height is { } height ? Math.Max(height - header - line, 0f) : null;
        var rows = node.Children[2]!.Measure(new Proposal(proposal.Width, room));
        return new UiSize(proposal.Width ?? rows.Width, proposal.Height ?? header + line + rows.Height);
    }

    internal override void Place(UiNode node, UiRect frame)
    {
        var (header, line) = Tops(node, frame.Width);
        float room = Math.Max(frame.Height - header - line, 0f);
        float lane = Rows * RowHeight > room ? node.Environment.Theme.Scrollbar.LaneIn(frame.Width) : 0f;
        node.Children[0]!.Place(new UiRect(frame.X, frame.Y, frame.Width - lane, header));
        node.Children[1]!.Place(new UiRect(frame.X, frame.Y + header, frame.Width, line));
        node.Children[2]!.Place(new UiRect(frame.X, frame.Y + header + line, frame.Width, room));
    }

    private static (float Header, float Line) Tops(UiNode node, float? width) =>
        (node.Children[0]!.Measure(new Proposal(width, null)).Height, node.Children[1]!.Measure(new Proposal(width, null)).Height);
}

/// <summary>One line of a table, each child in the next column, so every row's cells line up under the titles.</summary>
internal sealed record UiTableRow(UiTableColumns Layout) : Container
{
    internal override UiSize Measure(UiNode node, Proposal proposal)
    {
        float share = proposal.Width is { } room ? Layout.Share(room) : 0f;
        float width = Layout.Gap * Math.Max(node.Children.Count - 1, 0);
        float height = 0f;
        for (int i = 0; i < node.Children.Count; i++)
        {
            if (node.Children[i] is not { } child)
            {
                continue;
            }

            float? column = i < Layout.Widths.Length ? Layout.Widths[i] ?? (proposal.Width is null ? null : share) : 0f;
            var size = child.Measure(new Proposal(column, proposal.Height));
            width += column ?? size.Width;
            height = Math.Max(height, size.Height);
        }

        return new UiSize(proposal.Width ?? width, height);
    }

    internal override void Place(UiNode node, UiRect frame)
    {
        float share = Layout.Share(frame.Width);
        float x = frame.X;
        for (int i = 0; i < node.Children.Count; i++)
        {
            float width = i < Layout.Widths.Length ? Layout.Widths[i] ?? share : 0f;
            node.Children[i]?.Place(new UiRect(x, frame.Y, width, frame.Height));
            x += width + Layout.Gap;
        }
    }
}

/// <summary>
/// A table's items in the order they show, kept from the last run of its Body, so they're only sorted again when the
/// items or the sort change. It compares the items one by one with a copy, so a list filtered again into a new array
/// with the same items doesn't sort again, and a list changed in place does.
/// </summary>
internal sealed class UiTableOrder<T>
    where T : class
{
    private T[] _items = [];
    private TableSort? _sort;
    private IReadOnlyList<T>? _sorted;
    private IComparable?[] _keys = [];

    public IReadOnlyList<T> Sorted(IReadOnlyList<T> items, IReadOnlyList<TableColumn<T>> columns, TableSort? sort)
    {
        var key = KeyOf(columns, sort);
        if (_sorted is not null && sort == _sort && Same(items) && SameKeys(key))
        {
            return _sorted;
        }

        _items = [.. items];
        _sort = sort;
        _sorted = Order(_items, key, sort);
        _keys = key is null ? [] : [.. _items.Select(key)];
        return _sorted;
    }

    /// <summary>Whether every item still sorts by the key it was sorted by, so a roster's health going down moves its row.</summary>
    private bool SameKeys(Func<T, IComparable?>? key)
    {
        if (key is null)
        {
            return _keys.Length == 0;
        }

        if (_keys.Length != _items.Length)
        {
            return false;
        }

        var comparer = Comparer<IComparable?>.Default;
        for (int i = 0; i < _items.Length; i++)
        {
            if (comparer.Compare(key(_items[i]), _keys[i]) != 0)
            {
                return false;
            }
        }

        return true;
    }

    private static Func<T, IComparable?>? KeyOf(IReadOnlyList<TableColumn<T>> columns, TableSort? sort)
    {
        if (sort is not { } by)
        {
            return null;
        }

        for (int i = 0; i < columns.Count; i++)
        {
            if (columns[i].Title == by.Column)
            {
                return columns[i].SortBy;
            }
        }

        return null;
    }

    private bool Same(IReadOnlyList<T> items)
    {
        if (items.Count != _items.Length)
        {
            return false;
        }

        for (int i = 0; i < _items.Length; i++)
        {
            if (!ReferenceEquals(items[i], _items[i]))
            {
                return false;
            }
        }

        return true;
    }

    private static IReadOnlyList<T> Order(IReadOnlyList<T> items, Func<T, IComparable?>? key, TableSort? sort)
    {
        if (sort is not { } by || key is null)
        {
            return items;
        }

        // OrderBy keeps rows that tie in the order the game gave them.
        var comparer = Comparer<IComparable?>.Default;
        return by.Descending ? items.OrderByDescending(key, comparer).ToArray() : items.OrderBy(key, comparer).ToArray();
    }
}
