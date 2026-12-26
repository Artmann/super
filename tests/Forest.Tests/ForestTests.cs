using System.Numerics;
using Forest;
using Super;
using Super.Testing;

namespace Forest.Tests;

public sealed class ForestTests
{
    private const int TicksPerSecond = 30;

    private static HeadlessRun<ForestGame> Start(int seed = 1) =>
        HeadlessGame.Create<ForestGame>(seed);

    private static bool Hammering(PlayingSound sound) => sound.Clip == "sounds/hammering.wav";

    private static void RunUntil(HeadlessRun<ForestGame> run, bool building)
    {
        for (int i = 0; i < 1200 && run.Game.Builder.IsBuilding != building; i++)
        {
            run.Ticks(1);
        }

        Assert.Equal(building, run.Game.Builder.IsBuilding);
    }

    [Fact]
    public void ForestAmbienceAndMusicPlayFromTheStart()
    {
        using var run = Start();
        run.Ticks(1);

        var ambience = run.Sounds.Where(sound => sound.Channel == Channel.Ambience).Select(sound => sound.Clip).Order().ToList();
        Assert.Equal(["sounds/ambient/rain.wav", "sounds/ambient/wind.ogg"], ambience);
        var music = Assert.Single(run.Sounds, sound => sound.Channel == Channel.Music);
        Assert.Equal("music/clearing.ogg", music.Clip);
        Assert.True(music.Looping);
    }

    [Fact]
    public void L_wipes_the_dirt_off_the_lens_and_puts_it_back()
    {
        using var run = Start();
        run.Ticks(1);
        var graphics = run.Service<Graphics>();
        Assert.True(graphics.Picture.LensDirt);

        run.Input.Press(Key.L);
        run.Ticks(1);
        Assert.False(graphics.Picture.LensDirt);

        run.Input.Press(Key.L);
        run.Ticks(1);
        Assert.True(graphics.Picture.LensDirt);
    }

    [Fact]
    public void HammeringPlaysOnlyWhileBuilding()
    {
        using var run = Start();
        run.Ticks(2);
        Assert.True(run.Game.Builder.IsBuilding);
        var hammering = Assert.Single(run.Sounds, Hammering);
        Assert.Equal(Channel.Effects, hammering.Channel);

        RunUntil(run, building: false);
        run.Ticks(TicksPerSecond);
        Assert.DoesNotContain(run.Sounds, Hammering);

        RunUntil(run, building: true);
        run.Ticks(2);
        Assert.Contains(run.Sounds, Hammering);
    }

    [Fact]
    public void CameraOrbitPansTheHammering()
    {
        using var run = Start();
        run.Game.OrbitSpeed = 0;

        // The builder works 4 m to the side of the cabin, at +x, and the camera is 16 m out. A camera looking at the
        // cabin from +z has the builder on its right, about 4 m across in 16 m, so a pan of about 0.24.
        run.Game.Camera.Yaw = 0;
        run.Ticks(3);
        Assert.True(Assert.Single(run.Sounds, Hammering).Pan > 0.2f);

        // From -z the camera faces the other way, so the builder is on its left.
        run.Game.Camera.Yaw = MathF.PI;
        run.Ticks(3);
        Assert.True(Assert.Single(run.Sounds, Hammering).Pan < -0.2f);
    }

    [Fact]
    public void Turning_on_the_spot_brings_the_hammering_behind_and_back()
    {
        using var run = Start();
        run.Play(run.Game.Scripts["turn"]);
        run.Ticks(6);

        // How much of the way to the cabin is ahead: 1 straight ahead and -1 straight behind.
        float Ahead()
        {
            Camera camera = run.Game.Camera.Current;
            return Vector3.Dot(Vector3.Normalize(camera.Target - camera.Position), Vector3.Normalize(-camera.Position));
        }

        Assert.True(Ahead() > 0.9f, $"The camera starts {Ahead()} towards the cabin.");

        // Half a turn takes π / 0.2 = 15.7 s.
        run.Ticks((int)(15.7f * TicksPerSecond));
        Assert.True(Ahead() < -0.9f, $"The camera has turned to {Ahead()}.");
    }

    [Fact]
    public void The_circling_camera_passes_through_the_cave_that_echoes()
    {
        using var run = Start();
        run.Ticks(1);
        int zones = 0;
        foreach (var row in run.World.Query<ReverbZone, AmbienceZone, Transform>())
        {
            zones++;
            Assert.Equal(Reverb.Cave, row.First.Reverb);
            Assert.Equal(Cave.Size, row.Second.Size);
            Assert.Equal(Cave.Middle, row.Third.Position);
        }

        Assert.Equal(1, zones);

        // A turn takes 2π / 0.2 = 31.4 s, and the cave's 13 m of a circle 15.6 m round about 4 s of it.
        int inside = 0;
        for (int i = 0; i < 32 * TicksPerSecond; i++)
        {
            run.Ticks(1);
            Vector3 from = Vector3.Abs(run.Game.Camera.Current.Position - Cave.Middle) * 2f;
            inside += from.X < Cave.Size.X && from.Y < Cave.Size.Y && from.Z < Cave.Size.Z ? 1 : 0;
        }

        Assert.InRange(inside, 3.5 * TicksPerSecond, 5 * TicksPerSecond);
    }

    [Fact]
    public void The_river_is_heard_only_from_its_side_of_the_cabin()
    {
        static bool River(PlayingSound sound) => sound.Clip == "sounds/ambient/river.ogg";
        using var run = Start();
        run.Game.OrbitSpeed = 0;

        // From +x the camera is about 16 m from the river at x = -12, well beyond its 6 m fade.
        run.Game.Camera.Yaw = MathF.PI / 2f;
        run.Ticks(3 * TicksPerSecond);
        Assert.DoesNotContain(run.Sounds, River);

        // From -x it's 1.6 m past the river's far bank, so it hears about three quarters of the water.
        run.Game.Camera.Yaw = -MathF.PI / 2f;
        run.Ticks(3 * TicksPerSecond);
        Assert.Equal(Channel.Ambience, Assert.Single(run.Sounds, River).Channel);
    }

    // A [Fact]: the builder's timing is fixed, and the seed only moves the trees and the scattered sounds.
    [Fact]
    public void ForestKeepsItsAmbienceAndMusicAndHammersOnlyWhileBuildingForAMinute()
    {
        // A hammering sound fades out over 0.3 s after the builder stops, so it may linger this many ticks.
        const int FadeOutTicks = 12;
        using var run = Start();
        int sinceBuilding = 0;
        for (int tick = 0; tick < 1800; tick++)
        {
            run.Ticks(1);
            sinceBuilding = run.Game.Builder.IsBuilding ? 0 : sinceBuilding + 1;

            Assert.Contains(run.Sounds, sound => sound.Clip == "sounds/ambient/rain.wav" && sound.Channel == Channel.Ambience);
            Assert.Contains(run.Sounds, sound => sound.Clip == "sounds/ambient/wind.ogg" && sound.Channel == Channel.Ambience);
            Assert.Contains(run.Sounds, sound => sound.Clip == "music/clearing.ogg" && sound.Channel == Channel.Music);
            Assert.True(run.Sounds.Count(Hammering) <= 1, $"more than one hammering at tick {tick}");
            if (sinceBuilding > FadeOutTicks)
            {
                Assert.DoesNotContain(run.Sounds, Hammering);
            }
        }
    }
}
