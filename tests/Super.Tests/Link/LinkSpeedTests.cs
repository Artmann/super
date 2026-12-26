using System.Diagnostics;
using System.Numerics;
using Xunit.Abstractions;

namespace Super.Tests.Link;

[Collection(LinkCollection.Name)]
[Trait("Speed", "Slow")]
public class LinkSpeedTests(ITestOutputHelper output)
{
    private const int Entities = 5000;
    private const int Frames = 200;

    /// <summary>What a tick may cost more with a program on the link that's told of everything, in milliseconds.</summary>
    private const double MostExtra = 1.0;

    /// <summary>
    /// A tick of a world where everything moves, with nobody on the link and with a program that's told of it all. The
    /// middle time of many counts, as anything else on the machine only makes some of them slow.
    /// </summary>
    [Fact]
    public async Task Costs_the_game_little_with_thousands_of_entities_that_all_move()
    {
        using var stage = new LinkStage();
        for (int i = 0; i < Entities; i++)
        {
            stage.World.Spawn(Transform.At(new Vector3(i, 0f, 0f)), new Health(i), new Model(ModelRef.Cube));
        }

        stage.Host.Game.Each = () =>
        {
            foreach (var row in stage.World.Query<Transform>())
            {
                row.First.Position.Y += 0.01f;
            }
        };

        Middle(stage);
        double off = Middle(stage);

        using var program = stage.Call();
        program.Send("watch entities");
        program.Until("tick");
        long told = 0;
        program.Meanwhile = () => { };
        var reading = Task.Run(() =>
        {
            while (program.Next() is { } line)
            {
                told += line.StartsWith("tick ", StringComparison.Ordinal) ? 1 : 0;
            }
        });
        Middle(stage);
        double on = Middle(stage);
        stage.Link.Dispose();

        // Hanging up while it reads may end that with an error, which is fine here.
        await reading.ContinueWith(_ => { }, TaskScheduler.Default);

        string took = $"A tick took {off:0.000} ms with nobody on the link and {on:0.000} ms with a program told of {Entities} moving entities, {told} times in {2 * Frames} ticks.";
        output.WriteLine(took);
        Assert.True(told > 0, took);
        Assert.True(on - off < MostExtra, took);
    }

    private static double Middle(LinkStage stage)
    {
        double[] times = new double[Frames];
        for (int i = 0; i < Frames; i++)
        {
            long start = Stopwatch.GetTimestamp();
            stage.Frame();
            times[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;

            // As much rest as a real game has between ticks, so the link's own threads get to send.
            Thread.Sleep(5);
        }

        Array.Sort(times);
        return times[Frames / 2];
    }
}
