using System.Globalization;
using Rendition;
using Super.Ui;

namespace Super;

/// <summary>
/// The small line at the bottom left that says what bakes in the background, such as "Baking cottage, 42% (3 more)".
/// See "Baking without a build step" in docs/rendering.md.
/// </summary>
internal static class BakeOverlay
{
    private static readonly Color Fill = Color.Hex("#000000", 0.55f);
    private static readonly Color Ink = Color.Hex("#E8E8E8");

    /// <summary>"Baking cottage, 42%" and, with others waiting, " (3 more)". Null when progress is null.</summary>
    public static string? Text(BakeProgress? progress)
    {
        if (progress is not { } bake)
        {
            return null;
        }

        if (bake.Name.Length == 0)
        {
            return string.Create(CultureInfo.InvariantCulture,
                $"Waiting to bake {bake.Waiting} {(bake.Waiting == 1 ? "area" : "areas")}");
        }

        int percent = (int)MathF.Floor(Math.Clamp(bake.Fraction, 0f, 1f) * 100f);
        string text = string.Create(CultureInfo.InvariantCulture, $"Baking {bake.Name}, {percent}%");
        return bake.Waiting > 0
            ? text + string.Create(CultureInfo.InvariantCulture, $" ({bake.Waiting} more)")
            : text;
    }

    /// <summary>
    /// The game's interface with the line over it at the bottom left, the engine's stats panel and the line about
    /// reloads from <see cref="ReloadOverlay"/>, when there are any, which the pointer passes through. The game's view
    /// stays the first child of the same stack whichever of them show, so it keeps its state as they come and go. Null
    /// when there is none of them.
    /// </summary>
    public static UiView? Over(UiView? game, BakeProgress? progress, UiView? stats = null, UiView? reloads = null)
    {
        string? text = Text(progress);
        if (game is null && text is null && stats is null && reloads is null)
        {
            return null;
        }

        return new ZStack
        {
            game,
            text is null ? null : Line(Words(text), Alignment.BottomLeading),
            stats,
            reloads,
        };
    }

    /// <summary>Text in the look of the engine's lines.</summary>
    internal static UiView Words(string text) => new Text(text).FontSize(13f).Foreground(Ink);

    /// <summary>One of the engine's lines, in a corner of the screen.</summary>
    internal static UiView Line(UiView content, Alignment corner) =>
        content
            .Padding(10f, 4f)
            .Background(Fill)
            .CornerRadius(4f)
            .Padding(12f)
            .Frame(maxWidth: UiExtensions.Infinity, maxHeight: UiExtensions.Infinity, alignment: corner)
            .IgnoresPointer();
}
