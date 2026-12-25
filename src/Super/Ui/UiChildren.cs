namespace Super.Ui;

/// <summary>
/// Brings a node's children up to date with new views. This is the reconciler, as in
/// React: a new view takes over an old child when they match, and keeps its state.
/// </summary>
internal static class UiChildren
{
    /// <summary>
    /// Pairs up new views with the parent's children. A pair keeps its state when the type
    /// matches and the position does too, or the <see cref="UiView.Identity"/> if it has one.
    /// Children left without a view are unmounted, and views left without a child get one
    /// from <paramref name="make"/>. The parent's own list is filled again in place, so nothing is made
    /// when the same children come back.
    /// </summary>
    public static void Reconcile<TNode>(TNode parent, List<TNode?> children, UiChildViews views, UiEnvironment style, Func<TNode, UiView, TNode> make)
        where TNode : class, IUiReconciled
    {
        // The old children wait in a spare list while the new views are paired with them.
        var previous = UiSpare<List<TNode?>>.Take();
        previous.AddRange(children);
        children.Clear();
        int count = views.Count;
        try
        {
            for (int i = 0; i < count; i++)
            {
                if (views[i] is not { } view)
                {
                    children.Add(null);
                    continue;
                }

                var node = TakeMatch(previous, i, view) ?? make(parent, view);
                children.Add(node);
                node.Update(view, style);
            }
        }
        finally
        {
            // Also when a view's Body threw: what wasn't paired yet is let go, and the one that threw is among the
            // children, for a Guarded view above to let go of.
            foreach (var left in previous)
            {
                left?.Unmount();
            }

            previous.Clear();
            UiSpare<List<TNode?>>.Return(previous);
        }
    }

    /// <summary>Nothing about the parent changed, but something further down did. Returns whether anything changed.</summary>
    public static bool UpdateInPlace<TNode>(List<TNode?> children, UiEnvironment style)
        where TNode : class, IUiReconciled
    {
        bool changed = false;
        foreach (var child in children)
        {
            if (child is not null)
            {
                changed |= child.Update(child.ShownView, style);
            }
        }

        return changed;
    }

    private static bool SameIdentity(IUiReconciled node, UiView view) =>
        node.ShownView.GetType() == view.GetType() && Equals(node.ShownView.Identity, view.Identity);

    private static TNode? TakeMatch<TNode>(List<TNode?> previous, int position, UiView view)
        where TNode : class, IUiReconciled
    {
        if (view.Identity is null)
        {
            return position < previous.Count && previous[position] is { } node && SameIdentity(node, view)
                ? Take(previous, position)
                : null;
        }

        for (int i = 0; i < previous.Count; i++)
        {
            if (previous[i] is { } node && SameIdentity(node, view))
            {
                return Take(previous, i);
            }
        }

        return null;
    }

    private static TNode? Take<TNode>(List<TNode?> previous, int index)
        where TNode : class
    {
        var node = previous[index];
        previous[index] = null;
        return node;
    }
}

/// <summary>
/// What the reconciler needs from a node: the view it shows, a way to bring it up to date,
/// and a way to take it out of the tree.
/// </summary>
internal interface IUiReconciled
{
    /// <summary>The view the node shows now.</summary>
    UiView ShownView { get; }

    bool Update(UiView view, UiEnvironment style);

    void Unmount();
}
