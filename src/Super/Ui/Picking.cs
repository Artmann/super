namespace Super.Ui;

/// <summary>
/// How a <see cref="ListView{T}"/> or a <see cref="Table{T}"/> picks its rows. With only <paramref name="OnSelect"/> it
/// picks one, <paramref name="Selected"/>. With <paramref name="OnSelectItems"/> it picks several, <paramref name="SelectedItems"/>:
/// a click turns a row on or off, and Shift with a click turns on every row from the last one clicked. <paramref name="Anchor"/>
/// is that last row.
/// </summary>
internal sealed record UiPicks<T>(
    T? Selected,
    Action<T>? OnSelect,
    IReadOnlySet<T>? SelectedItems,
    Action<IReadOnlySet<T>>? OnSelectItems,
    State<T?> Anchor)
    where T : class
{
    public bool Many => OnSelectItems is not null;

    public bool IsPicked(T item) => Many ? SelectedItems?.Contains(item) == true : Equals(item, Selected);

    /// <summary>A row as a box that's on when it's picked, so screen readers and tests can tell, when it picks several.</summary>
    public UiView Described(UiView row, T item) =>
        Many ? new SemanticsModifier(row, new UiSemantics(UiRole.Checkbox, item.ToString() ?? "", Checked: IsPicked(item))) : row;

    /// <summary>Whether every one of these rows is picked, and there's at least one.</summary>
    public bool AllPicked(IReadOnlyList<T> items)
    {
        if (items.Count == 0 || SelectedItems is null)
        {
            return false;
        }

        for (int i = 0; i < items.Count; i++)
        {
            if (!SelectedItems.Contains(items[i]))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>A row of <paramref name="items"/> was clicked with these keys held.</summary>
    public void Click(IReadOnlyList<T> items, T item, ClickKeys keys)
    {
        OnSelect?.Invoke(item);
        if (OnSelectItems is not { } many)
        {
            return;
        }

        var next = Copy();
        int from = keys.Shift && Anchor.Value is { } anchor ? IndexOf(items, anchor) : -1;
        int to = IndexOf(items, item);
        if (from >= 0 && to >= 0)
        {
            // Shift stretches from the last row clicked, which stays where the next stretch starts.
            for (int i = Math.Min(from, to); i <= Math.Max(from, to); i++)
            {
                next.Add(items[i]);
            }
        }
        else
        {
            if (!next.Remove(item))
            {
                next.Add(item);
            }

            Anchor.Value = item;
        }

        many(next);
    }

    /// <summary>
    /// Picks every one of these rows, or lets them all go when they're all picked already. Picked items that aren't
    /// among them, such as rows a search hides, stay as they are.
    /// </summary>
    public void ClickAll(IReadOnlyList<T> items)
    {
        if (OnSelectItems is not { } many)
        {
            return;
        }

        var next = Copy();
        if (AllPicked(items))
        {
            next.ExceptWith(items);
        }
        else
        {
            next.UnionWith(items);
        }

        many(next);
    }

    /// <summary>The picks as a set to change, comparing items the way the game's own set does.</summary>
    private HashSet<T> Copy() => SelectedItems switch
    {
        HashSet<T> set => new HashSet<T>(set, set.Comparer),
        { } other => new HashSet<T>(other),
        null => [],
    };

    private static int IndexOf(IReadOnlyList<T> items, T item)
    {
        for (int i = 0; i < items.Count; i++)
        {
            if (Equals(items[i], item))
            {
                return i;
            }
        }

        return -1;
    }
}
