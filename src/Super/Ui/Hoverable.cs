namespace Super.Ui;

/// <summary>
/// A view drawn from whether the pointer is over it or over anything inside it, such as a panel that shows its
/// controls only under the mouse. Unlike a <see cref="Pressable"/>, it doesn't take the hover from the buttons inside
/// it, so both look hovered at once. It catches the mouse where nothing inside it does.
/// </summary>
public sealed record Hoverable(Func<bool, UiView> Content) : UiView
{
    public override UiView Body
    {
        get
        {
            var inside = UseState(false);
            return new HoverModifier(Content(inside.Value), inside);
        }
    }
}

/// <summary>Tells <paramref name="Inside"/> whether the pointer is over the view or anything in it.</summary>
internal sealed record HoverModifier(UiView Child, State<bool> Inside) : PointerModifier(Child);
