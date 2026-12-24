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

    /// <summary>The towel: the one sheet pegged along its whole top.</summary>
    private static Entity Towel(HeadlessRun<BannersGame> run) =>
        Sheets(run).Single(sheet => run.World.Get<Cloth>(sheet).Pinned == ClothEdge.Top);

    /// <summary>
    /// Takes down every sheet but <paramref name="kept"/>, and gives it back. Sheets don't touch each other, so it hangs
    /// and swings to the last bit as it does among them, and the test only waits for the one it looks at.
    /// </summary>
    private static Entity Only(HeadlessRun<BannersGame> run, Entity kept)
    {
        foreach (var sheet in Sheets(run))
        {
            if (sheet != kept)
            {
                run.World.Destroy(sheet);
            }
        }

        return kept;
    }

    /// <summary>
    /// Runs until <paramref name="holds"/> with the sheet hanging still, none of its points moving 5 mm in a second, or
    /// for <paramref name="most"/> ticks. A sheet that is still and right stays so, which saves the rest of the wait.
    /// </summary>
    private static void RunUntilStill(HeadlessRun<BannersGame> run, Entity sheet, int most, Func<bool> holds)
    {
        const int second = 30;
        var physics = run.Service<Physics>();
        for (int ticks = 0; ticks < most; ticks += second)
        {
            var before = physics.Cloth.Points(sheet).ToArray();
            run.Ticks(second);
            if (Furthest(before, physics.Cloth.Points(sheet)) < 0.005f && holds())
            {
                return;
            }
        }
    }

    /// <summary>How far the point that moved the most has moved.</summary>
    private static float Furthest(ReadOnlySpan<Vector3> before, ReadOnlySpan<Vector3> after)
    {
        float furthest = 0f;
        for (int point = 0; point < before.Length; point++)
        {
            furthest = MathF.Max(furthest, Vector3.Distance(before[point], after[point]));
        }

        return furthest;
    }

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
        var banner = Only(run, Banner(run));
        run.Ticks(300);
        float blown = Blown(run, banner);

        run.Input.Press(Key.C);
        // The pointed banner rests with its tip about 0.13 m off straight down, and takes some 700 ticks to stop swinging.
        RunUntilStill(run, banner, 1200, () => Blown(run, banner) < 0.2f);

        Assert.True(blown > 0.3f, $"The banner was blown only {blown} m before the calm.");
        Assert.True(Blown(run, banner) < 0.2f, $"The banner still hangs {Blown(run, banner)} m from straight down in the calm.");
    }

    [Fact]
    public void Balls_at_the_banner_s_edges_in_still_air_never_leave_it_passing_through_itself()
    {
        using var run = Start();
        var banner = Only(run, Banner(run));
        run.Input.Press(Key.C);
        run.Ticks(900);
        var physics = run.Service<Physics>();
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

        // The gathered cloth can settle with a fold bulging back instead of forward, and which way differs between
        // machines, so this counts where the cloth passes through itself rather than how far its points moved. A fold
        // turned inside out stays pushed through. The loose cloth gathered between the rings along the top can already
        // rest folded into itself on some machines, so this checks that the balls add no crossings rather than that
        // there are none. It can only rest so in a few places, though: bending by distance, as the banner once did, it
        // hung through itself in 47 before any ball, more than the balls left, and passed the check below.
        var cloth = run.World.Get<Cloth>(banner);
        int atRest = Crossings(before, cloth);
        RunUntilStill(run, banner, 1800, () => Crossings(physics.Cloth.Points(banner), cloth) <= atRest);
        int after = Crossings(physics.Cloth.Points(banner), cloth);

        Assert.True(atRest <= 10, $"The banner passes through itself in {atRest} places before any ball is thrown.");
        Assert.True(after <= atRest, $"The banner passes through itself in {after} places once the balls have settled, and in {atRest} before them.");
    }

    [Fact]
    public void The_sliders_set_the_wind_and_turning_it_round_blows_the_banner_back()
    {
        using var run = Start();
        var banner = Only(run, Banner(run));
        run.Ticks(300);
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
    public void Balls_thrown_at_the_towel_never_leave_it_passing_through_itself()
    {
        using var run = Start();
        var towel = Only(run, Towel(run));
        run.Input.Press(Key.C);
        run.Ticks(600);
        var physics = run.Service<Physics>();
        int before = Crossings(physics.Cloth.Points(towel), run.World.Get<Cloth>(towel));

        // Thirty tennis balls at 11 m/s from the room at the towel, which hangs from the back rail, 1.7 m up, to about
        // 1 m up, from x -4.15 to -3.55.
        var random = new Random(1);
        int most = 0;
        for (int ball = 0; ball < 30; ball++)
        {
            var target = new Vector3(-4.1f + (random.NextSingle() * 0.5f), 1.2f + (random.NextSingle() * 0.45f), 0f);
            var from = new Vector3(target.X + ((random.NextSingle() - 0.5f) * 2f), 1.6f, 4f);
            var thrown = run.World.Spawn(
                Transform.At(from),
                Collider.Ball(0.0335f),
                Body.Dynamic(0.058f, bounciness: 0.75f, continuous: true));
            run.Ticks(1);
            float flight = Vector3.Distance(from, target) / 11f;
            physics.Bodies.SetVelocity(thrown, ((target - from) / flight) + (Vector3.UnitY * 9.81f * flight / 2f));
            for (int tick = 0; tick < 6; tick++)
            {
                run.Ticks(1);
                most = Math.Max(most, Crossings(physics.Cloth.Points(towel), run.World.Get<Cloth>(towel)));
            }
        }

        run.Ticks(600);
        int after = Crossings(physics.Cloth.Points(towel), run.World.Get<Cloth>(towel));

        Assert.Equal(0, before);
        Assert.True(after == 0, $"The towel passes through itself in {after} places once the balls have settled, and {most} at most while they hit.");
    }

    /// <summary>
    /// How many of the sheet's edges pass through one of its triangles that doesn't share a point with the edge: where
    /// the cloth goes through itself.
    /// </summary>
    private static int Crossings(ReadOnlySpan<Vector3> points, Cloth cloth)
    {
        int across = (int)MathF.Round(cloth.Width * (1f + cloth.Gather) * cloth.CellsPerMetre) + 1;
        int down = points.Length / across;
        var edges = new List<(int A, int B)>();
        var triangles = new List<(int A, int B, int C)>();
        for (int r = 0; r < down; r++)
        {
            for (int c = 0; c < across; c++)
            {
                int i = (r * across) + c;
                if (c + 1 < across)
                {
                    edges.Add((i, i + 1));
                }

                if (r + 1 < down)
                {
                    edges.Add((i, i + across));
                }

                if (c + 1 < across && r + 1 < down)
                {
                    edges.Add((i + 1, i + across));
                    triangles.Add((i, i + across, i + 1));
                    triangles.Add((i + 1, i + across, i + across + 1));
                }
            }
        }

        int crossings = 0;
        foreach (var (a, b, c) in triangles)
        {
            var low = Vector3.Min(points[a], Vector3.Min(points[b], points[c]));
            var high = Vector3.Max(points[a], Vector3.Max(points[b], points[c]));
            foreach (var (p, q) in edges)
            {
                if (p == a || p == b || p == c || q == a || q == b || q == c)
                {
                    continue;
                }

                var edgeLow = Vector3.Min(points[p], points[q]);
                var edgeHigh = Vector3.Max(points[p], points[q]);
                if (edgeLow.X > high.X || edgeLow.Y > high.Y || edgeLow.Z > high.Z || edgeHigh.X < low.X || edgeHigh.Y < low.Y || edgeHigh.Z < low.Z)
                {
                    continue;
                }

                if (Pierces(points[p], points[q], points[a], points[b], points[c]))
                {
                    crossings++;
                }
            }
        }

        return crossings;
    }

    /// <summary>Whether the segment from <paramref name="p"/> to <paramref name="q"/> passes through triangle a, b, c.</summary>
    private static bool Pierces(Vector3 p, Vector3 q, Vector3 a, Vector3 b, Vector3 c)
    {
        var normal = Vector3.Cross(b - a, c - a);
        float fromP = Vector3.Dot(p - a, normal);
        float fromQ = Vector3.Dot(q - a, normal);
        if ((fromP > 0f) == (fromQ > 0f) || fromP == fromQ)
        {
            return false;
        }

        var hit = p + ((q - p) * (fromP / (fromP - fromQ)));
        float ab = Vector3.Dot(Vector3.Cross(b - a, hit - a), normal);
        float bc = Vector3.Dot(Vector3.Cross(c - b, hit - b), normal);
        float ca = Vector3.Dot(Vector3.Cross(a - c, hit - c), normal);
        return ab > 0f && bc > 0f && ca > 0f;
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
        var banner = Only(run, Banner(run));
        run.Input.Press(Key.C);
        run.Ticks(600);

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
