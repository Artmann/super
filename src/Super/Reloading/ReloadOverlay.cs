using Rendition;
using Super.Ui;

namespace Super;

/// <summary>
/// The small line that says whether the game has the newest code, shaders and content, from
/// <see cref="ReloadStatus.Line"/>. See "Is my change in?" in docs/hot-reload.md.
/// </summary>
internal sealed class ReloadOverlay
{
    private const float DotSize = 8f;

    private static readonly Color Good = Color.Hex("#5CC27A");
    private static readonly Color Busy = Color.Hex("#E3B341");
    private static readonly Color Bad = Color.Hex("#F0716A");

    // The view as last made, kept so a frame where the line says the same makes no garbage.
    private (ReloadLine Line, bool Stopped) _shownFor;
    private UiView? _shown;

    /// <summary>
    /// The line at the top left, or at the bottom right while the game is stopped, when the error fills the top. The
    /// same view as before while nothing changed, and null when there's no line.
    /// </summary>
    public UiView? For(ReloadLine? line, bool stopped)
    {
        if (line is not { } shown)
        {
            return null;
        }

        if (_shown is null || _shownFor != (shown, stopped))
        {
            _shownFor = (shown, stopped);
            _shown = BakeOverlay.Line(
                new HStack(Spacing: 7f)
                {
                    new Circle().Fill(ColorOf(shown.Tone)).Frame(DotSize, DotSize),
                    BakeOverlay.Words(shown.Text),
                },
                stopped ? Alignment.BottomTrailing : Alignment.TopLeading);
        }

        return _shown;
    }

    private static Color ColorOf(ReloadTone tone) => tone switch
    {
        ReloadTone.Good => Good,
        ReloadTone.Busy => Busy,
        _ => Bad,
    };
}
