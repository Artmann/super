using System.Diagnostics;
using System.Globalization;
using Super.Ui;
using Super.UiBench;

// Measures what the sample interface costs per frame, in time and in garbage. "Build" is the game's side, making the
// views. "Update" is Super's side: comparing them with last frame's, laying out and drawing.
//
//   dotnet run --project tools/Super.UiBench -c Release [scenario]

const int WarmupFrames = 200;
const int MeasuredFrames = 2000;
const int Width = 1280;
const int Height = 720;

var scenarios = new List<Scenario>();

{
    var view = BenchHud.Rebuilt(new BenchGame());
    scenarios.Add(new Scenario("idle-same", _ => view, _ => Height));
}

{
    var game = new BenchGame();
    scenarios.Add(new Scenario("idle-rebuilt", _ => BenchHud.Rebuilt(game), _ => Height));
}

{
    var game = new BenchGame();
    scenarios.Add(new Scenario("one-change", _ =>
    {
        game.Health[BenchGame.Units - 1] = game.Health[BenchGame.Units - 1] == 0 ? 100 : game.Health[BenchGame.Units - 1] - 1;
        return BenchHud.Rebuilt(game);
    }, _ => Height));
}

{
    var view = BenchHud.Rebuilt(new BenchGame());
    scenarios.Add(new Scenario("relayout", _ => view, frame => Height + frame % 2));
}

{
    var view = BenchHud.Selecting(new BenchGame());
    scenarios.Add(new Scenario("idle-selectors", _ => view, _ => Height));
}

{
    var game = new BenchGame();
    var view = BenchHud.Selecting(game);
    scenarios.Add(new Scenario("one-change-selectors", _ =>
    {
        game.Health[BenchGame.Units - 1] = game.Health[BenchGame.Units - 1] == 0 ? 100 : game.Health[BenchGame.Units - 1] - 1;
        return view;
    }, _ => Height));
}

string? only = args.Length > 0 ? args[0] : null;
if (only is not null && !scenarios.Exists(scenario => scenario.Name == only))
{
    Console.Error.WriteLine($"No scenario is called '{only}'. There are: {string.Join(", ", scenarios.Select(scenario => scenario.Name))}.");
    return 1;
}

Console.WriteLine($"{"scenario",-22}{"build µs",12}{"build B",12}{"update µs",12}{"update B",12}");
foreach (var scenario in scenarios)
{
    if (only is null || scenario.Name == only)
    {
        Console.WriteLine(Run(scenario));
    }
}

return 0;

static string Run(Scenario scenario)
{
    var tree = new UiTree();
    for (int frame = 0; frame < WarmupFrames; frame++)
    {
        tree.Update(scenario.Build(frame), Width, scenario.Height(frame));
    }

    long buildTicks = 0;
    long buildBytes = 0;
    long updateTicks = 0;
    long updateBytes = 0;
    for (int frame = WarmupFrames; frame < WarmupFrames + MeasuredFrames; frame++)
    {
        long bytes = GC.GetAllocatedBytesForCurrentThread();
        long ticks = Stopwatch.GetTimestamp();
        var view = scenario.Build(frame);
        buildTicks += Stopwatch.GetTimestamp() - ticks;
        buildBytes += GC.GetAllocatedBytesForCurrentThread() - bytes;

        int height = scenario.Height(frame);
        bytes = GC.GetAllocatedBytesForCurrentThread();
        ticks = Stopwatch.GetTimestamp();
        tree.Update(view, Width, height);
        updateTicks += Stopwatch.GetTimestamp() - ticks;
        updateBytes += GC.GetAllocatedBytesForCurrentThread() - bytes;
    }

    double microsecondsPerTick = 1_000_000.0 / Stopwatch.Frequency;
    return string.Create(
        CultureInfo.InvariantCulture,
        $"{scenario.Name,-22}{buildTicks * microsecondsPerTick / MeasuredFrames,12:0.0}{buildBytes / MeasuredFrames,12}{updateTicks * microsecondsPerTick / MeasuredFrames,12:0.0}{updateBytes / MeasuredFrames,12}");
}

/// <summary>What one frame does: the view it hands the tree, and how tall the screen is.</summary>
internal sealed record Scenario(string Name, Func<int, UiView> Build, Func<int, int> Height);
