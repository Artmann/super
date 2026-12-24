using System.Numerics;
using System.Runtime.InteropServices;
using Microsoft.Extensions.DependencyInjection;
using Super.Testing;
using AudioService = Super.Audio;

namespace Super.Tests;

/// <summary>
/// Reverb zones round the world's origin: a sphere of 5 m fading over 4 m. The camera stands along +X from it, and a
/// click of 0.1 s plays right at the camera. What's heard from 0.2 s after it on is echoes alone.
/// </summary>
public class ReverbZoneTests
{
    private const int Rate = 48_000;

    private static readonly Reverb Ringing = new() { Decay = 2, Damping = 0, Level = 1 };

    private sealed class Listening(World world, AudioService audio, Content content) : IGame
    {
        public World World => world;

        public AudioService Audio => audio;

        public Vector3 At { get; set; }

        public SoundRef Click { get; private set; }

        public void Load() => Click = content.Sounds.Sound("click.wav");

        public void Update(GameTime time)
        {
        }

        public void Draw(View view) => view.Camera(At, At - Vector3.UnitZ);
    }

    private static HeadlessRun<Listening> Start(Vector3 at)
    {
        var random = new Random(1);
        var samples = new float[Rate / 10];
        for (int i = 0; i < samples.Length; i++)
        {
            samples[i] = (float)random.NextDouble() - 0.5f;
        }

        var files = new MemoryContent().Add("click.wav", TestWav.Make(Rate, 1, samples, asFloat: true));
        var run = HeadlessGame.Create<Listening>(1, services => services.AddContentFiles(files));
        run.Game.At = at;
        return run;
    }

    private static void SpawnZone(HeadlessRun<Listening> run, Reverb reverb, float radius = 5, float fade = 4, int priority = 0, float amount = 1) =>
        run.Game.World.Spawn(new ReverbZone(reverb, amount), AmbienceZone.Sphere(radius, fade) with { Priority = priority });

    /// <summary>Settles for half a second, plays the click, and returns how loud the echoes are after it.</summary>
    private static double Echoes(HeadlessRun<Listening> run, Channel channel = Channel.Effects, float reverb = 1)
    {
        run.Ticks(15);
        var file = new MemoryStream();
        run.Game.Audio.Device.StartRecording(new AudioRecording(file));
        run.Game.Audio.Play(run.Game.Click, at: run.Game.At, channel: channel, reverb: reverb);
        run.Ticks(30);
        run.Game.Audio.Device.StopRecording();

        ReadOnlySpan<float> mix = MemoryMarshal.Cast<byte, float>(file.ToArray().AsSpan(44));
        Assert.Equal(Rate * 2, mix.Length);
        double sum = 0;
        ReadOnlySpan<float> tail = mix[(Rate * 2 * 3 / 10)..];
        foreach (float sample in tail)
        {
            sum += sample * sample;
        }

        return Math.Sqrt(sum / tail.Length);
    }

    private static double EchoesAt(float x, float amount = 1)
    {
        using var run = Start(new Vector3(x, 0, 0));
        SpawnZone(run, Ringing, amount: amount);
        return Echoes(run);
    }

    [Fact]
    public void Sounds_echo_in_the_zone_and_less_across_its_fade_and_not_beyond_it()
    {
        double inside = EchoesAt(3);

        Assert.True(inside > 0.01, $"The echoes are only {inside} loud.");

        // Half way through the fade, and a quarter from its far edge.
        Assert.Equal(0.5, EchoesAt(7) / inside, 1e-3);
        Assert.Equal(0.25, EchoesAt(8) / inside, 1e-3);
        Assert.Equal(0, EchoesAt(9.1f));
        Assert.Equal(0.5, EchoesAt(3, amount: 0.5f) / inside, 1e-3);
    }

    [Fact]
    public void Only_what_sounds_in_the_world_echoes()
    {
        double On(Channel channel, float reverb = 1)
        {
            using var run = Start(Vector3.Zero);
            SpawnZone(run, Ringing);
            return Echoes(run, channel, reverb);
        }

        Assert.True(On(Channel.Dialogue) > 0.01);
        Assert.Equal(0, On(Channel.Interface));
        Assert.Equal(0, On(Channel.Ambience));
        Assert.Equal(0, On(Channel.Music));
        Assert.Equal(0, On(Channel.Effects, reverb: 0));
    }

    [Fact]
    public void A_zone_of_a_higher_priority_quiets_the_one_under_it()
    {
        using var alone = Start(Vector3.Zero);
        SpawnZone(alone, Ringing with { Level = 0.1f });
        using var both = Start(Vector3.Zero);
        SpawnZone(both, Ringing, radius: 20);
        SpawnZone(both, Ringing with { Level = 0.1f }, priority: 1);

        Assert.Equal(Echoes(alone), Echoes(both), 1e-9);
    }

    [Fact]
    public void Two_zones_with_the_same_reverb_echo_as_one()
    {
        using var one = Start(Vector3.Zero);
        SpawnZone(one, Ringing);
        using var two = Start(Vector3.Zero);
        SpawnZone(two, Ringing);
        SpawnZone(two, Ringing with { });

        Assert.Equal(Echoes(one), Echoes(two));
    }

    [Fact]
    public void Zones_left_behind_make_room_for_more_than_four_reverbs()
    {
        using var run = Start(Vector3.Zero);
        for (int i = 0; i < 6; i++)
        {
            run.Game.World.Spawn(new ReverbZone(Ringing with { Decay = 1 + i }), AmbienceZone.Sphere(1, 0), Transform.At(new Vector3(i * 10, 0, 0)));
        }

        for (int i = 0; i < 6; i++)
        {
            run.Game.At = new Vector3(i * 10, 0, 0);
            Assert.True(Echoes(run) > 0.01, $"Zone {i} doesn't echo.");
        }
    }

    [Fact]
    public void A_removed_zone_stops_echoing()
    {
        using var run = Start(Vector3.Zero);
        Entity zone = run.Game.World.Spawn(new ReverbZone(Ringing));
        Assert.True(Echoes(run) > 0.01);

        run.Game.World.Destroy(zone);
        run.Ticks(300);

        Assert.Equal(0, Echoes(run));
    }

    [Fact]
    public void Standing_still_in_a_zone_sends_nothing_new()
    {
        using var run = Start(new Vector3(7, 0, 0));
        SpawnZone(run, Ringing);
        run.Ticks(5);
        long before = run.Game.Audio.Commands.Written;

        run.Ticks(10);

        // The listener and the world rate, each frame.
        Assert.Equal(20, run.Game.Audio.Commands.Written - before);
    }

    [Fact]
    public void A_bad_zone_throws_naming_the_entity()
    {
        using var run = Start(Vector3.Zero);
        Entity zone = run.Game.World.Spawn(new ReverbZone(Ringing, 2));
        var amount = Assert.Throws<ArgumentOutOfRangeException>(() => run.Frame(1f));
        run.Game.World.Add(zone, default(ReverbZone));
        var none = Assert.Throws<ArgumentException>(() => run.Frame(1f));

        Assert.StartsWith($"Entity {zone.Id}'s ReverbZone has Amount 2; it must be from 0 to 1.", amount.Message);
        Assert.StartsWith($"Entity {zone.Id}'s ReverbZone has no Reverb; give it one such as Reverb.Cave.", none.Message);
    }
}
