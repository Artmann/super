using System.Numerics;
using Rendition;
using Rendition.Passes;

namespace Super.Tests;

/// <summary>The draws near enough a light for its shadow tiles, which are all a tile tries.</summary>
public class NearDrawsTests
{
    private static readonly Matrix4x4 LookingDownZ = Matrix4x4.CreateLookAt(Vector3.Zero, -Vector3.UnitZ, Vector3.UnitY);
    private static readonly Matrix4x4 Perspective = Projection.PerspectiveInfiniteReversedZ(MathF.PI / 3f, 16f / 9f, 0.1f);
    private const float Radius = 0.5f;
    private static readonly List<PartDetail> Parts = [default, new PartDetail(Vector3.Zero, Radius, [], HalfSize: new Vector3(0.5f, 0.1f, 0.3f))];

    [Theory]
    [MemberData(nameof(Seeds))]
    public void Every_tile_picks_from_the_near_draws_all_that_its_light_reaches(int seed)
    {
        var random = new Random(seed);
        var measured = Measured(random, 400, out var draws);
        var tiles = Tiles([Lamp(random, 1), Lamp(random, 2), Lamp(random, 3), Spot(random, 4), Spot(random, 5)]);
        var near = new NearDraws();
        near.Begin(draws, EveryoneCasts);
        int picked = 0;
        int tried = 0;
        foreach (var tile in tiles)
        {
            var view = new DetailView(tile.Matrix, tile.Eye, tile.PixelsAtOneUnit, 0f, 1f, far: true) { TestBoxes = true };
            var indices = near.Of(tile, measured, cull: true);
            var all = Picked(new DrawItem[draws.Length * 2], into => DrawSelection.Select(view, draws, measured, into));
            var actual = Picked(new DrawItem[draws.Length * 2], into => DrawSelection.SelectAmong(view, near.Of(tile, measured, cull: true), draws, measured, into));

            // A tile's planes alone also keep a draw past one of its far corners. The light doesn't reach it.
            var reached = all.Where(draw => draw.Detail.Index == 0 || Vector3.Distance(draw.Transform.Translation, tile.Eye) - Radius <= tile.Reach);
            Assert.Equal(reached.Select(draw => draw.Transform), actual.Select(draw => draw.Transform));
            picked += actual.Length;
            tried += indices.Length;
        }

        // Some draws were in view, and most were never tried.
        Assert.True(picked > 0);
        Assert.InRange(tried, picked, draws.Length * tiles.Length / 2);
    }

    // A lamp's face is as wide as it is deep, so with a range of 2 its far corner is at (2, 2, 2).
    [Fact]
    public void A_tile_reaches_as_far_as_its_far_corners()
    {
        Assert.Equal(3.4641f, ShadowTileAtlas.TileReach(scale: 1f, range: 2f), 3);
    }

    [Fact]
    public void A_frame_that_culls_nothing_tries_every_draw()
    {
        var measured = Measured(new Random(1), 50, out var draws);
        var near = new NearDraws();
        near.Begin(draws, EveryoneCasts);

        Assert.Equal(Enumerable.Range(0, 50), near.Of(Tiles([Lamp(new Random(1), 1)])[0], measured, cull: false).ToArray());
    }

    [Fact]
    public void A_draw_that_came_nearer_since_the_last_frame_is_found()
    {
        var tile = Tiles([new LocalLight { Key = 1, Position = new Vector3(0f, 0f, -10f), Radiance = Vector3.One, Range = 2f, CastsShadow = true }])[0];
        var near = new NearDraws();
        var measured = new DrawBalls();
        DrawItem[] far = [At(new Vector3(0f, 0f, -20f))];
        near.Begin(far, EveryoneCasts);
        measured.Measure(far, Parts);
        Assert.Empty(near.Of(tile, measured, cull: true).ToArray());

        DrawItem[] close = [At(new Vector3(0f, 0f, -11f))];
        near.Begin(close, EveryoneCasts);
        measured.Measure(close, Parts);

        Assert.Equal([0], near.Of(tile, measured, cull: true).ToArray());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_draw_whose_material_casts_none_is_never_tried(bool cull)
    {
        var tile = Tiles([new LocalLight { Key = 1, Position = new Vector3(0f, 0f, -10f), Radiance = Vector3.One, Range = 2f, CastsShadow = true }])[0];
        var place = new Vector3(0f, 0f, -11f);
        DrawItem[] draws = [At(place), At(place) with { Material = new MaterialHandle(1) }, At(place)];
        var measured = new DrawBalls();
        measured.Measure(draws, Parts);
        var near = new NearDraws();

        near.Begin(draws, material => material.Index == 1);

        Assert.Equal([0, 2], near.Of(tile, measured, cull).ToArray());
    }

    private static bool EveryoneCasts(MaterialHandle material) => false;

    public static TheoryData<int> Seeds() => [.. Enumerable.Range(1, 12)];

    private static DrawItem[] Picked(DrawItem[] into, Func<DrawItem[], int> select) => [.. into.Take(select(into))];

    private static DrawBalls Measured(Random random, int count, out DrawItem[] draws)
    {
        draws = [.. Enumerable.Range(0, count).Select(i => At(Place(random, 15f), i % 97 == 0 ? 0 : 1))];
        var measured = new DrawBalls();
        measured.Measure(draws, Parts);
        return measured;
    }

    // A draw of part 0 has no bounds, so every view keeps it.
    private static DrawItem At(Vector3 position, int part = 1) =>
        new() { Transform = Matrix4x4.CreateTranslation(position), IndexCount = 3, Detail = new DetailHandle(part) };

    private static Vector3 Place(Random random, float spread) => new Vector3(0f, 0f, -20f) + spread * 2f * new Vector3(
        random.NextSingle() - 0.5f, random.NextSingle() - 0.5f, random.NextSingle() - 0.5f);

    private static LocalLight Lamp(Random random, int key) =>
        new() { Key = key, Position = Place(random, 6f), Radiance = Vector3.One, Range = 2f + 3f * random.NextSingle(), CastsShadow = true };

    private static LocalLight Spot(Random random, int key) => Lamp(random, key) with
    {
        Direction = Vector3.Normalize(Place(random, 1f) + new Vector3(0f, 0f, 20f)), OuterAngle = 0.3f + random.NextSingle(), Range = 6f,
    };

    private static ShadowView[] Tiles(LocalLight[] lights)
    {
        var prepared = new LocalLights();
        prepared.Prepare(lights, (LookingDownZ, Perspective, 720), new GpuLocalLight[LocalLight.MaxPerFrame], new GpuShadowTile[LocalLights.MaxTiles]);
        return prepared.Tiles.ToArray();
    }
}
