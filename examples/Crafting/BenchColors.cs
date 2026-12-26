using Super;
using Super.Ui;

namespace Crafting;

/// <summary>The crafting bench's own colours, for the page and the bag's slots. The rest are the theme's.</summary>
internal static class BenchColors
{
    public static readonly Color Page = Color.Hex("#14171F");
    public static readonly Color Edge = Color.Hex("#343B4A");
    public static readonly Color SlotFill = Color.Hex("#161A23");
    public static readonly Color SlotHover = Color.Hex("#2A3140");
    public static readonly Color Muted = Color.Hex("#9AA4B5");
}

/// <summary>The card each part of the bench sits on: the bag, the recipes and the picked recipe.</summary>
internal static class BenchPanel
{
    public const float Padding = 16f;

    /// <summary>A card of this size over all, with the content at its top left.</summary>
    public static UiView Of(UiView content, float width, float height) =>
        new Card { content.Frame(width - Padding * 2f, height - Padding * 2f, alignment: Alignment.TopLeading) } with { Inset = Padding };
}
