using Super;
using Super.Ui;

namespace Reef;

/// <summary>A label on the left and a value on the right.</summary>
internal sealed record StatRow(string Label, string Value) : UiView
{
    public override UiView Body => new HStack(Spacing: 24f)
    {
        new Text(Label).Foreground(Color.Hex("#9FD3E0")),
        new Spacer(),
        new Text(Value).MonospacedDigit(),
    };
}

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
            return new VStack(HorizontalAlignment.Leading, Spacing: 4f)
            {
                new Text(Title).Bold().FontSize(16f),
                new StatRow("Frame rate", $"{stats.FramesPerSecond:0} fps"),
                new StatRow("Frame time", $"{stats.FrameMilliseconds:0.0} ms"),
                new StatRow("Allocated", $"{stats.AllocatedBytesPerFrame:N0} B per frame"),
                new StatRow("Heap", $"{stats.HeapBytes / BytesPerMegabyte:0.0} MB"),
                new StatRow("Collections", $"{stats.Collections}"),
                new StatRow("Fish", $"{fish:N0}"),
            }
            .Padding(12f)
            .Background(Color.Hex("#06202C", 0.72f))
            .IgnoresPointer()
            .FixedSize();
        }
    }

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
