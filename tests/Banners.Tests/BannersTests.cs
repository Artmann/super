using System.Numerics;
using BannersExample;
using Super;
using Super.Physics;
using Super.Testing;

namespace Banners.Tests;

[Trait("Speed", "Slow")]
public class BannersTests
{
    private static HeadlessRun<BannersGame> Start() => HeadlessGame.Create<BannersGame>(1, services => services.AddSuperPhysics());

    private static List<Entity> Sheets(HeadlessRun<BannersGame> run)
    {
        var sheets = new List<Entity>();
        foreach (var sheet in run.World.Query<Cloth>())
        {
            sheets.Add(sheet.Entity);
        }

        return sheets;
    }

    /// <summary>The silk banner on the beam: the one silk sheet sewn on by its top edge.</summary>
    private static Entity Silk(HeadlessRun<BannersGame> run) =>
        Sheets(run).Single(sheet => run.World.Get<Cloth>(sheet) is { Pinned: ClothEdge.Top } cloth && cloth.Fabric == Fabric.Silk);

    /// <summary>How far the bottom middle of a banner is from straight under its top, along the ground.</summary>
    private static float Blown(HeadlessRun<BannersGame> run, Entity banner)
    {
        var points = run.Service<Physics>().Cloth.Points(banner);
        var cloth = run.World.Get<Cloth>(banner);
        int across = (int)MathF.Round(cloth.Width * cloth.CellsPerMetre) + 1;
        var top = points[across / 2];
        var bottom = points[^(across - (across / 2))];
        return new Vector2(bottom.X - top.X, bottom.Z - top.Z).Length();
    }

    [Fact]
    public void Every_sheet_stays_in_one_piece_in_the_gusts_and_silk_blows_out()
    {
        using var run = Start();
        run.Ticks(1);
        var sheets = Sheets(run);
        Assert.Equal(9, sheets.Count);

        run.Ticks(600);
        foreach (var sheet in sheets)
        {
            // The top left corner is sewn on in every sheet here, and no point of a whole sheet is further from it
            // than the sheet's diagonal, with a little give.
            var cloth = run.World.Get<Cloth>(sheet);
            float reach = 1.1f * MathF.Sqrt((cloth.Width * cloth.Width) + (cloth.Height * cloth.Height));
            var points = run.Service<Physics>().Cloth.Points(sheet).ToArray();
            var corner = points[0];
            Assert.All(points, point =>
            {
                Assert.True(float.IsFinite(point.X) && float.IsFinite(point.Y) && float.IsFinite(point.Z), $"A point of {sheet} is at {point}.");
                Assert.True(Vector3.Distance(point, corner) < reach, $"A point of {sheet} flew to {point}, {Vector3.Distance(point, corner)} m from its corner at {corner}.");
            });
        }

        Assert.True(Blown(run, Silk(run)) > 0.5f, $"The silk banner is blown only {Blown(run, Silk(run))} m.");
    }

    [Fact]
    public void W_calms_the_wind_and_the_banners_hang_down()
    {
        using var run = Start();
        run.Ticks(300);
        var silk = Silk(run);
        float blown = Blown(run, silk);

        run.Input.Press(Key.W);
        run.Ticks(600);

        Assert.True(blown > 0.5f, $"The silk banner was blown only {blown} m before the calm.");
        Assert.True(Blown(run, silk) < 0.2f, $"The silk banner still hangs {Blown(run, silk)} m from straight down in the calm.");
    }

    [Fact]
    public void The_pennant_goes_where_its_bearer_walks()
    {
        using var run = Start();
        run.Ticks(1);
        var pennant = Sheets(run).Single(sheet => run.World.Has<Parent>(sheet));
        float before = run.Service<Physics>().Cloth.Points(pennant)[0].X;

        run.Ticks(120);

        float after = run.Service<Physics>().Cloth.Points(pennant)[0].X;
        Assert.True(after - before > 1.5f, $"The pennant's sewn-on corner moved from x {before} to {after}.");
    }
}
