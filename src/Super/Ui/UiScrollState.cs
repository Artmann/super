namespace Super.Ui;

/// <summary>
/// How far a scroll view has moved, and the lengths its last layout found. It's kept on
/// the view's node, so it survives new descriptions.
/// </summary>
internal sealed class UiScrollState
{
    public float Offset { get; set; }

    /// <summary>The offset the view last asked for, which is taken once: after that the wheel and the bar are free to move it.</summary>
    public float? Asked { get; set; }

    /// <summary>The asked offset while the content is too short to reach it. Moving the view by hand drops it.</summary>
    public float? Pending { get; set; }

    /// <summary>The text and caret a multiline text field last scrolled into view, or null while it has no focus.</summary>
    public (string Text, int Caret)? Followed { get; set; }

    /// <summary>The length of the content, from the last layout.</summary>
    public float ContentLength { get; set; }

    /// <summary>The length of the window on the content, from the last layout.</summary>
    public float ViewportLength { get; set; }

    public float MaxScroll => Math.Max(ContentLength - ViewportLength, 0f);

    /// <summary>Whether the bar is under the mouse.</summary>
    public bool BarLit { get; set; }
}
