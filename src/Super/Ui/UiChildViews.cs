namespace Super.Ui;

/// <summary>
/// The views a node's children are made from, read by count and index so no list is made for them: a
/// primitive's own children, or the one view a component's Body gave.
/// </summary>
internal readonly struct UiChildViews
{
    private readonly PrimitiveView? _primitive;
    private readonly UiView? _body;

    private UiChildViews(PrimitiveView? primitive, UiView? body)
    {
        _primitive = primitive;
        _body = body;
    }

    public int Count => _primitive?.ChildCount ?? 1;

    /// <summary>Ask once for each index: a view such as a scroll view makes its child as it's asked.</summary>
    public UiView? this[int index] => _primitive is not null ? _primitive.ChildAt(index) : _body;

    public static UiChildViews Of(PrimitiveView view) => new(view, null);

    public static UiChildViews One(UiView body) => new(null, body);
}
