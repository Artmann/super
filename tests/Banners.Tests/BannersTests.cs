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
        foreach (string name in new[] { "towel-color", "towel-normal", "sheet-color", "sheet-normal", "banner-color", "banner-surface", "hammock-color", "hammock-surface", "tennis-ball-color" })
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
    public void C_calms_the_wind_and_the_banner_hangs_down()
    {
        using var run = Start();
        run.Ticks(300);
        var banner = Banner(run);
        float blown = Blown(run, banner);

        run.Input.Press(Key.C);
        // The pointed banner rests with its tip about 0.13 m off straight down, and takes some 1000 ticks to stop swinging.
        run.Ticks(1200);

        Assert.True(blown > 0.3f, $"The banner was blown only {blown} m before the calm.");
        Assert.True(Blown(run, banner) < 0.2f, $"The banner still hangs {Blown(run, banner)} m from straight down in the calm.");
    }

    [Fact]
    public void The_banner_hangs_as_before_once_balls_hit_its_edges_in_still_air()
    {
        using var run = Start();
        run.Input.Press(Key.C);
        run.Ticks(900);
        var physics = run.Service<Physics>();
        var banner = Banner(run);
        var before = physics.Cloth.Points(banner).ToArray();

        // Thirty tennis balls at 11 m/s, at points near either side of the banner, from its top to a metre down. The
        // banner's top corners are at x -0.42 and 0.58, and its top is 2.99 m up.
        var random = new Random(1);
        for (int ball = 0; ball < 30; ball++)
        {
            float side = random.Next(2) == 0 ? -0.42f : 0.58f;
            var target = new Vector3(side + ((random.NextSingle() - 0.5f) * 0.2f), 2.95f - (random.NextSingle() * 0.9f), 0f);
            var from = new Vector3(target.X + ((random.NextSingle() - 0.5f) * 2f), 1.6f, 4f);
            var thrown = run.World.Spawn(
                Transform.At(from),
                Collider.Ball(0.0335f),
                Body.Dynamic(0.058f, bounciness: 0.75f, continuous: true));
            run.Ticks(1);
            float flight = Vector3.Distance(from, target) / 11f;
            physics.Bodies.SetVelocity(thrown, ((target - from) / flight) + (Vector3.UnitY * 9.81f * flight / 2f));
            run.Ticks(6);
        }

        run.Ticks(1800);

        // The loose cloth along the top between two rings can come to rest bulging back instead of forward, so only the
        // points more than 0.25 m down count. Were a fold turned inside out, it would stay bunched up there.
        var after = physics.Cloth.Points(banner).ToArray();
        float furthest = 0f;
        for (int point = 0; point < after.Length; point++)
        {
            if (before[point].Y < 2.74f)
            {
                furthest = MathF.Max(furthest, Vector3.Distance(after[point], before[point]));
            }
        }

        Assert.True(furthest < 0.05f, $"A point of the banner hangs {furthest} m from where it hung before the balls.");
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

    private static readonly Vector2 MiddleOfScreen = new(640f, 400f);

    private static Entity Player(HeadlessRun<BannersGame> run)
    {
        foreach (var character in run.World.Query<Character>())
        {
            return character.Entity;
        }

        throw new InvalidOperationException("There is no player.");
    }

    private static List<Entity> Balls(HeadlessRun<BannersGame> run)
    {
        var balls = new List<Entity>();
        foreach (var body in run.World.Query<Body>())
        {
            if (run.World.Get<Body>(body.Entity).Kind == BodyKind.Dynamic)
            {
                balls.Add(body.Entity);
            }
        }

        return balls;
    }

    [Fact]
    public void A_click_in_the_room_takes_the_mouse_and_escape_gives_it_back_but_a_click_on_a_slider_does_not()
    {
        using var run = Start();
        var mouse = run.Service<Input>().Mouse;
        run.Ticks(5);

        run.Input.Click("wind.strength");
        run.Ticks(2);
        bool afterSlider = mouse.Locked;

        run.Input.Click(MouseButton.Left, MiddleOfScreen);
        run.Ticks(2);
        bool afterRoom = mouse.Locked;

        run.Input.Press(Key.Escape);
        run.Ticks(2);

        Assert.False(afterSlider, "A click on a slider took the mouse.");
        Assert.True(afterRoom, "A click in the room didn't take the mouse.");
        Assert.False(mouse.Locked, "Esc didn't give the mouse back.");
        Assert.Empty(Balls(run));
    }

    [Fact]
    public void W_walks_the_player_towards_the_banner()
    {
        using var run = Start();
        run.Ticks(5);
        var start = run.World.Get<Transform>(Player(run)).Position;

        run.Input.Hold(Key.W);
        run.Ticks(30);
        var end = run.World.Get<Transform>(Player(run)).Position;

        // A second at 3.5 m/s, straight ahead, which is towards the back wall.
        Assert.InRange(start.Z - end.Z, 2.5f, 4f);
        Assert.InRange(MathF.Abs(end.X - start.X), 0f, 0.1f);
    }

    [Fact]
    public void A_click_with_the_mouse_taken_throws_one_ball_forward_in_an_arc_that_bounces_off_the_back_wall()
    {
        using var run = Start();
        run.Ticks(5);
        run.Input.Click(MouseButton.Left, MiddleOfScreen);
        run.Ticks(2);
        Assert.Empty(Balls(run));

        run.Input.Click(MouseButton.Left, MiddleOfScreen);
        run.Ticks(2);
        var ball = Assert.Single(Balls(run));
        var start = run.World.Get<Transform>(ball).Position;

        // It rises first, then falls: the highest point is above where it left the hand and above where it is a few
        // tenths of a second later.
        float highest = start.Y;
        float furthest = start.Z;
        for (int tick = 0; tick < 12; tick++)
        {
            run.Ticks(1);
            var now = run.World.Get<Transform>(ball).Position;
            highest = MathF.Max(highest, now.Y);
            furthest = MathF.Min(furthest, now.Z);
        }

        var later = run.World.Get<Transform>(ball).Position;
        Assert.True(highest > start.Y + 0.05f, $"The ball never rose above {start.Y} m; its highest was {highest} m.");
        Assert.True(later.Y < highest - 0.05f, $"The ball is still at {later.Y} m, near its highest at {highest} m.");
        Assert.True(start.Z - furthest > 3f, $"The ball flew only {start.Z - furthest} m forward.");

        // The room is closed: after three seconds it is still inside, on the floor or bouncing on it.
        run.Ticks(90);
        var landed = run.World.Get<Transform>(ball).Position;
        Assert.InRange(landed.Z, -3f, 9f);
        Assert.InRange(landed.X, -6.5f, 6.5f);
        Assert.InRange(landed.Y, 0f, 4.4f);
    }

    [Fact]
    public void A_ball_thrown_at_the_banner_pushes_it_back()
    {
        using var run = Start();
        run.Input.Press(Key.C);
        run.Ticks(600);
        var banner = Banner(run);

        // Stand a little in front of the banner, so the ball, thrown from right of the eyes, hits its middle.
        run.World.Get<Transform>(Player(run)) = Transform.At(new Vector3(-0.07f, 0f, 2.2f));
        run.Ticks(30);
        run.Input.Click(MouseButton.Left, MiddleOfScreen);
        run.Ticks(2);
        var rest = run.Service<Physics>().Cloth.Points(banner).ToArray();
        run.Input.Click(MouseButton.Left, MiddleOfScreen);

        float pushed = 0f;
        for (int tick = 0; tick < 20; tick++)
        {
            run.Ticks(1);
            var now = run.Service<Physics>().Cloth.Points(banner);
            for (int point = 0; point < rest.Length; point++)
            {
                pushed = MathF.Max(pushed, rest[point].Z - now[point].Z);
            }
        }

        Assert.True(pushed > 0.2f, $"The ball pushed the banner back only {pushed} m.");
    }
}
