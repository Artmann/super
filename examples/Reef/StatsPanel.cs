using Super;
using Super.Ui;

namespace Reef;

/// <summary>
/// How the game is running. It reads the stats and the fish count through selectors, so its Body only runs when
/// one of them changes: twice a second, when the stats do.
/// </summary>
internal sealed record StatsPanel(GameStats Source, ReefSettings Settings, string Title) : UiView
{
    private const double BytesPerMegabyte = 1024.0 * 1024.0;

    /// <summary>The panel in the top left corner of the screen.</summary>
    public static UiView InCorner(GameStats source, ReefSettings settings, string title) =>
        new StatsPanel(source, settings, title)
            .Padding(16f)
            .Frame(maxWidth: UiExtensions.Infinity, maxHeight: UiExtensions.Infinity, alignment: Alignment.TopLeading);

    public override UiView Body
    {
        get
        {
            var stats = Use(() => Source.Latest);
            int fish = Use(Fish);
            var card = new Card
            {
                new Text(Title).Bold().FontSize(16f),
                Row("Frame rate", $"{stats.FramesPerSecond:0} fps"),
                Row("Frame time", $"{stats.FrameMilliseconds:0.0} ms"),
                Row("Allocated", $"{stats.AllocatedBytesPerFrame:N0} B per frame"),
                Row("Heap", $"{stats.HeapBytes / BytesPerMegabyte:0.0} MB"),
                Row("Collections", $"{stats.Collections}"),
                Row("Fish", $"{fish:N0}"),
            };
            return (card with { Spacing = 4f, Inset = 12f })
            .IgnoresPointer()
            .FixedSize();
        }
    }

    // Digits all as wide as each other, so the numbers don't shake as they change.
    private static LabeledContent Row(string label, string value) => new(label, new Text(value).MonospacedDigit());

    // Super runs this every frame, so it's a loop: Sum would make an enumerator each time.
    private int Fish()
    {
        var species = Settings.Species;
        int fish = 0;
        for (int i = 0; i < species.Count; i++)
        {
            fish += species[i].Count;
        }

        return fish;
    }
}
