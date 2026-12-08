using Super.Ui;

namespace Super.UiBench;

/// <summary>The plain game state the sample interface shows: a stockpile and the health of 40 units.</summary>
public sealed class BenchGame
{
    public const int Units = 40;

    public BenchGame()
    {
        Array.Fill(Health, 100);
        Click = () => Wood++;
    }

    public int Wood;

    /// <summary>Each unit's health, from 0 to 100.</summary>
    public int[] Health { get; } = new int[Units];

    /// <summary>
    /// What the buttons do. It's made once, as a game keeps a delegate in a field, so two interfaces built from the same
    /// state are equal.
    /// </summary>
    public Action Click { get; }
}

/// <summary>
/// A sample interface of about 400 views, the size of a strategy game's side panel: a line for the stockpile, a row per
/// unit with a name, its health as a number and as a bar, and a row of buttons. The bench and the allocation tests measure
/// it, so they measure the same thing.
/// </summary>
public static class BenchHud
{
    private const int Buttons = 8;

    private static readonly Color BarBack = Color.Hex("#20303A");

    private static readonly Color BarFront = Color.Hex("#6FCF73");

    /// <summary>The whole interface built from plain values, as a game does that reads its state in <c>Ui</c>.</summary>
    public static UiView Rebuilt(BenchGame game)
    {
        var panel = Panel(game);
        panel.Add(Orders(game));
        return panel;
    }

    /// <summary>
    /// The same interface with each line a component that reads its own value with <c>Use</c>, so it can be built once
    /// and handed over every frame.
    /// </summary>
    public static UiView Selecting(BenchGame game)
    {
        var panel = new VStack(HorizontalAlignment.Leading, Spacing: 2f) { new WoodLine(game) };
        for (int i = 0; i < BenchGame.Units; i++)
        {
            panel.Add(new UnitRow(game, i));
        }

        panel.Add(Orders(game));
        return panel;
    }

    private static HStack Orders(BenchGame game)
    {
        var buttons = new HStack();
        for (int i = 0; i < Buttons; i++)
        {
            buttons.Add(new Button($"Order {i}", game.Click));
        }

        return buttons;
    }

    private sealed record WoodLine(BenchGame Game) : UiView
    {
        public override UiView Body => new Text($"Wood {Use(() => Game.Wood)}");
    }

    private sealed record UnitRow(BenchGame Game, int Index) : UiView
    {
        public override UiView Body => Row(Index, Use(() => Game.Health[Index]));
    }

    /// <summary>The same without the buttons, so it holds only primitives and no component's <c>Body</c> runs.</summary>
    public static UiView Rows(BenchGame game) => Panel(game);

    private static VStack Panel(BenchGame game)
    {
        var panel = new VStack(HorizontalAlignment.Leading, Spacing: 2f) { new Text($"Wood {game.Wood}") };
        for (int i = 0; i < BenchGame.Units; i++)
        {
            panel.Add(Row(i, game.Health[i]));
        }

        return panel;
    }

    private static UiView Row(int index, int health) => new HStack
    {
        new Text($"Unit {index}"),
        new Spacer(),
        new Text($"{health}"),
        new ZStack(Alignment.Leading)
        {
            new Rectangle().Fill(BarBack).Frame(width: 100f, height: 6f),
            new Rectangle().Fill(BarFront).Frame(width: health, height: 6f),
        },
    }
    .Padding(4f);
}
