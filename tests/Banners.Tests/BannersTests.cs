using System.Numerics;
using BannersExample;
using Microsoft.Extensions.DependencyInjection;
using Super;
using Super.Physics;
using Super.Testing;

namespace Banners.Tests;

[Trait("Speed", "Slow")]
public class BannersTests
{
    private static readonly byte[] Pixel = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");

    /// <summary>The scene with stand-ins for its models and textures, which only the cooker makes.</summary>
    private static HeadlessRun<BannersGame> Start()
    {
        var files = new MemoryContent();
        foreach (string name in new[] { "towel-color", "towel-normal", "sheet-color", "sheet-normal", "banner-color", "banner-surface", "hammock-color", "hammock-surface" })
        {
            files.Add($"textures/{name}.png", Pixel);
        }

        foreach (string model in new[] { "rack", "banner-post", "hammock" })
        {
            files.AddModel($"models/{model}.glb");
        }

        var content = new Content(files);
        return HeadlessGame.Create<BannersGame>(1, services =>
        {
            services.AddSuperPhysics();
            services.AddSingleton(content);
        });
    }

    private static List<Entity> Sheets(HeadlessRun<BannersGame> run)
    {
        var sheets = new List<Entity>();
        foreach (var sheet in run.World.Query<Cloth>())
        {
            sheets.Add(sheet.Entity);
        }

        return sheets;
    }

    /// <summary>The wool banner on the post: the one sheet hung from three rings.</summary>
    private static Entity Banner(HeadlessRun<BannersGame> run) =>
        Sheets(run).Single(sheet => run.World.Get<Cloth>(sheet).Pinned == (ClothEdge.TopCorners | ClothEdge.TopMiddle));

    /// <summary>The towel: the one sheet that isn't sewn on at all.</summary>
    private static Entity Towel(HeadlessRun<BannersGame> run) =>
        Sheets(run).Single(sheet => run.World.Get<Cloth>(sheet).Pinned == ClothEdge.None);

    /// <summary>How far the banner's point is from straight under the middle of its top, along the ground.</summary>
    private static float Blown(HeadlessRun<BannersGame> run, Entity banner)
    {
        var points = run.Service<Physics>().Cloth.Points(banner);
        var cloth = run.World.Get<Cloth>(banner);
        int across = (int)MathF.Round(cloth.Width * (1f + cloth.Gather) * cloth.CellsPerMetre) + 1;
        var top = points[across / 2];
        var tip = points[^(across - (across / 2))];
        return new Vector2(tip.X - top.X, tip.Z - top.Z).Length();
    }

    [Fact]
    public void Every_sheet_stays_in_one_piece_in_the_gusts_and_the_banner_blows_out()
    {
        using var run = Start();
        run.Ticks(1);
        var sheets = Sheets(run);
        Assert.Equal(4, sheets.Count);

        run.Ticks(600);
        foreach (var sheet in sheets)
        {
            // No point of a whole sheet is further from its first corner than the sheet's diagonal, with a little give.
            var cloth = run.World.Get<Cloth>(sheet);
            float length = cloth.Height + cloth.Point;
            float width = cloth.Width * (1f + cloth.Gather);
            float reach = 1.1f * MathF.Sqrt((width * width) + (length * length));
            var points = run.Service<Physics>().Cloth.Points(sheet).ToArray();
            var corner = points[0];
            Assert.All(points, point =>
            {
                Assert.True(float.IsFinite(point.X) && float.IsFinite(point.Y) && float.IsFinite(point.Z), $"A point of {sheet} is at {point}.");
                Assert.True(Vector3.Distance(point, corner) < reach, $"A point of {sheet} flew to {point}, {Vector3.Distance(point, corner)} m from its corner at {corner}.");
            });
        }

        Assert.True(Blown(run, Banner(run)) > 0.3f, $"The banner is blown only {Blown(run, Banner(run))} m.");
    }

    [Fact]
    public void W_calms_the_wind_and_the_banner_hangs_down()
    {
        using var run = Start();
        run.Ticks(300);
        var banner = Banner(run);
        float blown = Blown(run, banner);

        run.Input.Press(Key.W);
        run.Ticks(600);

        Assert.True(blown > 0.3f, $"The banner was blown only {blown} m before the calm.");
        Assert.True(Blown(run, banner) < 0.15f, $"The banner still hangs {Blown(run, banner)} m from straight down in the calm.");
    }

    [Fact]
    public void The_sliders_set_the_wind_and_turning_it_round_blows_the_banner_back()
    {
        using var run = Start();
        run.Ticks(300);
        var banner = Banner(run);
        float before = TipBehind(run, banner);

        // The middle of each track: half strength, about 10 metres a second, and 180 degrees, blowing away from the camera.
        run.Input.Click("wind.strength");
        run.Ticks(1);
        run.Input.Click("wind.direction");
        run.Ticks(600);

        var wind = WindNow(run);
        Assert.Equal(0.5f, wind.Strength, 0.02f);
        Assert.True(wind.Direction.Z < -0.99f, $"The wind blows along {wind.Direction}, not away from the camera.");
        Assert.True(before < -0.3f, $"The banner's tip was only {-before} m in front of its top in the first wind.");
        Assert.True(TipBehind(run, banner) > 0.3f, $"The banner's tip is only {TipBehind(run, banner)} m behind its top after the wind turned.");
    }

    private static Wind WindNow(HeadlessRun<BannersGame> run)
    {
        foreach (var wind in run.World.Query<Wind>())
        {
            return run.World.Get<Wind>(wind.Entity);
        }

        throw new InvalidOperationException("There is no wind.");
    }

    /// <summary>How far the banner's point is behind the middle of its top, away from the camera.</summary>
    private static float TipBehind(HeadlessRun<BannersGame> run, Entity banner)
    {
        var points = run.Service<Physics>().Cloth.Points(banner);
        var cloth = run.World.Get<Cloth>(banner);
        int across = (int)MathF.Round(cloth.Width * (1f + cloth.Gather) * cloth.CellsPerMetre) + 1;
        return points[across / 2].Z - points[^(across - (across / 2))].Z;
    }

    [Fact]
    public void The_towel_stays_over_the_rack_s_rails_in_the_gusts()
    {
        using var run = Start();
        run.Ticks(1200);

        // The rails are 1.72 m up and the towel hangs about 0.6 m down each side of them: had it slid off, it would lie
        // on the floor.
        var points = run.Service<Physics>().Cloth.Points(Towel(run)).ToArray();
        float lowest = points.Min(point => point.Y);
        float highest = points.Max(point => point.Y);
        Assert.True(lowest > 0.9f, $"The towel's lowest point is {lowest} m up, so it slid off the rails.");
        Assert.InRange(highest, 1.7f, 1.8f);
    }
}
