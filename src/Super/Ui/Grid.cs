namespace Super.Ui;

/// <summary>
/// A table of views. Give it <see cref="GridRow"/>s and each column is as wide as its widest cell, as a settings
/// screen lines its labels up; a column with a cell that stretches takes the width left over, and when there isn't
/// room the columns shrink alike. A child that isn't a row, such as a <see cref="Divider"/>, spans every column.
/// Without rows, <paramref name="Columns"/> equal columns are filled left to right and then down, and a null child
/// leaves its cell empty. A row is as tall as its tallest cell.
/// </summary>
public sealed record Grid(int Columns = 0, float ColumnGap = 8f, float? RowGap = null, HorizontalAlignment Alignment = HorizontalAlignment.Leading)
    : Container
{
    private float Gaps => ColumnGap * (Columns - 1);

    private float RowSpacing => RowGap ?? ColumnGap;

    internal override UiSize Measure(UiNode node, Proposal proposal)
    {
        if (HasRows(node))
        {
            var table = UiGridRows.Take(node, proposal.Width, ColumnGap);
            var size = table.Size(RowSpacing);
            table.Return();
            return size;
        }

        float cell = CellWidth(node, proposal.Width);
        float height = 0f;
        var rows = RowHeights(node, cell);
        foreach (float row in rows)
        {
            height += row + RowSpacing;
        }

        GiveBack(rows);
        return new UiSize(cell * Columns + Gaps, Math.Max(height - RowSpacing, 0f));
    }

    internal override void Place(UiNode node, UiRect frame)
    {
        if (HasRows(node))
        {
            var table = UiGridRows.Take(node, frame.Width, ColumnGap);
            table.Place(frame, RowSpacing, Alignment.Fraction());
            table.Return();
            return;
        }

        float cell = CellWidth(node, frame.Width);
        var rows = RowHeights(node, cell);
        float y = frame.Y;
        for (int row = 0; row < rows.Count; row++)
        {
            for (int column = 0; column < Columns; column++)
            {
                int index = row * Columns + column;
                if (index < node.Children.Count && node.Children[index] is { } child)
                {
                    var size = child.Measure(new Proposal(cell, null));
                    float x = frame.X + column * (cell + ColumnGap) + (cell - size.Width) * Alignment.Fraction();
                    child.Place(new UiRect(x, y, size.Width, size.Height));
                }
            }

            y += rows[row] + RowSpacing;
        }

        GiveBack(rows);
    }

    private bool HasRows(UiNode node)
    {
        foreach (var child in node.Children)
        {
            if (child?.View is GridRow)
            {
                return true;
            }
        }

        if (Columns <= 0)
        {
            throw new InvalidOperationException("A Grid needs Columns above zero, or GridRows that set the columns.");
        }

        return false;
    }

    private float CellWidth(UiNode node, float? offered)
    {
        if (offered is { } width && !float.IsInfinity(width))
        {
            return Math.Max((width - Gaps) / Columns, 0f);
        }

        float widest = 0f;
        foreach (var child in node.Children)
        {
            if (child is not null)
            {
                widest = Math.Max(widest, child.Measure(new Proposal(null, null)).Width);
            }
        }

        return widest;
    }

    /// <summary>How tall each row is, in a spare list. Give it back with <see cref="GiveBack"/>.</summary>
    private List<float> RowHeights(UiNode node, float cell)
    {
        var rows = UiSpare<List<float>>.Take();
        for (int i = 0; i < node.Children.Count; i++)
        {
            if (i % Columns == 0)
            {
                rows.Add(0f);
            }

            if (node.Children[i] is { } child)
            {
                rows[^1] = Math.Max(rows[^1], child.Measure(new Proposal(cell, null)).Height);
            }
        }

        return rows;
    }

    private static void GiveBack(List<float> rows)
    {
        rows.Clear();
        UiSpare<List<float>>.Return(rows);
    }
}

/// <summary>One row of a <see cref="Grid"/>: each child is a cell in the next column, and a null leaves its cell empty.</summary>
public sealed record GridRow(VerticalAlignment Alignment = VerticalAlignment.Center) : Container
{
    // The grid lays a row's cells out, since only it knows the columns.
    internal override UiSize Measure(UiNode node, Proposal proposal) => default;

    internal override void Place(UiNode node, UiRect frame)
    {
    }
}

/// <summary>
/// A grid of rows, measured for one width: how wide each column is and how tall each row is. It's taken for one
/// measure or place and given back after, so laying out makes none.
/// </summary>
internal sealed class UiGridRows
{
    // How much wider a cell must get, offered all the room, to count as stretching.
    private const float Stretch = 0.5f;

    private readonly List<UiNode> _rows = [];
    private readonly List<float> _widths = [];
    private readonly List<float> _heights = [];
    private readonly List<bool> _stretches = [];
    private float _gap;

    /// <summary>A spare one, filled for this grid at this width. Give it back with <see cref="Return"/>.</summary>
    public static UiGridRows Take(UiNode grid, float? width, float gap)
    {
        var rows = UiSpare<UiGridRows>.Take();
        rows.Fill(grid, width, gap);
        return rows;
    }

    public void Return()
    {
        _rows.Clear();
        _widths.Clear();
        _heights.Clear();
        _stretches.Clear();
        UiSpare<UiGridRows>.Return(this);
    }

    private void Fill(UiNode grid, float? width, float gap)
    {
        _gap = gap;
        int columns = AddRows(grid);
        for (int column = 0; column < columns; column++)
        {
            _widths.Add(0f);
            _stretches.Add(false);
        }

        foreach (var row in _rows)
        {
            if (row.View is GridRow)
            {
                WidenColumns(row);
            }
        }

        if (width is { } offered && float.IsFinite(offered))
        {
            Fit(offered - gap * Math.Max(columns - 1, 0));
        }

        foreach (var row in _rows)
        {
            _heights.Add(Height(row));
        }
    }

    /// <summary>Takes the grid's children as rows, and returns how many columns the widest row has.</summary>
    private int AddRows(UiNode grid)
    {
        int columns = 0;
        foreach (var row in grid.Children)
        {
            if (row is null)
            {
                continue;
            }

            _rows.Add(row);
            if (row.View is GridRow)
            {
                columns = Math.Max(columns, row.Children.Count);
            }
        }

        return columns;
    }

    /// <summary>Makes each column at least as wide as this row's cell in it, and notes the cells that stretch.</summary>
    private void WidenColumns(UiNode row)
    {
        for (int column = 0; column < row.Children.Count; column++)
        {
            if (row.Children[column] is { } cell)
            {
                float ideal = cell.Measure(new Proposal(null, null)).Width;
                _widths[column] = Math.Max(_widths[column], ideal);
                _stretches[column] |= cell.Measure(new Proposal(float.PositiveInfinity, null)).Width > ideal + Stretch;
            }
        }
    }

    private float Width => Sum(_widths) + _gap * Math.Max(_widths.Count - 1, 0);

    public UiSize Size(float rowGap) => new(Width, Sum(_heights) + rowGap * Math.Max(_heights.Count - 1, 0));

    private static float Sum(List<float> lengths)
    {
        float sum = 0f;
        foreach (float length in lengths)
        {
            sum += length;
        }

        return sum;
    }

    public void Place(UiRect frame, float rowGap, float alignment)
    {
        float y = frame.Y;
        for (int i = 0; i < _rows.Count; i++)
        {
            var row = _rows[i];
            if (row.View is GridRow { Alignment: var vertical })
            {
                var line = new UiRect(frame.X, y, Width, _heights[i]);
                row.Place(line);
                PlaceCells(row, line, alignment, vertical.Fraction());
            }
            else
            {
                var size = row.Measure(new Proposal(Width, null));
                row.Place(new UiRect(frame.X + (Width - size.Width) * alignment, y, size.Width, size.Height));
            }

            y += _heights[i] + rowGap;
        }
    }

    private void PlaceCells(UiNode row, UiRect frame, float alignment, float vertical)
    {
        float x = frame.X;
        for (int column = 0; column < _widths.Count; column++)
        {
            if (column < row.Children.Count && row.Children[column] is { } cell)
            {
                var size = cell.Measure(new Proposal(_widths[column], null));
                cell.Place(new UiRect(x + (_widths[column] - size.Width) * alignment, frame.Y + (frame.Height - size.Height) * vertical, size.Width, size.Height));
            }

            x += _widths[column] + _gap;
        }
    }

    /// <summary>Hands the room left over to the columns that stretch, or shrinks every column alike when there's too little.</summary>
    private void Fit(float room)
    {
        float total = Sum(_widths);
        int stretching = 0;
        foreach (bool stretches in _stretches)
        {
            stretching += stretches ? 1 : 0;
        }

        if (total < room && stretching > 0)
        {
            float extra = (room - total) / stretching;
            for (int column = 0; column < _widths.Count; column++)
            {
                _widths[column] += _stretches[column] ? extra : 0f;
            }
        }
        else if (total > room && total > 0f)
        {
            float scale = Math.Max(room, 0f) / total;
            for (int column = 0; column < _widths.Count; column++)
            {
                _widths[column] *= scale;
            }
        }
    }

    private float Height(UiNode row)
    {
        if (row.View is not GridRow)
        {
            return row.Measure(new Proposal(Width, null)).Height;
        }

        float tallest = 0f;
        for (int column = 0; column < row.Children.Count; column++)
        {
            if (row.Children[column] is { } cell)
            {
                tallest = Math.Max(tallest, cell.Measure(new Proposal(_widths[column], null)).Height);
            }
        }

        return tallest;
    }
}
