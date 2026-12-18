using System.Numerics;
using System.Runtime.InteropServices;
using Rendition;
using Rendition.Passes;

namespace Super.Tests;

public class ParticleTests
{
    /// <summary>One particle that lives ten seconds exactly, so its sums can be worked by hand.</summary>
    private static readonly ParticleEmitter Single = new(count: 1, lifetime: 10f, lifetimeSpread: 0f);

    private static Particle[] Draw(ParticleEffect effect, float age, int key = 7, Matrix4x4? transform = null)
    {
        var view = new View();
        view.Begin(0f);
        view.Effects.Particles(key, effect, transform ?? Matrix4x4.Identity, age);
        return view.Effects.DrawnParticles.ToArray();
    }

    private static Particle[] DrawLine(ParticleEffect effect, Vector3 from, Vector3 to, float age, int key = 3)
    {
        var view = new View();
        view.Begin(0f);
        view.Effects.Particles(key, effect, from, to, age);
        return view.Effects.DrawnParticles.ToArray();
    }

    private static void Near(Vector3 expected, Vector3 actual, float tolerance = 1e-4f) =>
        Assert.True(Vector3.Distance(expected, actual) < tolerance, $"Expected {expected} but got {actual}.");

    private static Vector3 Rgb(Particle particle) => new(particle.Color.X, particle.Color.Y, particle.Color.Z);

    [Fact]
    public void A_flipbook_frame_and_velocity_stretch_depend_only_on_age()
    {
        var effect = Single.Velocity(new Vector3(2f, 0f, 0f)).Sprite(new ParticleSprite(new TextureRef(3))
        {
            Flipbook = new ParticleFlipbook(2, 2),
            StretchSeconds = 0.5f,
            Unlit = true,
            Additive = true,
        });

        var third = Assert.Single(Draw(effect, 6f));
        var first = Assert.Single(Draw(effect, 1f));
        Assert.Equal(new Vector4(0f, 0.5f, 0.5f, 0.5f), third.SpriteUv);
        Assert.Equal(new Vector4(0f, 0f, 0.5f, 0.5f), first.SpriteUv);
        Assert.Equal(third.SpriteUv, Assert.Single(Draw(effect, 6f)).SpriteUv);
        Near(Vector3.UnitX, third.Stretch);
        Assert.Equal(4, third.SpriteIndex);
        Assert.Equal(3, third.SpriteFlags);
    }

    [Fact]
    public void A_start_angle_turns_every_particle_the_same_way()
    {
        var sprite = new ParticleSprite(new TextureRef(3));
        var scattered = new ParticleEmitter(8, 1f, lifetimeSpread: 0f).Sprite(sprite);

        var angles = Draw(scattered, 0.5f).Select(particle => particle.Rotation).Distinct().Count();
        Assert.True(angles > 1, "Without a start angle each particle has its own.");

        var upright = Draw(scattered.Sprite(sprite with { StartAngle = 0f }), 0.5f);
        Assert.Equal(8, upright.Length);
        Assert.All(upright, particle => Assert.Equal(0f, particle.Rotation));

        var turned = Draw(scattered.Sprite(sprite with { StartAngle = 0.75f }), 0.5f);
        Assert.Equal(8, turned.Length);
        Assert.All(turned, particle => Assert.Equal(0.75f, particle.Rotation));
    }

    [Fact]
    public void A_spin_still_turns_a_sprite_with_a_start_angle()
    {
        var emitter = new ParticleEmitter(8, 1f, lifetimeSpread: 0f)
            .Spin(2f)
            .Sprite(new ParticleSprite(new TextureRef(3)) { StartAngle = 0f });

        Assert.All(Draw(emitter, 0f), particle => Assert.Equal(0f, particle.Rotation));
        Assert.Contains(Draw(emitter, 0.5f), particle => particle.Rotation != 0f);
    }

    [Fact]
    public void A_start_angle_must_be_finite()
    {
        var sprite = new ParticleSprite(new TextureRef(3)) { StartAngle = float.NaN };

        var thrown = Assert.Throws<ArgumentOutOfRangeException>(() => Single.Sprite(sprite));
        Assert.StartsWith("The start angle must be finite.", thrown.Message);
    }

    [Theory]
    [InlineData(0, 2, 0f)]
    [InlineData(2, 0, 0f)]
    [InlineData(-1, 2, 0f)]
    [InlineData(65536, 65536, 0f)]
    [InlineData(2, 2, -1f)]
    [InlineData(2, 2, float.NaN)]
    [InlineData(2, 2, float.PositiveInfinity)]
    public void A_flipbook_without_cells_or_a_usable_rate_is_refused(int columns, int rows, float framesPerSecond)
    {
        var sprite = new ParticleSprite(new TextureRef(3)) { Flipbook = new ParticleFlipbook(columns, rows, framesPerSecond) };

        var thrown = Assert.Throws<ArgumentOutOfRangeException>(() => Single.Sprite(sprite));
        Assert.StartsWith("The flipbook must have positive dimensions and a finite rate.", thrown.Message);
    }

    [Fact]
    public void A_flipbook_that_picks_one_gives_each_particle_a_frame_for_life()
    {
        var emitter = new ParticleEmitter(64, 10f, lifetimeSpread: 0f).Sprite(new ParticleSprite(new TextureRef(3))
        {
            Flipbook = new ParticleFlipbook(3, 1) { PickOne = true },
        });

        var young = Draw(emitter, 1f);
        var old = Draw(emitter, 9f);

        Assert.Equal(64, young.Length);
        Assert.Equal(young.Select(particle => particle.SpriteUv), old.Select(particle => particle.SpriteUv));
        Assert.Equal(
            [new Vector4(0f, 0f, 1f / 3f, 1f), new Vector4(1f / 3f, 0f, 1f / 3f, 1f), new Vector4(2f / 3f, 0f, 1f / 3f, 1f)],
            young.Select(particle => particle.SpriteUv).Distinct().OrderBy(uv => uv.X));
    }

    [Fact]
    public void Opacity_over_the_life_blends_between_its_points_and_holds_past_them()
    {
        // Clear at birth, solid at a tenth, solid to four tenths, clear from six tenths on.
        var emitter = Single.OpacityOver((0f, 0f), (0.1f, 1f), (0.4f, 1f), (0.6f, 0f));

        Assert.Equal(0.5f, Assert.Single(Draw(emitter, 0.5f)).Color.W, 4);
        Assert.Equal(1f, Assert.Single(Draw(emitter, 2.5f)).Color.W, 4);
        Assert.Equal(0.25f, Assert.Single(Draw(emitter, 5.5f)).Color.W, 4);
        Assert.Equal(0f, Assert.Single(Draw(emitter, 8f)).Color.W, 4);

        // Before the first point and after the last, the nearest one's value holds.
        var held = Single.OpacityOver((0.2f, 1f), (0.5f, 0.25f));
        Assert.Equal(1f, Assert.Single(Draw(held, 1f)).Color.W, 4);
        Assert.Equal(0.25f, Assert.Single(Draw(held, 9f)).Color.W, 4);
    }

    [Fact]
    public void Opacity_over_the_life_multiplies_with_the_other_opacities()
    {
        var emitter = Single.Opacity(0.5f).OpacityOver((0f, 0.5f), (1f, 0.5f));

        Assert.Equal(0.25f, Assert.Single(Draw(emitter, 3f)).Color.W, 4);
    }

    [Fact]
    public void Opacity_over_the_life_refuses_points_out_of_order_or_range()
    {
        var empty = Assert.Throws<ArgumentException>(() => Single.OpacityOver());
        Assert.StartsWith("Opacity over the life needs at least one point.", empty.Message);

        var backwards = Assert.Throws<ArgumentOutOfRangeException>(() => Single.OpacityOver((0.5f, 1f), (0.25f, 0f)));
        Assert.StartsWith("An opacity's points must go up from 0 to 1.", backwards.Message);

        var late = Assert.Throws<ArgumentOutOfRangeException>(() => Single.OpacityOver((1.5f, 1f)));
        Assert.StartsWith("An opacity's points must go up from 0 to 1.", late.Message);

        Assert.Throws<ArgumentOutOfRangeException>(() => Single.OpacityOver((0f, 1.5f)));
    }

    [Fact]
    public void A_speed_spread_makes_each_particle_a_little_faster_or_slower()
    {
        var steady = new ParticleEmitter(32, 10f, lifetimeSpread: 0f).Velocity(new Vector3(2f, 0f, 0f));
        var uneven = new ParticleEmitter(32, 10f, lifetimeSpread: 0f).Velocity(new Vector3(2f, 0f, 0f), spread: 0.25f);

        // After a second every steady particle has gone 2 m; the uneven ones 1.5 to 2.5 m.
        Assert.All(Draw(steady, 1f), particle => Near(new Vector3(2f, 0f, 0f), particle.Position));
        var travelled = Draw(uneven, 1f).Select(particle => particle.Position.X).ToArray();
        Assert.All(travelled, x => Assert.InRange(x, 1.5f, 2.5f));
        Assert.True(travelled.Max() - travelled.Min() > 0.5f, "The speeds should be spread over the range.");
    }

    [Fact]
    public void A_gravity_spread_makes_each_particle_fall_a_little_more_or_less()
    {
        var steady = new ParticleEmitter(32, 10f, lifetimeSpread: 0f).Gravity(2f);
        var uneven = new ParticleEmitter(32, 10f, lifetimeSpread: 0f).Gravity(2f, spread: 0.5f);

        // After two seconds a pull of 2 has dropped a particle 4 m; half as much again either way is 2 to 6 m.
        Assert.All(Draw(steady, 2f), particle => Near(new Vector3(0f, -4f, 0f), particle.Position));
        var fallen = Draw(uneven, 2f).Select(particle => -particle.Position.Y).ToArray();
        Assert.All(fallen, y => Assert.InRange(y, 2f, 6f));
        Assert.True(fallen.Max() - fallen.Min() > 1f, "The pulls should be spread over the range.");
    }

    [Fact]
    public void A_count_range_gives_each_key_its_own_number_of_particles()
    {
        var emitter = new ParticleEmitter(1, 10f, lifetimeSpread: 0f).WithCount(3, 6);

        var counts = Enumerable.Range(0, 64).Select(key => Draw(emitter, 1f, key).Length).ToArray();

        Assert.Equal(6, emitter.Count);
        Assert.Equal([3, 4, 5, 6], counts.Distinct().Order());
        Assert.Equal(counts[5], Draw(emitter, 4f, key: 5).Length);
        Assert.All(Enumerable.Range(0, 16), key => Assert.Equal(4, Draw(emitter.WithCount(4), 1f, key).Length));
    }

    [Fact]
    public void A_count_range_must_go_up_from_at_least_one()
    {
        var none = Assert.Throws<ArgumentOutOfRangeException>(() => Single.WithCount(0, 4));
        Assert.StartsWith("The fewest particles must be from 1 to the most, 4.", none.Message);
        Assert.Throws<ArgumentOutOfRangeException>(() => Single.WithCount(5, 4));
        Assert.Throws<ArgumentOutOfRangeException>(() => Single.WithCount(1, Particle.MaxSimulated + 1));
    }

    [Fact]
    public void A_particle_bounces_off_the_floor_and_loses_speed_along_it()
    {
        // Thrown sideways at 1 m/s from 1 m up with a pull of 2: it lands after a second, a metre along,
        // falling at 2 m/s. Half of that turns back up and a quarter of the sideways speed is lost, so
        // half a second later it is 1 * 0.5 - 0.5 * 2 * 0.25 = 0.25 m up and 1 + 0.75 * 0.5 = 1.375 m along.
        var emitter = Single.Velocity(new Vector3(1f, 0f, 0f)).Gravity(2f).Bounce(floor: -1f, bounce: 0.5f, friction: 0.25f);

        Near(new Vector3(0.5f, -0.25f, 0f), Assert.Single(Draw(emitter, 0.5f)).Position, 1e-3f);
        Near(new Vector3(1f, -1f, 0f), Assert.Single(Draw(emitter, 1f)).Position, 1e-3f);
        Near(new Vector3(1.375f, -0.75f, 0f), Assert.Single(Draw(emitter, 1.5f)).Position, 1e-3f);
    }

    [Fact]
    public void A_bouncing_particle_never_goes_under_the_floor_and_comes_to_rest_on_it()
    {
        var emitter = Single.Velocity(new Vector3(1f, 3f, 0f)).Drag(0.5f).Gravity(9.8f).Bounce(floor: -0.5f, bounce: 0.6f, friction: 0.5f);

        for (float age = 0f; age < 10f; age += 0.05f)
        {
            Assert.True(Assert.Single(Draw(emitter, age)).Position.Y >= -0.5f - 1e-4f, $"Under the floor at {age} s.");
        }

        var late = Assert.Single(Draw(emitter, 9f)).Position;
        Assert.Equal(-0.5f, late.Y, 3);
        Near(late, Assert.Single(Draw(emitter, 9.9f)).Position, 1e-3f);
    }

    [Fact]
    public void A_particle_born_under_the_floor_starts_on_it_and_still_flies()
    {
        // Half the sphere is under the floor. Thrown outward, those particles slide away along it.
        var emitter = new ParticleEmitter(64, 10f, lifetimeSpread: 0f).FromSphere(0.5f).Outward(1f).Gravity(9.8f).Bounce(floor: 0f, bounce: 0.5f, friction: 0f);

        var born = Draw(emitter, 0f);
        var early = Draw(emitter, 0.1f);
        var later = Draw(emitter, 0.3f);

        Assert.All(born, particle => Assert.True(particle.Position.Y >= 0f, $"Born under the floor at {particle.Position}."));
        Assert.All(Enumerable.Range(0, 64), i => Assert.NotEqual(early[i].Position, later[i].Position));

        // Half a metre under the floor and thrown up at 1 m/s under a pull of 2, one flies from the
        // floor itself: after half a second it is 0.5 - 0.25 = 0.25 m above it, where from its own
        // start it would still be under.
        var buried = new ParticleEffect().Add(Single.Velocity(new Vector3(1f, 1f, 0f)).Gravity(2f).Bounce(), offset: new Vector3(0f, -0.5f, 0f));
        Near(new Vector3(0.5f, 0.25f, 0f), Assert.Single(Draw(buried, 0.5f)).Position, 1e-3f);
    }

    [Fact]
    public void A_particle_that_leaves_the_floor_too_slowly_lies_still()
    {
        // Dropped a metre under a pull of 2, it lands after a second at 2 m/s. Keeping 2% of that
        // leaves 4 cm a second, under the 5 cm it takes to bounce; keeping 3% leaves 6 cm, so
        // 0.03 s later it is at the top of a hop of 0.9 mm.
        var rests = Single.Gravity(2f).Bounce(floor: -1f, bounce: 0.02f);
        var hops = Single.Gravity(2f).Bounce(floor: -1f, bounce: 0.03f);

        Assert.Equal(-1f, Assert.Single(Draw(rests, 1.03f)).Position.Y);
        Assert.InRange(Assert.Single(Draw(hops, 1.03f)).Position.Y, -0.9995f, -0.9988f);
    }

    [Fact]
    public void A_motion_cannot_move_a_particle_under_the_floor()
    {
        var emitter = new ParticleEmitter(16, 10f, lifetimeSpread: 0f).Gravity(2f).Bounce(floor: -1f, bounce: 0f).Wobble(0.5f, 1f);

        for (float age = 1.5f; age < 9f; age += 0.25f)
        {
            Assert.All(Draw(emitter, age), particle => Assert.True(particle.Position.Y >= -1f, $"Under the floor at {age} s."));
        }
    }

    [Fact]
    public void A_floor_in_an_effect_is_measured_from_where_the_effect_is_drawn()
    {
        var effect = new ParticleEffect().Add(Single.Gravity(2f).Bounce(floor: -1f, bounce: 0f), offset: new Vector3(0f, 4f, 0f));

        var landed = Assert.Single(Draw(effect, 9f, transform: Matrix4x4.CreateTranslation(0f, 10f, 0f))).Position;

        Assert.Equal(9f, landed.Y, 3);
    }

    [Fact]
    public void A_particle_with_no_bounce_left_slides_to_a_stop()
    {
        // It lands after a second, a metre along, and keeps 0.75 m/s. A quarter of the pull of 2 slows
        // it by 0.5 m/s each second: 0.75 - 0.25 = 0.5 m after one, and it stops after 1.5 s, 0.5625 m on.
        var emitter = Single.Velocity(new Vector3(1f, 0f, 0f)).Gravity(2f).Bounce(floor: -1f, bounce: 0f, friction: 0.25f);

        Near(new Vector3(1.5f, -1f, 0f), Assert.Single(Draw(emitter, 2f)).Position, 1e-3f);
        Near(new Vector3(1.5625f, -1f, 0f), Assert.Single(Draw(emitter, 2.5f)).Position, 1e-3f);
        Near(new Vector3(1.5625f, -1f, 0f), Assert.Single(Draw(emitter, 6f)).Position, 1e-3f);
    }

    [Fact]
    public void A_floor_without_friction_lets_a_particle_slide_on()
    {
        var emitter = Single.Velocity(new Vector3(1f, 0f, 0f)).Gravity(2f).Bounce(floor: -1f, bounce: 0f, friction: 0f);

        Near(new Vector3(4f, -1f, 0f), Assert.Single(Draw(emitter, 4f)).Position, 1e-3f);
    }

    [Fact]
    public void The_floor_follows_where_the_emitter_is_drawn()
    {
        var emitter = Single.Gravity(2f).Bounce(floor: -1f, bounce: 0f);

        var landed = Assert.Single(Draw(emitter, 5f, transform: Matrix4x4.CreateTranslation(3f, 7f, 0f))).Position;

        Near(new Vector3(3f, 6f, 0f), landed, 1e-3f);
    }

    [Fact]
    public void Particles_from_triangles_start_on_them_in_proportion_to_their_area()
    {
        // A small triangle on the ground by the origin, and one 100 times its area standing ten metres away.
        var emitter = new ParticleEmitter(400, 10f, lifetimeSpread: 0f).FromTriangles(
            new Vector3(0f, 0f, 0f), new Vector3(1f, 0f, 0f), new Vector3(0f, 0f, 1f),
            new Vector3(10f, 0f, 0f), new Vector3(20f, 0f, 0f), new Vector3(10f, 10f, 0f));

        var starts = Draw(emitter, 0f).Select(particle => particle.Position).ToArray();
        var small = starts.Where(p => p.X < 5f).ToArray();
        var large = starts.Where(p => p.X >= 5f).ToArray();

        Assert.Equal(400, starts.Length);
        Assert.All(small, p => Assert.True(p.Y == 0f && p.X >= 0f && p.Z >= 0f && p.X + p.Z <= 1f + 1e-4f, $"{p} is off the small triangle."));
        Assert.All(large, p => Assert.True(p.Z == 0f && p.X >= 10f && p.Y >= 0f && (p.X - 10f) + p.Y <= 10f + 1e-3f, $"{p} is off the large triangle."));
        Assert.InRange(small.Length, 1, 16);
        Assert.True(large.Max(p => p.Y) > 5f && large.Max(p => p.X) > 15f, "The large triangle should be covered.");
    }

    [Fact]
    public void Outward_speed_throws_particles_straight_off_their_triangle()
    {
        var emitter = new ParticleEmitter(16, 10f, lifetimeSpread: 0f)
            .FromTriangles(new Vector3(0f, 0f, 0f), new Vector3(0f, 0f, 1f), new Vector3(1f, 0f, 0f))
            .Outward(2f);

        // The corners go round clockwise seen from below, so the triangle faces up: 1 to 3 m after a second.
        Assert.All(Draw(emitter, 1f), particle => Assert.InRange(particle.Position.Y, 1f, 3f));
    }

    [Fact]
    public void Triangles_need_three_corners_each_and_some_area()
    {
        var two = Assert.Throws<ArgumentException>(() => Single.FromTriangles(Vector3.Zero, Vector3.UnitX));
        Assert.StartsWith("A mesh needs three corners for each triangle.", two.Message);
        Assert.Throws<ArgumentException>(() => Single.FromTriangles());

        var line = Assert.Throws<ArgumentException>(() => Single.FromTriangles(Vector3.Zero, Vector3.UnitX, Vector3.UnitX * 2f));
        Assert.StartsWith("A mesh's triangles need some area to start particles on.", line.Message);
    }

    [Fact]
    public void A_flat_sprite_turns_with_the_transform_it_is_drawn_with()
    {
        var plain = new ParticleSprite(new TextureRef(3));
        var flat = Single.Sprite(plain with { Flat = true });
        var tilt = Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.5f);
        var slope = Matrix4x4.CreateScale(3f, 0.5f, 2f) * Matrix4x4.CreateFromQuaternion(tilt) * Matrix4x4.CreateTranslation(1f, 2f, 3f);

        var level = Assert.Single(Draw(flat, 1f)).Facing;
        var tilted = Assert.Single(Draw(flat, 1f, transform: slope)).Facing;

        Assert.Equal(1f, MathF.Abs(Quaternion.Dot(Quaternion.Identity, level)), 4);
        Assert.Equal(1f, MathF.Abs(Quaternion.Dot(tilt, tilted)), 4);
        Assert.Equal(default, Assert.Single(Draw(Single.Sprite(plain), 1f, transform: slope)).Facing);
    }

    [Fact]
    public void A_sprite_that_lies_flat_is_sharp_or_drawn_on_top_or_over_glass_says_so_to_the_renderer()
    {
        static int Flags(ParticleSprite sprite) => Assert.Single(Draw(Single.Sprite(sprite), 1f)).SpriteFlags;
        var plain = new ParticleSprite(new TextureRef(3));

        Assert.Equal(0, Flags(plain));
        Assert.Equal(Particle.Flat, Flags(plain with { Flat = true }));
        Assert.Equal(Particle.Sharp, Flags(plain with { Sharp = true }));
        Assert.Equal(Particle.OnTop, Flags(plain with { OnTop = true }));
        Assert.Equal(Particle.Unlit | Particle.OnTop, Flags(plain with { Unlit = true, OnTop = true }));
        Assert.Equal(Particle.OverGlass, Flags(plain with { OverGlass = true }));
        Assert.Equal((4, 8, 16, 32), (Particle.Flat, Particle.Sharp, Particle.OnTop, Particle.OverGlass));
    }

    [Fact]
    public void Drag_slows_the_start_speed_while_gravity_pulls()
    {
        // With drag ln 2, speed halves every second. After one second the start speed has
        // carried it 0.5 / ln 2 = 0.72135 m, and gravity of 2 m/s² has moved it
        // 2 * (1 - 0.72135) / ln 2 = 0.80402 m.
        var emitter = Single.Velocity(new Vector3(1f, 0f, 0f)).Drag(MathF.Log(2f)).Gravity(new Vector3(0f, 2f, 0f));

        var particle = Assert.Single(Draw(emitter, 1f, transform: Matrix4x4.CreateTranslation(10f, 0f, 0f)));

        Near(new Vector3(10.72135f, 0.80402f, 0f), particle.Position);
    }

    [Fact]
    public void Without_drag_particles_fly_as_thrown()
    {
        // 2 m/s for 1.5 s is 3 m across; falling at 4 m/s² for 1.5 s drops it 4.5 m.
        var emitter = Single.Velocity(new Vector3(2f, 0f, 0f)).Gravity(new Vector3(0f, -4f, 0f));

        var particle = Assert.Single(Draw(emitter, 1.5f));

        Near(new Vector3(3f, -4.5f, 0f), particle.Position);
    }

    [Fact]
    public void Gravity_as_one_number_pulls_straight_down()
    {
        // Falling at 4 m/s² for 1.5 s drops it 4.5 m, and nothing moves it sideways.
        var particle = Assert.Single(Draw(Single.Gravity(4f), 1.5f));

        Near(new Vector3(0f, -4.5f, 0f), particle.Position);
    }

    [Fact]
    public void Speeds_and_forces_add_up()
    {
        // Two speeds of 1 m/s along x make 2 m/s; two pulls of 1 m/s² down make 2, so a
        // second later it is 2 m across and 1 m down.
        var emitter = Single
            .Velocity(new Vector3(1f, 0f, 0f)).Gravity(new Vector3(0f, -1f, 0f))
            .Velocity(new Vector3(1f, 0f, 0f)).Gravity(new Vector3(0f, -1f, 0f));

        var particle = Assert.Single(Draw(emitter, 1f));

        Near(new Vector3(2f, -1f, 0f), particle.Position);
    }

    [Fact]
    public void Wind_carries_particles_along_as_drag_catches_them()
    {
        // Still at first, in wind of 2 m/s with drag ln 2. Its speed closes half the gap to
        // the wind's each second, so it has gone 2 * (1 - 0.5 / ln 2) = 0.55730 m after one.
        var emitter = Single.Drag(MathF.Log(2f)).Wind(new Vector3(2f, 0f, 0f));

        var particle = Assert.Single(Draw(emitter, 1f));

        Near(new Vector3(0.55730f, 0f, 0f), particle.Position);
    }

    [Fact]
    public void A_transform_turns_the_speed_but_not_gravity()
    {
        // A quarter turn about z points the start speed straight up. Gravity of 1 m/s² along
        // world x still moves it 0.5 m along x in one second.
        var emitter = Single.Velocity(new Vector3(1f, 0f, 0f)).Gravity(new Vector3(1f, 0f, 0f));

        var particle = Assert.Single(Draw(emitter, 1f, transform: Matrix4x4.CreateRotationZ(MathF.PI / 2f)));

        Near(new Vector3(0.5f, 1f, 0f), particle.Position);
    }

    [Fact]
    public void A_cone_with_no_spread_shoots_straight_along_its_direction()
    {
        // 2 m/s at 75% to 125%, so 1.5 to 2.5 m along x after one second, and nowhere else.
        var emitter = Single.Cone(new Vector3(3f, 0f, 0f), angle: 0f, speed: 2f);

        var particle = Assert.Single(Draw(emitter, 1f));

        Assert.InRange(particle.Position.X, 1.5f, 2.5f);
        Assert.Equal(0f, particle.Position.Y, 4);
        Assert.Equal(0f, particle.Position.Z, 4);
    }

    [Fact]
    public void Swirl_turns_particles_round_the_upright_axis()
    {
        // Thrown 1 m along x, then a quarter turn about +y, which takes x to -z.
        var emitter = Single.Velocity(new Vector3(1f, 0f, 0f)).Swirl(0.25f);

        var particle = Assert.Single(Draw(emitter, 1f));

        Near(new Vector3(0f, 0f, -1f), particle.Position);
    }

    [Fact]
    public void Wobble_starts_where_the_shape_puts_a_particle_then_sways()
    {
        var emitter = Single.Wobble(1f, 1f);

        var born = Assert.Single(Draw(emitter, 0f));
        var later = Assert.Single(Draw(emitter, 0.3f));

        Near(Vector3.Zero, born.Position);
        Assert.True(later.Position.Length() > 0.01f, $"{later.Position} hasn't moved.");
    }

    [Fact]
    public void Wobble_on_some_axes_leaves_the_others_still()
    {
        var emitter = Single.Wobble(new Vector3(1f, 0f, 0.5f), 1f);

        var later = Assert.Single(Draw(emitter, 0.3f));

        Assert.Equal(0f, later.Position.Y);
        Assert.True(MathF.Abs(later.Position.X) > 0.001f && MathF.Abs(later.Position.Z) > 0.001f, $"{later.Position} hasn't swayed on x and z.");
    }

    [Fact]
    public void Wobble_cannot_be_negative_on_an_axis()
    {
        var error = Assert.Throws<ArgumentOutOfRangeException>(() => Single.Wobble(new Vector3(1f, -0.1f, 0f)));

        Assert.Contains("A wobble can't be negative on any axis.", error.Message);
    }

    [Fact]
    public void Size_grows_fast_at_first_then_slows()
    {
        // Halfway through its life a particle has done seven eighths of its growth under a
        // cubic ease out: 1 + 0.875 * 2.
        var emitter = Single.WithLifetime(2f, spread: 0f).Size(1f, 3f, spread: 0f);

        var particle = Assert.Single(Draw(emitter, 1f));

        Assert.Equal(2.75f, particle.Size, 4);
    }

    [Fact]
    public void Linear_size_grows_evenly()
    {
        var emitter = Single.WithLifetime(2f, spread: 0f).Size(1f, 3f, Easing.Linear, spread: 0f);

        var particle = Assert.Single(Draw(emitter, 1f));

        Assert.Equal(2f, particle.Size, 4);
    }

    [Fact]
    public void Color_blends_from_start_to_end_over_the_life()
    {
        var emitter = Single.WithLifetime(2f, spread: 0f).Color(new Vector3(0.8f, 0.4f, 0f), new Vector3(0.2f, 0.4f, 1f));

        var particle = Assert.Single(Draw(emitter, 0.5f));

        Near(new Vector3(0.65f, 0.4f, 0.25f), Rgb(particle));
    }

    [Fact]
    public void A_gradient_blends_between_the_stops_either_side()
    {
        // Three quarters through the life is halfway from the stop at 0.5 to the one at 1.
        var emitter = Single.WithLifetime(4f, spread: 0f).Gradient(
            (0f, new Vector3(1f, 0f, 0f)),
            (0.5f, new Vector3(0f, 1f, 0f)),
            (1f, new Vector3(0f, 0f, 1f)));

        var particle = Assert.Single(Draw(emitter, 3f));

        Near(new Vector3(0f, 0.5f, 0.5f), Rgb(particle));
    }

    [Fact]
    public void Particles_between_two_gradients_each_take_their_own_blend()
    {
        // Red to green against blue all the way: every particle's colour lies on the line between the two at its age.
        var emitter = new ParticleEmitter(count: 64, lifetime: 4f, lifetimeSpread: 0f).GradientBetween(
            [(0f, new Vector3(1f, 0f, 0f)), (1f, new Vector3(0f, 1f, 0f))],
            [(0f, new Vector3(0f, 0f, 1f))]);

        var particles = Draw(emitter, 2f);

        foreach (var particle in particles)
        {
            var rgb = Rgb(particle);
            float blend = rgb.Z;
            Near(new Vector3(0.5f, 0.5f, 0f) * (1f - blend) + new Vector3(0f, 0f, 1f) * blend, rgb);
        }

        Assert.True(particles.Select(particle => particle.Color.Z).Distinct().Count() > 32);
    }

    [Fact]
    public void A_particle_keeps_its_blend_of_two_gradients_all_its_life()
    {
        var emitter = Single.WithLifetime(4f, spread: 0f).GradientBetween(
            [(0f, new Vector3(1f, 0f, 0f))],
            [(0f, new Vector3(0f, 0f, 1f))]);

        float early = Assert.Single(Draw(emitter, 0.5f)).Color.Z;
        float late = Assert.Single(Draw(emitter, 3.5f)).Color.Z;

        Assert.Equal(early, late, 5);
    }

    [Fact]
    public void Looks_multiply()
    {
        var emitter = Single.Opacity(0.5f).Opacity(0.5f).Color(new Vector3(0.5f)).Color(new Vector3(0.5f, 1f, 1f));

        var particle = Assert.Single(Draw(emitter, 1f));

        Assert.Equal(0.25f, particle.Color.W, 5);
        Near(new Vector3(0.25f, 0.5f, 0.5f), Rgb(particle));
    }

    [Fact]
    public void A_bare_emitter_draws_white_solid_particles_a_metre_wide()
    {
        var particle = Assert.Single(Draw(Single, 1f));

        Assert.Equal(new Vector4(1f), particle.Color);
        Assert.Equal(1f, particle.Size);
    }

    [Theory]
    [InlineData(0.2f, 0.4f)]  // a tenth of its life: halfway through fading in
    [InlineData(1.0f, 0.8f)]  // halfway: fully there, before it fades
    [InlineData(1.6f, 0.4f)]  // four fifths: halfway through the last 40% fading out
    public void Opacity_fades_in_and_out(float age, float opacity)
    {
        var emitter = Single.WithLifetime(2f, spread: 0f).Opacity(0.8f).Fade(0.2f, 0.4f);

        var particle = Assert.Single(Draw(emitter, age));

        Assert.Equal(opacity, particle.Color.W, 4);
    }

    [Theory]
    [InlineData(-0.01f)]
    [InlineData(1.3f)]
    [InlineData(5f)]
    public void Nothing_is_drawn_before_the_start_or_after_the_last_particle_dies(float age)
    {
        var emitter = new ParticleEmitter(count: 24, lifetime: 1f, lifetimeSpread: 0.3f);

        Assert.Equal(1.3f, emitter.Duration, 5);
        Assert.Empty(Draw(emitter, age));
    }

    [Fact]
    public void Every_particle_is_alive_until_the_shortest_life_ends()
    {
        var emitter = new ParticleEmitter(count: 30, lifetime: 1f, lifetimeSpread: 0.3f);

        Assert.Equal(30, Draw(emitter, 0f).Length);
        Assert.Equal(30, Draw(emitter, 0.69f).Length);
    }

    [Fact]
    public void Lifetimes_differ_so_a_burst_thins_out_instead_of_vanishing_at_once()
    {
        var emitter = new ParticleEmitter(count: 30, lifetime: 1f, lifetimeSpread: 0.3f);

        int left = Draw(emitter, 1f).Length;

        Assert.InRange(left, 1, 29);
    }

    [Fact]
    public void Births_spread_evenly_over_the_time_given()
    {
        // Ten births over one second: the nth is born in its own tenth of the second, so
        // exactly five have been born by half a second.
        var emitter = new ParticleEmitter(count: 10, lifetime: 10f).Over(1f);

        Assert.Equal(5, Draw(emitter, 0.5f).Length);
        // The last birth at 1 s, then up to 130% of a ten second life.
        Assert.Equal(14f, emitter.Duration, 5);
    }

    [Theory]
    [InlineData(0.5f, 2)]  // the first pulse
    [InlineData(1.5f, 4)]  // and the second, a second later
    [InlineData(2.5f, 6)]  // and the third
    public void Pulses_share_the_particles_between_bursts(float age, int alive)
    {
        var emitter = new ParticleEmitter(count: 6, lifetime: 10f, lifetimeSpread: 0f).Pulses(3, every: 1f);

        Assert.Equal(alive, Draw(emitter, age).Length);
        Assert.Equal(12f, emitter.Duration, 5);
    }

    [Fact]
    public void Setting_the_timing_or_shape_again_replaces_it()
    {
        // Over, then Burst: all ten are born at once. A line, then a point: all at the middle.
        var emitter = new ParticleEmitter(count: 10, lifetime: 10f).Over(5f).Burst().FromLine(4f).FromPoint();

        var particles = Draw(emitter, 0f);

        Assert.Equal(10, particles.Length);
        Assert.All(particles, p => Near(Vector3.Zero, p.Position));
    }

    [Fact]
    public void Adding_a_node_leaves_the_emitter_it_came_from_alone()
    {
        var faded = Single.Opacity(0.5f);

        Assert.Equal(1f, Assert.Single(Draw(Single, 1f)).Color.W);
        Assert.Equal(0.5f, Assert.Single(Draw(faded, 1f)).Color.W);
    }

    [Fact]
    public void The_same_key_and_age_always_give_the_same_particles()
    {
        var emitter = new ParticleEmitter(count: 24, lifetime: 1.5f).FromDisc(1f).Scatter(1f).Outward(1f);

        var first = Draw(emitter, 0.4f);
        var second = Draw(emitter, 0.4f);

        Assert.Equal(first, second);
    }

    [Fact]
    public void Different_keys_and_seeds_give_different_patterns()
    {
        var emitter = new ParticleEmitter(count: 24, lifetime: 1.5f).FromDisc(1f).Scatter(1f).Outward(1f);

        var one = Draw(emitter, 0.4f, key: 1);
        var two = Draw(emitter, 0.4f, key: 2);
        var reseeded = Draw(emitter.Seed(5), 0.4f, key: 1);

        Assert.NotEqual(one[0].Position, two[0].Position);
        Assert.NotEqual(one[0].Position, reseeded[0].Position);
    }

    [Fact]
    public void The_same_emitter_twice_in_an_effect_makes_two_patterns()
    {
        var emitter = new ParticleEmitter(count: 1, lifetime: 1.5f).Scatter(1f);
        var effect = new ParticleEffect().Add(emitter).Add(emitter);

        var particles = Draw(effect, 0.4f);

        Assert.Equal(2, particles.Length);
        Assert.NotEqual(particles[0].Position, particles[1].Position);
    }

    [Fact]
    public void An_effect_starts_each_emitter_after_its_delay()
    {
        // Thrown at 1 m/s a second late, so at 1.5 s it has flown half a metre.
        var effect = new ParticleEffect().Add(Single.Velocity(Vector3.UnitX), delay: 1f);

        Assert.Empty(Draw(effect, 0.5f));
        Near(new Vector3(0.5f, 0f, 0f), Assert.Single(Draw(effect, 1.5f)).Position);
        Assert.Equal(11f, effect.Duration, 5);
    }

    [Fact]
    public void An_offset_on_a_line_stretches_along_it_so_minus_a_half_is_the_start()
    {
        // From (1, 0, 0) to (5, 0, 0): -0.5 along is the start, and up stays a metre up.
        var effect = new ParticleEffect().Add(Single, offset: new Vector3(-0.5f, 1f, 0f));

        var particle = Assert.Single(DrawLine(effect, new Vector3(1f, 0f, 0f), new Vector3(5f, 0f, 0f), 0f));

        Near(new Vector3(1f, 1f, 0f), particle.Position);
    }

    [Fact]
    public void A_line_from_and_to_covers_the_span_and_keeps_speeds_their_size()
    {
        // From the origin to (3, 0, 4) is 5 m. A start speed of 1 m/s along the line moves
        // each particle 1 m along it in a second, not 5 m.
        var emitter = new ParticleEmitter(count: 40, lifetime: 10f).FromLine().Velocity(Vector3.UnitX);
        var to = new Vector3(3f, 0f, 4f);
        var direction = to / 5f;

        var born = DrawLine(emitter, Vector3.Zero, to, 0f);
        var later = DrawLine(emitter, Vector3.Zero, to, 1f);

        var along = born.Select(p => Vector3.Dot(p.Position, direction)).ToArray();
        foreach (var particle in born)
        {
            float distanceOff = (particle.Position - direction * Vector3.Dot(particle.Position, direction)).Length();
            Assert.True(distanceOff < 1e-4f, $"{particle.Position} is off the line.");
        }

        Assert.InRange(along.Min(), 0f, 1f);
        Assert.InRange(along.Max(), 4f, 5f);
        Assert.Equal(born.Length, later.Length);
        for (int i = 0; i < born.Length; i++)
        {
            Near(born[i].Position + direction, later[i].Position);
        }
    }

    [Fact]
    public void An_emitter_drawn_on_its_own_becomes_one_effect_every_time()
    {
        ParticleEffect first = Single;
        ParticleEffect second = Single;

        Assert.Same(first, second);
    }

    [Fact]
    public void ToString_lists_the_nodes_in_order()
    {
        var emitter = new ParticleEmitter(count: 3, lifetime: 2f).Over(1f).FromLine().Drag(2f);

        Assert.Equal(
            "ParticleEmitter 3 x 2 s: Over { Duration = 1 } -> Line { Length = 1 } -> Drag { PerSecond = 2 }",
            emitter.ToString());
    }

    [Fact]
    public void Begin_forgets_the_last_frames_particles()
    {
        var view = new View();
        view.Begin(0f);
        view.Effects.Particles(1, Single, Vector3.Zero, 0.1f);
        Assert.NotEqual(0, view.Effects.DrawnParticles.Length);

        view.Begin(0f);

        Assert.Equal(0, view.Effects.DrawnParticles.Length);
    }

    [Fact]
    public void Too_few_particles_is_explained()
    {
        var error = Assert.Throws<ArgumentOutOfRangeException>(() => new ParticleEmitter(count: 0, lifetime: 1f));

        Assert.Equal("count", error.ParamName);
        Assert.Contains("An emitter needs 1 to 262144 particles.", error.Message);
    }

    [Fact]
    public void A_lifetime_of_zero_is_explained()
    {
        var error = Assert.Throws<ArgumentOutOfRangeException>(() => Single.WithLifetime(0f));

        Assert.Contains("A particle's lifetime must be more than zero seconds.", error.Message);
    }

    [Fact]
    public void Opacity_above_one_is_explained()
    {
        var error = Assert.Throws<ArgumentOutOfRangeException>(() => Single.Opacity(1.5f));

        Assert.Contains("opacity must be from 0 to 1.", error.Message);
    }

    [Fact]
    public void A_negative_size_is_explained()
    {
        var error = Assert.Throws<ArgumentOutOfRangeException>(() => Single.Size(1f, -1f));

        Assert.Contains("end can't be negative.", error.Message);
    }

    [Fact]
    public void A_negative_color_is_explained()
    {
        var error = Assert.Throws<ArgumentOutOfRangeException>(() => Single.Color(new Vector3(0.5f, -0.1f, 0.5f)));

        Assert.Contains("A color can't have a negative channel.", error.Message);
    }

    [Fact]
    public void A_negative_spawn_box_is_explained()
    {
        var error = Assert.Throws<ArgumentOutOfRangeException>(() => Single.FromBox(new Vector3(1f, -1f, 1f)));

        Assert.Contains("A spawn box can't be smaller than nothing.", error.Message);
    }

    [Fact]
    public void A_gradient_going_backwards_is_explained()
    {
        var error = Assert.Throws<ArgumentOutOfRangeException>(() => Single.Gradient((0.5f, Vector3.One), (0.2f, Vector3.One)));

        Assert.Contains("A gradient's points must go up from 0 to 1.", error.Message);
    }

    [Fact]
    public void An_empty_gradient_between_is_explained()
    {
        var error = Assert.Throws<ArgumentException>(() => Single.GradientBetween([(0f, Vector3.One)], []));

        Assert.Equal("second", error.ParamName);
    }

    [Fact]
    public void A_cone_with_no_direction_is_explained()
    {
        var error = Assert.Throws<ArgumentOutOfRangeException>(() => Single.Cone(Vector3.Zero, 0.3f, 1f));

        Assert.Contains("A cone needs a direction to point in.", error.Message);
    }

    [Fact]
    public void A_negative_delay_is_explained()
    {
        var error = Assert.Throws<ArgumentOutOfRangeException>(() => new ParticleEffect().Add(Single, delay: -1f));

        Assert.Contains("An emitter's delay can't be negative.", error.Message);
    }

    [Fact]
    public void Particles_are_sorted_furthest_from_the_camera_first()
    {
        // Looking down -z from the origin, z = -5 is furthest and z = -1 nearest.
        Particle At(float z) => new() { Position = new Vector3(0f, 0f, z) };
        Particle[] particles = [At(-1f), At(-5f), At(-3f)];
        var sorted = new Particle[3];

        ParticleOrder.SortBackToFront(particles, (Vector3.Zero, -Vector3.UnitZ), new float[3], new int[3], sorted);

        Assert.Equal([-5f, -3f, -1f], sorted.Select(p => p.Position.Z));
    }

    [Fact]
    public void Particles_over_glass_are_sorted_after_the_rest_furthest_first()
    {
        Particle At(float z, int flags = 0) => new() { Position = new Vector3(0f, 0f, z), SpriteFlags = flags };
        Particle[] particles = [At(-2f, Particle.OverGlass), At(-1f), At(-6f, Particle.OverGlass), At(-5f)];
        var sorted = new Particle[4];

        ParticleOrder.SortBackToFront(particles, (Vector3.Zero, -Vector3.UnitZ), new float[4], new int[4], sorted);

        Assert.Equal([-5f, -1f, -6f, -2f], sorted.Select(p => p.Position.Z));
    }

    [Fact]
    public void Particle_matches_the_vertex_layout_the_shader_reads()
    {
        Assert.Equal(100, Marshal.SizeOf<Particle>());
        Assert.Equal(84, (int)Marshal.OffsetOf<Particle>(nameof(Particle.Facing)));
        Assert.Equal(44, (int)Marshal.OffsetOf<Particle>(nameof(Particle.SpriteUv)));
        Assert.Equal(60, (int)Marshal.OffsetOf<Particle>(nameof(Particle.SpriteIndex)));
        Assert.Equal(64, (int)Marshal.OffsetOf<Particle>(nameof(Particle.SpriteFlags)));
        Assert.Equal(72, (int)Marshal.OffsetOf<Particle>(nameof(Particle.Stretch)));
        Assert.Equal(0, (int)Marshal.OffsetOf<Particle>(nameof(Particle.Position)));
        Assert.Equal(12, (int)Marshal.OffsetOf<Particle>(nameof(Particle.Size)));
        Assert.Equal(16, (int)Marshal.OffsetOf<Particle>(nameof(Particle.Color)));
        Assert.Equal(32, (int)Marshal.OffsetOf<Particle>(nameof(Particle.Rotation)));
        Assert.Equal(36, (int)Marshal.OffsetOf<Particle>(nameof(Particle.Variant)));
        Assert.Equal(40, (int)Marshal.OffsetOf<Particle>(nameof(Particle.Glow)));
    }

    [Fact]
    public void Glow_makes_particles_shine_and_without_it_they_dont()
    {
        var plain = new ParticleEmitter(count: 5, lifetime: 1f);

        Assert.All(Draw(plain, 0.5f), particle => Assert.Equal(0f, particle.Glow));
        Assert.All(Draw(plain.Glow(3f), 0.5f), particle => Assert.Equal(3f, particle.Glow));
        var error = Assert.Throws<ArgumentOutOfRangeException>(() => plain.Glow(-1f));
        Assert.Contains("strength", error.Message);
    }
}
