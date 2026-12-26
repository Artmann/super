namespace Super.Ui;

/// <summary>
/// The children of a <see cref="LayoutView"/>, to measure and place by index. Empty spots, the nulls a
/// container was given, aren't among them.
/// </summary>
public readonly ref struct LayoutChildren
{
    private readonly UiNode _node;

    internal LayoutChildren(UiNode node)
    {
        _node = node;
        int count = 0;
        foreach (var child in node.Children)
        {
            if (child is not null)
            {
                count++;
            }
        }

        Count = count;
    }

    /// <summary>How many children there are to lay out.</summary>
    public int Count { get; }

    /// <summary>
    /// Asks a child how big it would be in the space offered. A null length asks how big it would like to be, and
    /// infinity how far it can stretch. Asking twice with the same offer costs nothing the second time.
    /// </summary>
    public UiSize Measure(int index, Proposal proposal) => Child(index).Measure(proposal);

    /// <summary>Puts a child at this place and size, in the same pixels as the frame the layout was given.</summary>
    public void Place(int index, UiRect frame) => Child(index).Place(frame);

    private UiNode Child(int index)
    {
        if ((uint)index >= (uint)Count)
        {
            throw new ArgumentOutOfRangeException(nameof(index), index, $"The layout has {Count} children, so the index runs from 0 to {Count - 1}.");
        }

        var children = _node.Children;
        if (Count == children.Count)
        {
            return children[index]!;
        }

        // Some spots are empty: count past them.
        foreach (var child in children)
        {
            if (child is not null && index-- == 0)
            {
                return child;
            }
        }

        throw new InvalidOperationException("The layout's children changed while it was laying them out.");
    }
}

/// <summary>
/// A container that lays its children out your way: the step under <see cref="VStack"/>, <see cref="HStack"/> and
/// <see cref="ZStack"/>, which is made of it. Say how big the whole is in
/// <see cref="Measure(LayoutChildren, Proposal)"/> and where each child goes in
/// <see cref="Place(LayoutChildren, UiRect)"/>; drawing, the pointer, focus and animation work as in any container. It's written
/// with collection syntax like a stack.
/// </summary>
public abstract record LayoutView : Container
{
    /// <summary>
    /// How big this view is in the space its parent offers. Ask the children what they need with
    /// <see cref="LayoutChildren.Measure"/>. It can be asked several times in a frame, so it must only measure.
    /// </summary>
    protected abstract UiSize Measure(LayoutChildren children, Proposal proposal);

    /// <summary>
    /// Puts every child somewhere with <see cref="LayoutChildren.Place"/>, given the frame this view got. A child
    /// that isn't placed keeps the frame it had.
    /// </summary>
    protected abstract void Place(LayoutChildren children, UiRect frame);

    internal sealed override UiSize Measure(UiNode node, Proposal proposal) => Measure(new LayoutChildren(node), proposal);

    internal sealed override void Place(UiNode node, UiRect frame) => Place(new LayoutChildren(node), frame);
}
