using System.Numerics;
using Super;
using Super.Testing;

namespace Vista.Tests;

public sealed class VistaTests
{
    [Fact]
    public void Every_town_part_gives_way_to_one_stand_in_over_the_same_swap()
    {
        using var run = HeadlessGame.Create<VistaGame>(1);
        var parts = new Dictionary<Vector3, int>();
        var standIns = new Dictionary<Vector3, int>();
        foreach (var row in run.World.Query<Model>())
        {
            if (row.First.Range is not { } range)
            {
                continue;
            }

            if (range.GivesWay is { } givesWay)
            {
                Assert.Equal(Towns.Swap, givesWay);
                Count(parts, range.SwapFrom!.Value);
            }

            if (range.StandsIn is { } standsIn)
            {
                Assert.Equal(Towns.Swap, standsIn);
                Count(standIns, range.SwapFrom!.Value);
            }
        }

        // A stand-in and its parts swap together only when they measure from the same place.
        Assert.Equal(Towns.Count, standIns.Count);
        Assert.All(standIns, town => Assert.Equal(1, town.Value));
        Assert.Equal(standIns.Keys.OrderBy(Key), parts.Keys.OrderBy(Key));
        Assert.Equal(run.Game.TownParts, parts.Values.Sum());
        Assert.All(parts, town => Assert.Equal(run.Game.TownParts / Towns.Count, town.Value));
    }

    [Fact]
    public void The_flight_crosses_the_whole_swap()
    {
        var town = Towns.Middle(0);

        float start = Vector3.Distance(VistaGame.Pose(0f).Position, town);
        float end = Vector3.Distance(VistaGame.Pose(40f).Position, town);

        Assert.True(start > Towns.Swap.End, $"The flight starts {start} m from the town, inside the swap.");
        Assert.True(end < Towns.Swap.Start, $"The flight ends {end} m from the town, before the swap is over.");
    }

    private static void Count(Dictionary<Vector3, int> counts, Vector3 place) =>
        counts[place] = counts.GetValueOrDefault(place) + 1;

    private static string Key(Vector3 place) => FormattableString.Invariant($"{place.X:F3} {place.Z:F3}");
}
