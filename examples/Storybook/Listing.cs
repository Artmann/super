using Super.Ui;
using static StorybookExample.Layout;

namespace StorybookExample;

/// <summary>The stories for lists the player picks from: lists that pick several rows, and tables that sort and filter.</summary>
internal static class Listing
{
    private sealed record Server(string Name, string Map, int Players, int Ping);

    private sealed record Hero(string Name, string Role);

    private static readonly Server[] Servers =
    [
        new("Northwind Keep", "Frostfall", 24, 32),
        new("Ember Coast", "Ashlands", 12, 88),
        new("The Long Road", "Plains", 31, 45),
        new("Stormhold", "Frostfall", 8, 140),
        new("Sunken Abbey", "Marsh", 18, 61),
        new("Glass Canyon", "Desert", 27, 23),
        new("Old Harbour", "Coast", 4, 74),
        new("Thornwood", "Forest", 20, 52),
        new("Iron Pass", "Mountains", 29, 39),
        new("Lantern Fair", "Plains", 15, 97),
        new("Saltmarsh", "Marsh", 10, 112),
        new("Highspire", "Mountains", 32, 28),
    ];

    private static readonly Hero[] Heroes =
    [
        new("Aldric", "Knight"),
        new("Brenna", "Archer"),
        new("Corwin", "Mage"),
        new("Dagny", "Healer"),
        new("Edric", "Scout"),
        new("Fenna", "Knight"),
        new("Garrick", "Mage"),
    ];

    private static readonly TableColumn<Server>[] ServerColumns =
    [
        new("Server", server => new Text(server.Name)) { SortBy = server => server.Name },
        new("Map", server => new Text(server.Map).Foreground(Tone.Muted)) { SortBy = server => server.Map, Width = 120f },
        new("Players", server => new Text($"{server.Players}/32")) { SortBy = server => server.Players, Width = 80f, Alignment = HorizontalAlignment.Trailing },
        new("Ping", server => new Text($"{server.Ping} ms")) { SortBy = server => server.Ping, Width = 70f, Alignment = HorizontalAlignment.Trailing },
    ];

    public static UiView Lists() => Page(
        new Specimen(
            "Picking several",
            "Give a list OnSelectItems and each row gets a box. A click turns a row on or off, and Shift with a click picks every row from the last one clicked. Enter or South picks the focused row.",
            new Live<IReadOnlySet<Hero>>(
                new HashSet<Hero> { Heroes[1], Heroes[3] },
                (party, set) => new VStack(HorizontalAlignment.Leading, 8f)
                {
                    new ListView<Hero>(Heroes, hero => Line(hero.Name, hero.Role)) { SelectedItems = party, OnSelectItems = set }
                        .Frame(width: 360f, height: 260f),
                    new Text($"{party.Count} in the party").TextStyle(TextStyle.Footnote).Foreground(Tone.Muted),
                })),
        new Specimen(
            "Picking one",
            "With OnSelect alone, a click picks that row and lets the last one go.",
            new Live<Hero?>(
                Heroes[0],
                (hero, set) => new ListView<Hero>(Heroes, each => Line(each.Name, each.Role), hero, each => set(each))
                    .Frame(width: 360f, height: 180f))));

    public static UiView Tables() => Page(
        new Specimen(
            "A server browser",
            "Click a title to sort by it, and again to turn the order round. Type in the search to filter. The titles stay put while the rows scroll.",
            new ServerBrowser()),
        new Specimen(
            "Picking several",
            "With OnSelectItems the table gets a column of boxes, and the box over them picks every row shown.",
            new Live<IReadOnlySet<Server>>(
                new HashSet<Server>(),
                (picked, set) => new Table<Server>(Servers[..5], ServerColumns) { SelectedItems = picked, OnSelectItems = set }
                    .Frame(width: 560f, height: 230f))));

    private static UiView Line(string name, string role) => new HStack
    {
        new Text(name),
        new Spacer(),
        new Text(role).Foreground(Tone.Muted),
    };

    /// <summary>A search over a table: the game filters the servers, and the table sorts what's left.</summary>
    private sealed record ServerBrowser : UiView
    {
        public override UiView Body
        {
            get
            {
                var search = UseState("");
                var joined = UseState<Server?>(null);
                string text = search.Value;
                var shown = Servers
                    .Where(server => server.Name.Contains(text, StringComparison.OrdinalIgnoreCase) || server.Map.Contains(text, StringComparison.OrdinalIgnoreCase))
                    .ToArray();
                return new VStack(HorizontalAlignment.Leading, 12f)
                {
                    new SearchField(text, value => search.Value = value) { Prompt = "Search servers" }.Frame(width: 280f).Id("search"),
                    new Table<Server>(shown, ServerColumns)
                    {
                        Sort = new TableSort("Ping"),
                        Selected = joined.Value,
                        OnSelect = server => joined.Value = server,
                    }.Frame(width: 560f, height: 300f),
                    new Text(joined.Value is { } server ? $"Joining {server.Name}" : $"{shown.Length} of {Servers.Length} servers")
                        .TextStyle(TextStyle.Footnote)
                        .Foreground(Tone.Muted),
                };
            }
        }
    }
}
