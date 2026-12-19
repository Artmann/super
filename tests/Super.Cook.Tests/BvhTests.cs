using System.Numerics;
using System.Runtime.Intrinsics;
using Super.Cook.Models;
using Super.Testing;

namespace Super.Cook.Tests;

/// <summary>
/// The tree the mask baker traces its rays in. Its quick ways, eight rays at once and triangles gathered once, are held
/// to the answers of the plain walk, and the plain walk to testing every triangle.
/// </summary>
public sealed class BvhTests
{
    private const float Reach = 0.4f;

    /// <summary>Small triangles scattered through a cube two metres across, as corners and indices.</summary>
    private static (Vector3[] Positions, int[] Indices) Scatter(Random random, int count)
    {
        var positions = new Vector3[count * 3];
        for (int triangle = 0; triangle < count; triangle++)
        {
            var centre = Point(random, 1f);
            for (int corner = 0; corner < 3; corner++)
            {
                positions[triangle * 3 + corner] = centre + Point(random, 0.15f);
            }
        }

        return (positions, Enumerable.Range(0, count * 3).ToArray());
    }

    private static Vector3 Point(Random random, float reach) =>
        new Vector3(random.NextSingle() - 0.5f, random.NextSingle() - 0.5f, random.NextSingle() - 0.5f) * (2f * reach);

    private static Vector3 Direction(Random random)
    {
        while (true)
        {
            var point = Point(random, 1f);
            if (point.LengthSquared() is > 0.01f and < 1f)
            {
                return Vector3.Normalize(point);
            }
        }
    }

    private static BvhPackets.Rays Rays(Vector3 origin, Vector3[] directions, float reach) => new(
        origin,
        Vector256.Create(directions.Select(d => d.X).ToArray()),
        Vector256.Create(directions.Select(d => d.Y).ToArray()),
        Vector256.Create(directions.Select(d => d.Z).ToArray()),
        reach);

    /// <summary>How far along the ray its nearest triangle is, testing every one, or null when it hits none in reach.</summary>
    private static double? NearestByHand(Vector3[] positions, Vector3 origin, Vector3 direction, float reach)
    {
        double? nearest = null;
        for (int i = 0; i < positions.Length; i += 3)
        {
            if (HitByHand(positions[i], positions[i + 1], positions[i + 2], origin, direction) is { } at
                && at < reach && !(at >= nearest))
            {
                nearest = at;
            }
        }

        return nearest;
    }

    // Where the ray crosses the triangle's plane, kept when that point is on the inside of all three edges.
    private static double? HitByHand(Vector3 a, Vector3 b, Vector3 c, Vector3 origin, Vector3 direction)
    {
        var normal = Vector3.Cross(b - a, c - a);
        double facing = Vector3.Dot(normal, direction);
        if (Math.Abs(facing) < 1e-9)
        {
            return null;
        }

        double at = Vector3.Dot(normal, a - origin) / facing;
        var point = origin + direction * (float)at;
        bool inside = Vector3.Dot(Vector3.Cross(b - a, point - a), normal) >= 0f
            && Vector3.Dot(Vector3.Cross(c - b, point - b), normal) >= 0f
            && Vector3.Dot(Vector3.Cross(a - c, point - c), normal) >= 0f;
        return inside && at > 1e-4 ? at : null;
    }

    [Theory]
    [Seeds(12)]
    public void The_nearest_hit_is_the_one_found_by_testing_every_triangle(int seed)
    {
        var random = new Random(seed);
        var (positions, indices) = Scatter(random, 400);
        var bvh = new Bvh(positions, indices);

        int hits = 0;
        for (int ray = 0; ray < 300; ray++)
        {
            var origin = Point(random, 1f);
            var direction = Direction(random);

            bool hit = bvh.Closest(origin, direction, Reach, out float distance, out var normal);

            // A ray that grazes an edge or ends right at a triangle may round either way, so those aren't judged.
            double? expected = NearestByHand(positions, origin, direction, Reach + 1e-3f);
            double? certain = NearestByHand(positions, origin, direction, Reach - 1e-3f);
            if (expected is null)
            {
                Assert.False(hit);
            }
            else if (certain is not null)
            {
                Assert.True(hit);
                Assert.Equal(certain.Value, distance, 1e-3);
                Assert.Equal(1f, normal.Length(), 1e-3f);
                hits++;
            }
        }

        Assert.True(hits > 20, $"Only {hits} rays hit, too few to tell.");
    }

    [Theory]
    [Seeds(12)]
    public void Any_says_whether_a_nearest_hit_exists(int seed)
    {
        var random = new Random(seed);
        var (positions, indices) = Scatter(random, 400);
        var bvh = new Bvh(positions, indices);

        int blocked = 0;
        for (int ray = 0; ray < 300; ray++)
        {
            var origin = Point(random, 1f);
            var direction = Direction(random);

            bool any = bvh.Any(origin, direction, Reach);

            Assert.Equal(bvh.Closest(origin, direction, Reach, out _, out _), any);
            blocked += any ? 1 : 0;
        }

        Assert.InRange(blocked, 20, 280);
    }

    [Theory]
    [Seeds(12)]
    public void Eight_rays_at_once_each_get_the_answer_they_get_alone(int seed)
    {
        var random = new Random(seed);
        var (positions, indices) = Scatter(random, 400);
        var bvh = new Bvh(positions, indices);

        int blocked = 0;
        for (int packet = 0; packet < 100; packet++)
        {
            var origin = Point(random, 1f);
            var directions = Enumerable.Range(0, 8).Select(_ => Direction(random)).ToArray();
            // One ray along an axis, which the boxes' test can't take with the others.
            directions[packet % 8] = packet % 2 == 0 ? Vector3.UnitX : -Vector3.UnitZ;

            int found = bvh.AnyOfEight(Rays(origin, directions, Reach));

            for (int lane = 0; lane < 8; lane++)
            {
                bool alone = bvh.Any(origin, directions[lane], Reach);
                Assert.Equal(alone, (found >> lane & 1) != 0);
                blocked += alone ? 1 : 0;
            }
        }

        Assert.InRange(blocked, 50, 750);
    }

    [Theory]
    [Seeds(12)]
    public void Rays_among_the_triangles_gathered_round_a_point_hit_what_they_hit_in_the_tree(int seed)
    {
        var random = new Random(seed);
        var (positions, indices) = Scatter(random, 400);
        var bvh = new Bvh(positions, indices);
        const float reach = 0.2f;
        Span<int> gathered = stackalloc int[400];

        int hits = 0;
        for (int packet = 0; packet < 100; packet++)
        {
            var origin = Point(random, 1f);
            var directions = Enumerable.Range(0, 8).Select(_ => Direction(random)).ToArray();
            int count = bvh.Touching(origin - new Vector3(reach), origin + new Vector3(reach), gathered);

            bvh.ClosestOfEight(gathered[..count], Rays(origin, directions, reach), out var distances, out var found);

            for (int lane = 0; lane < 8; lane++)
            {
                bool hit = bvh.Closest(origin, directions[lane], reach, out float distance, out var normal);
                Assert.Equal(hit, found[lane] >= 0);
                if (hit)
                {
                    Assert.Equal(distance, distances[lane]);
                    Assert.Equal(normal, bvh.NormalOf(found[lane]));
                    hits++;
                }
            }
        }

        Assert.True(hits > 20, $"Only {hits} rays hit, too few to tell.");
    }

    [Fact]
    public void Touching_finds_the_triangles_whose_bounds_reach_into_the_box_and_no_others()
    {
        // Four triangles in a row along x, each 0.5 wide, at x = 0, 1, 2 and 3.
        var positions = new List<Vector3>();
        for (int i = 0; i < 4; i++)
        {
            positions.AddRange([new Vector3(i, 0f, 0f), new Vector3(i + 0.5f, 0f, 0f), new Vector3(i, 0.5f, 0f)]);
        }

        var bvh = new Bvh(positions.ToArray(), Enumerable.Range(0, 12).ToArray());
        Span<int> found = stackalloc int[4];

        // From 0.9 to 2.1 reaches the triangles at 1 and 2 only.
        int count = bvh.Touching(new Vector3(0.9f, -1f, -1f), new Vector3(2.1f, 1f, 1f), found);

        Assert.Equal(2, count);
        Assert.Equal(0, bvh.Touching(new Vector3(0.6f, -1f, -1f), new Vector3(0.9f, 1f, 1f), found));
        Assert.Equal(4, bvh.Touching(new Vector3(-1f), new Vector3(4f), found));
    }

    [Fact]
    public void Touching_says_when_more_triangles_touch_than_fit()
    {
        var (positions, indices) = Scatter(new Random(1), 50);
        var bvh = new Bvh(positions, indices);

        Assert.Equal(-1, bvh.Touching(new Vector3(-2f), new Vector3(2f), stackalloc int[49]));
        Assert.Equal(50, bvh.Touching(new Vector3(-2f), new Vector3(2f), stackalloc int[50]));
    }

    [Fact]
    public void A_thousand_triangles_in_the_same_place_still_build_and_are_hit()
    {
        // No cut can part triangles that share a centre, so the builder has to halve them by count.
        var positions = new[] { new Vector3(0f, 0f, 0f), new Vector3(1f, 0f, 0f), new Vector3(0f, 1f, 0f) };
        var indices = Enumerable.Repeat(new[] { 0, 1, 2 }, 1000).SelectMany(triangle => triangle).ToArray();

        var bvh = new Bvh(positions, indices);

        Assert.Equal(1000, bvh.Count);
        Assert.True(bvh.Closest(new Vector3(0.2f, 0.2f, 1f), -Vector3.UnitZ, 2f, out float distance, out var normal));
        Assert.Equal(1f, distance, 1e-5f);
        Assert.Equal(Vector3.UnitZ, normal);
        Assert.False(bvh.Any(new Vector3(0.8f, 0.8f, 1f), -Vector3.UnitZ, 2f));
    }

    [Fact]
    public void A_triangle_without_area_is_left_out()
    {
        var positions = new[]
        {
            new Vector3(0f, 0f, 0f), new Vector3(1f, 0f, 0f), new Vector3(0f, 1f, 0f),
            new Vector3(0f, 0f, 0.5f), new Vector3(1f, 0f, 0.5f), new Vector3(2f, 0f, 0.5f),
        };

        var bvh = new Bvh(positions, [0, 1, 2, 3, 4, 5]);

        Assert.Equal(1, bvh.Count);
        Assert.Equal(0, new Bvh(positions, [3, 4, 5]).Count);
        Assert.False(new Bvh(positions, [3, 4, 5]).Any(new Vector3(0.5f, 1f, 0.5f), -Vector3.UnitY, 2f));
    }
}
