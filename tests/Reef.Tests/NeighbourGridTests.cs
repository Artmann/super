using System.Numerics;
using Super.Testing;

namespace Reef.Tests;

public class NeighbourGridTests
{
    private const float Radius = 20f;
    private const float Height = 15f;

    [Theory]
    [Seeds(15)]
    public void Every_fish_within_reach_is_in_a_run_it_gives(int seed)
    {
        var random = new Random(seed);
        var fish = new Vector3[400];
        var grid = Filled(fish, random);

        for (int look = 0; look < 50; look++)
        {
            var position = Somewhere(random);
            float reach = 0.5f + (float)random.NextDouble() * (NeighbourGrid.Cell - 0.5f);
            var found = InRuns(grid, position, reach);

            for (int i = 0; i < fish.Length; i++)
            {
                if (Vector3.Distance(fish[i], position) < reach)
                {
                    Assert.True(found.Contains(i), $"Fish {i} at {fish[i]} is within {reach} of {position} but in no run given.");
                }
            }
        }
    }

    [Theory]
    [Seeds(10)]
    public void The_order_holds_every_fish_once_with_each_cell_in_the_order_it_was_added(int seed)
    {
        var random = new Random(seed);
        var fish = new Vector3[300];
        var grid = Filled(fish, random);
        var order = grid.Order.ToArray();

        Assert.Equal(Enumerable.Range(0, fish.Length), order.Order());

        // Each fish's own cell holds it, and fish that share a cell come in the order they were added.
        Span<NeighbourGrid.Run> runs = stackalloc NeighbourGrid.Run[NeighbourGrid.MostRuns];
        for (int i = 0; i < fish.Length; i++)
        {
            Assert.Equal(1, grid.RunsAround(fish[i], 0f, runs));
            var cell = order[runs[0].Start..runs[0].End];
            Assert.Contains(i, cell);
            Assert.Equal(cell.Order(), cell);
        }
    }

    [Fact]
    public void A_reach_of_half_a_cell_reads_at_most_4_runs_and_a_whole_cell_9()
    {
        var grid = new NeighbourGrid(Radius, Height, 1);
        Span<NeighbourGrid.Run> runs = stackalloc NeighbourGrid.Run[NeighbourGrid.MostRuns];
        var position = new Vector3(1.3f, 7.4f, -2.2f);

        Assert.InRange(grid.RunsAround(position, NeighbourGrid.Cell / 2f, runs), 1, 4);
        Assert.Equal(9, grid.RunsAround(position, NeighbourGrid.Cell, runs));
    }

    [Fact]
    public void A_fish_just_short_of_a_cells_edge_on_every_side_fits_in_the_most_runs()
    {
        var grid = new NeighbourGrid(Radius, Height, 1);
        Span<NeighbourGrid.Run> runs = stackalloc NeighbourGrid.Run[NeighbourGrid.MostRuns];

        // Each coordinate is one step of float below a cell's edge, where adding and taking the reach both round outwards,
        // so each side spans 4 cells instead of 3.
        var position = new Vector3(-5.000000953674316f, 14.999999046325684f, 9.999998092651367f);

        Assert.Equal(16, grid.RunsAround(position, NeighbourGrid.Cell, runs));
    }

    private static NeighbourGrid Filled(Vector3[] fish, Random random)
    {
        var grid = new NeighbourGrid(Radius, Height, fish.Length);
        grid.Clear();
        for (int i = 0; i < fish.Length; i++)
        {
            fish[i] = Somewhere(random);
            grid.Add(i, fish[i]);
        }

        grid.Sort();
        return grid;
    }

    private static HashSet<int> InRuns(NeighbourGrid grid, Vector3 position, float reach)
    {
        Span<NeighbourGrid.Run> runs = stackalloc NeighbourGrid.Run[NeighbourGrid.MostRuns];
        int count = grid.RunsAround(position, reach, runs);
        var found = new HashSet<int>();
        for (int i = 0; i < count; i++)
        {
            for (int place = runs[i].Start; place < runs[i].End; place++)
            {
                found.Add(grid.Order[place]);
            }
        }

        return found;
    }

    private static Vector3 Somewhere(Random random) => new(
        ((float)random.NextDouble() * 2f - 1f) * Radius * 0.7f,
        (float)random.NextDouble() * Height,
        ((float)random.NextDouble() * 2f - 1f) * Radius * 0.7f);
}
