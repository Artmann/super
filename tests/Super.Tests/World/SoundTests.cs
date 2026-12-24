using System.Numerics;
using Microsoft.Extensions.DependencyInjection;
using Super.Testing;
using AudioService = Super.Audio;

namespace Super.Tests;

public class SoundTests
{
    public enum Screen { Menu, Forest, Cave }

    /// <summary>Looks from the origin down −Z, so −X is straight to the left and +X to the right.</summary>
    private sealed class Hearing(World world, AudioService audio, Content content, GameRandom random) : IGame
    {
        public World World => world;

        public GameRandom Random => random;

        public AudioService Audio => audio;

        public SoundRef Creak { get; private set; }

        public SoundRef Hum { get; private set; }

        public SoundRef Shot { get; private set; }

        public AmbienceRef Forest { get; private set; }

        public AmbienceRef Cave { get; private set; }

        /// <summary>What Update does, for a test that moves things during a tick.</summary>
        public Action? Step { get; set; }

        public void Load()
        {
            Creak = content.Sounds.Sound("creak.wav");
            Hum = content.Sounds.Sound("hum.wav");
            Shot = content.Sounds.Sound("shot.wav");
            Forest = content.Sounds.Ambience("forest.ambience.json");
            Cave = content.Sounds.Ambience("cave.ambience.json");
        }

        public void Update(GameTime time) => Step?.Invoke();

        public void Draw(View view) => view.Camera(Vector3.Zero, -Vector3.UnitZ);
    }

    /// <summary>A sound file of a steady tone, this long.</summary>
    internal static byte[] Wav(double seconds)
    {
        const int rate = 48_000;
        int frames = (int)(seconds * rate);
        using var stream = new MemoryStream();
        using var w = new BinaryWriter(stream);
        w.Write("RIFF"u8);
        w.Write(36 + frames * 2);
        w.Write("WAVEfmt "u8);
        w.Write(16);
        w.Write((short)1);
        w.Write((short)1);
        w.Write(rate);
        w.Write(rate * 2);
        w.Write((short)2);
        w.Write((short)16);
        w.Write("data"u8);
        w.Write(frames * 2);
        for (int i = 0; i < frames; i++)
        {
            w.Write((short)16384);
        }

        w.Flush();
        return stream.ToArray();
    }

    private static HeadlessRun<Hearing> Start()
    {
        var files = new MemoryContent()
            .Add("creak.wav", Wav(4))
            .Add("hum.wav", Wav(4))
            .Add("shot.wav", Wav(0.2))
            .Add("forest.ambience.json", System.Text.Encoding.UTF8.GetBytes("""{ "layers": [ { "file": "creak.wav" } ] }"""))
            .Add("cave.ambience.json", System.Text.Encoding.UTF8.GetBytes("""{ "layers": [ { "file": "hum.wav" } ] }"""));
        return HeadlessGame.Create<Hearing>(1, services => services.AddContentFiles(files));
    }

    private static Entity Make(HeadlessRun<Hearing> run, SoundRef clip, Vector3? at = null, float volume = 1)
    {
        World world = run.Game.World;
        Entity entity = world.Create();
        world.Add(entity, new Sound(clip, volume));
        if (at is Vector3 position)
        {
            world.Add(entity, Transform.At(position));
        }

        return entity;
    }

    private static PlayingSound Find(HeadlessRun<Hearing> run, string clip)
    {
        return Assert.Single(run.Sounds, sound => sound.Clip == clip);
    }

    [Fact]
    public void AddedSoundPlaysFromTheEntity()
    {
        using var run = Start();
        Make(run, run.Game.Creak, new Vector3(-10f, 0f, 0f));

        run.Ticks(1);

        PlayingSound creak = Find(run, "creak.wav");
        Assert.Equal(Channel.Effects, creak.Channel);
        Assert.True(creak.Looping);
        Assert.Equal(-1f, creak.Pan, 0.001f);
    }

    [Fact]
    public void SoundFollowsTheEntity()
    {
        using var run = Start();
        Entity entity = Make(run, run.Game.Creak, new Vector3(-10f, 0f, 0f));
        run.Ticks(2);

        run.Game.World.Add(entity, Transform.At(new Vector3(10f, 0f, 0f)));
        run.Ticks(1);

        Assert.Equal(1f, Find(run, "creak.wav").Pan, 0.001f);
    }

    [Fact]
    public void RemovedSoundFadesOut()
    {
        using var run = Start();
        Entity entity = Make(run, run.Game.Creak);
        run.Ticks(6);
        float before = Find(run, "creak.wav").Gain;

        run.Game.World.Remove<Sound>(entity);
        run.Ticks(2);
        Assert.True(Find(run, "creak.wav").Gain < before);

        // 0.3 s is 9 ticks at 30 a second.
        run.Ticks(9);
        Assert.Empty(run.Sounds);
    }

    [Fact]
    public void A_hidden_entity_is_not_heard()
    {
        using var run = Start();
        Entity parent = run.Game.World.Spawn(Transform.Identity);
        Entity entity = Make(run, run.Game.Creak, Vector3.Zero);
        run.Game.World.Add(entity, new Parent(parent));
        run.Ticks(6);

        run.Game.World.Add(parent, new Hidden());

        // Fades out over 0.3 s, as if the Sound were gone: 9 ticks at 30 a second, and a couple more.
        run.Ticks(11);
        Assert.Empty(run.Sounds);

        run.Game.World.Remove<Hidden>(parent);
        run.Ticks(1);
        Assert.Single(run.Sounds);
    }

    [Fact]
    public void DestroyedEntityStopsItsSound()
    {
        using var run = Start();
        Entity entity = Make(run, run.Game.Creak, new Vector3(3f, 0f, 0f));
        run.Ticks(3);

        run.Game.World.Destroy(entity);
        run.Ticks(12);

        Assert.Empty(run.Sounds);
    }

    [Fact]
    public void ReusedIdStartsAFreshSound()
    {
        using var run = Start();
        World world = run.Game.World;
        Entity old = Make(run, run.Game.Creak, new Vector3(-10f, 0f, 0f));
        run.Ticks(6);

        // Within one tick, so the next entity takes the id and the frame sees the same clip under the same id.
        world.Destroy(old);
        Entity fresh = Make(run, run.Game.Creak, new Vector3(10f, 0f, 0f));
        Assert.Equal(old.Id, fresh.Id);
        run.Ticks(1);

        Assert.Equal(2, run.Sounds.Count);
        Assert.Contains(run.Sounds, sound => sound.Pan < -0.99f);
        Assert.Contains(run.Sounds, sound => sound.Pan > 0.99f);
        run.Ticks(12);
        PlayingSound only = Assert.Single(run.Sounds);
        Assert.Equal(1f, only.Pan, 0.001f);
    }

    [Fact]
    public void ReusedIdWithAnotherClipSwapsThem()
    {
        using var run = Start();
        World world = run.Game.World;
        Entity old = Make(run, run.Game.Creak);
        run.Ticks(6);

        world.Destroy(old);
        Make(run, run.Game.Hum);
        run.Ticks(12);

        Assert.Equal("hum.wav", Assert.Single(run.Sounds).Clip);
    }

    [Fact]
    public void LeavingTheScopedStateFadesTheAmbience()
    {
        using var run = Start();
        run.States<Screen>().Set(Screen.Forest);
        run.Ticks(1);
        World world = run.Game.World;
        Entity forest = world.Create();
        world.Add(forest, new Ambience(run.Game.Forest));
        world.Add(forest, new ScopedTo<Screen>(Screen.Forest));

        // Fades in over 2 s, which is 60 ticks.
        run.Ticks(70);
        PlayingSound layer = Find(run, "creak.wav");
        Assert.Equal(Channel.Ambience, layer.Channel);
        float full = layer.Gain;
        Assert.True(full > 0f);

        run.States<Screen>().Set(Screen.Cave);
        run.Ticks(4);
        Assert.False(world.IsAlive(forest));
        Assert.True(Find(run, "creak.wav").Gain < full);

        run.Ticks(70);
        Assert.Empty(run.Sounds);
    }

    [Fact]
    public void A_hidden_ambience_fades_out()
    {
        using var run = Start();
        World world = run.Game.World;
        Entity forest = world.Create();
        world.Add(forest, new Ambience(run.Game.Forest));
        run.Ticks(10);
        Assert.NotEmpty(run.Sounds);

        world.Add(forest, new Hidden());

        run.Ticks(70);
        Assert.Empty(run.Sounds);
    }

    [Fact]
    public void ReplacedAmbienceFadesTheOldLayersAndStartsTheNew()
    {
        using var run = Start();
        Entity entity = run.Game.World.Create();
        run.Game.World.Add(entity, new Ambience(run.Game.Forest));
        run.Ticks(70);
        float full = Find(run, "creak.wav").Gain;

        run.Game.World.Add(entity, new Ambience(run.Game.Cave));
        run.Ticks(4);
        Assert.True(Find(run, "creak.wav").Gain < full);
        Assert.Equal(Channel.Ambience, Find(run, "hum.wav").Channel);

        run.Ticks(70);
        Assert.Equal("hum.wav", Assert.Single(run.Sounds).Clip);
    }

    [Fact]
    public void ChangingAmbienceVolumeFadesToIt()
    {
        using var run = Start();
        Entity entity = run.Game.World.Create();
        run.Game.World.Add(entity, new Ambience(run.Game.Forest));
        run.Ticks(70);
        float full = Find(run, "creak.wav").Gain;

        run.Game.World.Add(entity, new Ambience(run.Game.Forest, 0.5f));
        run.Ticks(4);
        float midway = Find(run, "creak.wav").Gain;
        Assert.True(midway < full && midway > full * 0.5f);

        // The fade takes 2 s, 60 ticks.
        run.Ticks(70);
        Assert.Equal(full * 0.5f, Find(run, "creak.wav").Gain, 0.001f);
    }

    private static Entity Zone(HeadlessRun<Hearing> run, AmbienceRef ambience, AmbienceZone zone, Vector3 at)
    {
        return run.Game.World.Spawn(new Ambience(ambience), zone, Transform.At(at));
    }

    [Fact]
    public void A_zone_is_heard_as_far_as_the_camera_is_into_its_fade()
    {
        using var run = Start();

        // The camera is at the origin, 3 m from a sphere's middle and 1 m outside it, a quarter of the way into its fade.
        Zone(run, run.Game.Forest, AmbienceZone.Sphere(radius: 2f, fade: 4f), new Vector3(3f, 0f, 0f));
        run.Game.World.Spawn(new Ambience(run.Game.Cave));
        run.Ticks(70);

        float full = Find(run, "hum.wav").Gain;
        Assert.True(full > 0f);
        Assert.Equal(full * 0.75f, Find(run, "creak.wav").Gain, 0.001f);
    }

    [Fact]
    public void A_zone_the_camera_is_beyond_plays_nothing_until_it_comes_near()
    {
        using var run = Start();
        Entity river = Zone(run, run.Game.Forest, AmbienceZone.Box(new Vector3(2f), fade: 4f), new Vector3(0f, 0f, -10f));
        run.Ticks(10);
        Assert.Empty(run.Sounds);

        // Brought round the camera, it fades in.
        run.Game.World.Get<Transform>(river).Position = Vector3.Zero;
        run.Ticks(10);
        Assert.Equal(Channel.Ambience, Find(run, "creak.wav").Channel);

        // Taken away again, it fades out and stops.
        run.Game.World.Get<Transform>(river).Position = new Vector3(0f, 0f, -10f);
        run.Ticks(70);
        Assert.Empty(run.Sounds);
    }

    [Fact]
    public void A_zone_of_higher_priority_quiets_the_ambiences_under_it()
    {
        using var run = Start();
        run.Game.World.Spawn(new Ambience(run.Game.Forest));
        Entity cabin = Zone(run, run.Game.Cave, AmbienceZone.Sphere(radius: 1f, fade: 4f) with { Priority = 1 }, new Vector3(0f, 0f, -10f));
        run.Ticks(70);
        float outdoors = Find(run, "creak.wav").Gain;
        Assert.DoesNotContain(run.Sounds, sound => sound.Clip == "hum.wav");

        // Halfway into the cabin's fade, the cabin is heard at a half and quiets the forest to a half.
        run.Game.World.Get<Transform>(cabin).Position = new Vector3(0f, 0f, -3f);
        run.Ticks(70);
        Assert.Equal(outdoors * 0.5f, Find(run, "creak.wav").Gain, 0.001f);
        Assert.Equal(outdoors * 0.5f, Find(run, "hum.wav").Gain, 0.001f);

        // Inside it, the forest is gone.
        run.Game.World.Get<Transform>(cabin).Position = Vector3.Zero;
        run.Ticks(70);
        Assert.Equal("hum.wav", Assert.Single(run.Sounds).Clip);
    }

    [Fact]
    public void AMovingSoundUsesTheBlendedPosition()
    {
        using var run = Start();
        World world = run.Game.World;
        Entity entity = Make(run, run.Game.Creak, new Vector3(-10f, 0f, -5f));
        run.Ticks(2);

        run.Game.Step = () => world.Add(entity, Transform.At(new Vector3(10f, 0f, -5f)));
        run.Ticks(1);
        run.Game.Step = null;
        Assert.True(Find(run, "creak.wav").Pan > 0.8f);

        // Half way between the last two ticks it is straight ahead.
        run.Frame(0.5f);

        Assert.Equal(0f, Find(run, "creak.wav").Pan, 0.001f);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ABadVolumeThrowsAndLeavesTheOtherSoundsAlone(bool badFirst)
    {
        using var run = Start();
        Entity bad = default;
        if (badFirst)
        {
            bad = Make(run, run.Game.Hum, volume: -1f);
        }

        Make(run, run.Game.Creak);
        if (!badFirst)
        {
            bad = Make(run, run.Game.Hum, volume: -1f);
        }

        var problem = Assert.Throws<ArgumentOutOfRangeException>(() => run.Frame(1f));
        Assert.StartsWith($"Entity {bad.Id}'s Sound has Volume -1; it must be a number of at least 0.", problem.Message);

        // Throwing again, as every frame would, changes nothing.
        Assert.Throws<ArgumentOutOfRangeException>(() => run.Frame(1f));
        run.Game.World.Add(bad, new Sound(run.Game.Hum));
        run.Ticks(15);

        Assert.Equal(2, run.Sounds.Count);
        Assert.Single(run.Sounds, sound => sound.Clip == "creak.wav");
        Assert.Single(run.Sounds, sound => sound.Clip == "hum.wav");
    }

    [Fact]
    public void ABadValueOnAPlayingSoundKeepsItPlayingUntilFixed()
    {
        using var run = Start();
        Entity entity = Make(run, run.Game.Creak);
        run.Ticks(10);
        double heard = Find(run, "creak.wav").Seconds;

        run.Game.World.Add(entity, new Sound(run.Game.Creak, Far: 1f));
        var problem = Assert.Throws<ArgumentOutOfRangeException>(() => run.Frame(1f));
        Assert.StartsWith($"Entity {entity.Id}'s Sound has Far 1; it must be finite and further than its Near, 2.", problem.Message);
        run.Game.World.Add(entity, new Sound(run.Game.Creak));
        run.Ticks(3);

        // The same voice carried on: it wasn't stopped and started over.
        PlayingSound creak = Find(run, "creak.wav");
        Assert.True(creak.Seconds > heard);
    }

    /// <summary>
    /// Moves a creak at the camera along −Z at a tenth of the speed of sound, 34.3 m/s, from 60 m away, and returns
    /// how many seconds of the clip played in half a second, once the speed has settled.
    /// </summary>
    private static double HalfASecondComingCloser(HeadlessRun<Hearing> run, float doppler = 1)
    {
        World world = run.Game.World;
        Vector3 at = new(0f, 0f, -60f);
        Entity entity = world.Create();
        world.Add(entity, new Sound(run.Game.Creak, Doppler: doppler));
        world.Add(entity, Transform.At(at));
        run.Game.Step = () =>
        {
            at.Z += 34.3f / 30f;
            world.Add(entity, Transform.At(at));
        };

        run.Ticks(15);
        double before = Find(run, "creak.wav").Seconds;
        run.Ticks(15);
        return Find(run, "creak.wav").Seconds - before;
    }

    [Fact]
    public void A_sound_coming_at_the_camera_plays_higher()
    {
        using var run = Start();

        // 343 / (343 - 34.3) = 1.1111 times as fast.
        Assert.Equal(0.5 * 1.1111, HalfASecondComingCloser(run), 0.002);
    }

    [Fact]
    public void A_sound_with_no_doppler_keeps_its_pitch_as_it_comes_closer()
    {
        using var run = Start();

        Assert.Equal(0.5, HalfASecondComingCloser(run, doppler: 0), 0.0005);
    }

    [Fact]
    public void Turning_doppler_off_for_all_sounds_keeps_their_pitch()
    {
        using var run = Start();
        run.Game.Audio.Doppler = 0;

        Assert.Equal(0.5, HalfASecondComingCloser(run), 0.0005);
    }

    [Fact]
    public void A_teleport_does_not_bend_the_pitch()
    {
        using var run = Start();
        World world = run.Game.World;
        Entity entity = Make(run, run.Game.Creak, new Vector3(0f, 0f, -40f));
        run.Ticks(6);

        // 30 m in one tick, 900 m/s.
        world.Add(entity, Transform.At(new Vector3(0f, 0f, -10f)));
        double before = Find(run, "creak.wav").Seconds;
        run.Ticks(3);

        Assert.Equal(0.1, Find(run, "creak.wav").Seconds - before, 0.0005);
    }

    private sealed class Wall : IAudioOcclusion
    {
        public float Occlusion(Vector3 listener, Vector3 source) => 1;
    }

    [Fact]
    public void An_entitys_occlusion_scales_how_much_a_wall_muffles_it_and_can_change()
    {
        using var run = Start();
        run.Game.Audio.Occlude(new Wall());
        Entity entity = run.Game.World.Spawn(Transform.At(new Vector3(0f, 0f, -3f)), new Sound(run.Game.Creak, Occlusion: 0.5f));
        run.Ticks(1);
        Assert.Equal(0.5f, Find(run, "creak.wav").Occlusion);

        run.Game.World.Add(entity, new Sound(run.Game.Creak, Occlusion: 0f));
        run.Ticks(10);

        PlayingSound creak = Find(run, "creak.wav");
        Assert.Equal(0f, creak.Occlusion);

        // The loop carried on rather than starting again.
        Assert.Equal(10 / 30.0, creak.Seconds, 0.001);
    }

    [Fact]
    public void An_occlusion_above_one_throws_naming_the_entity()
    {
        using var run = Start();
        Entity entity = run.Game.World.Spawn(new Sound(run.Game.Creak, Occlusion: 2f));

        var problem = Assert.Throws<ArgumentOutOfRangeException>(() => run.Frame(1f));

        Assert.StartsWith($"Entity {entity.Id}'s Sound has Occlusion 2; it must be from 0 to 1.", problem.Message);
    }

    [Fact]
    public void A_negative_doppler_throws_naming_the_entity()
    {
        using var run = Start();
        Entity entity = run.Game.World.Spawn(new Sound(run.Game.Creak, Doppler: -1f));

        var problem = Assert.Throws<ArgumentOutOfRangeException>(() => run.Frame(1f));

        Assert.StartsWith($"Entity {entity.Id}'s Sound has Doppler -1; it must be a number of at least 0.", problem.Message);
    }

    [Fact]
    public void Pitch_sets_how_fast_the_loop_runs()
    {
        using var run = Start();
        World world = run.Game.World;
        world.Spawn(new Sound(run.Game.Creak, Pitch: 2f));
        world.Spawn(new Sound(run.Game.Hum, Pitch: 0.5f));
        run.Ticks(5);
        double creak = Find(run, "creak.wav").Seconds;
        double hum = Find(run, "hum.wav").Seconds;

        run.Ticks(30);

        // A second of ticks plays two seconds of the clip an octave up, and half a second an octave down.
        Assert.Equal(2.0, Find(run, "creak.wav").Seconds - creak, 0.02);
        Assert.Equal(0.5, Find(run, "hum.wav").Seconds - hum, 0.02);
    }

    [Fact]
    public void Pitch_variation_gives_each_loop_its_own_pitch_around_the_pitch()
    {
        using var run = Start();
        World world = run.Game.World;
        for (int i = 0; i < 6; i++)
        {
            world.Spawn(new Sound(run.Game.Creak, PitchVariation: 0.5f));
        }

        world.Spawn(new Sound(run.Game.Hum));
        run.Ticks(30);

        double plain = Find(run, "hum.wav").Seconds;
        double[] varied = run.Sounds.Where(sound => sound.Clip == "creak.wav").Select(sound => sound.Seconds).ToArray();
        Assert.Equal(6, varied.Length);
        Assert.True(varied.Distinct().Count() > 1);
        Assert.All(varied, played => Assert.InRange(played, plain * 0.5, plain * 1.5));
    }

    [Fact]
    public void Pitch_variation_does_not_touch_game_random()
    {
        ulong After30Ticks(bool varied)
        {
            using var run = Start();
            if (varied)
            {
                run.Game.World.Spawn(new Sound(run.Game.Creak, PitchVariation: 0.5f));
            }

            run.Ticks(30);
            return run.Game.Random.Stream("x").NextBits();
        }

        Assert.Equal(After30Ticks(varied: false), After30Ticks(varied: true));
    }

    [Fact]
    public void Starting_a_varied_loop_does_not_change_the_pitch_of_a_one_shot_sound()
    {
        double OneShot(bool loop)
        {
            using var run = Start();
            if (loop)
            {
                run.Game.World.Spawn(new Sound(run.Game.Creak, PitchVariation: 0.5f));
            }

            run.Ticks(2);
            run.Game.Audio.Play(run.Game.Hum, pitchVariation: 0.5f);
            run.Ticks(30);
            return Find(run, "hum.wav").Seconds;
        }

        Assert.Equal(OneShot(loop: false), OneShot(loop: true));
    }

    [Fact]
    public void A_loop_keeps_its_pitch_for_as_long_as_it_plays()
    {
        using var run = Start();
        run.Game.World.Spawn(new Sound(run.Game.Creak, PitchVariation: 0.5f));
        run.Ticks(5);
        double first = Find(run, "creak.wav").Seconds;
        run.Ticks(10);
        double second = Find(run, "creak.wav").Seconds;

        run.Ticks(10);

        // Equal steps of ticks play equal steps of the clip, so the pitch was not drawn again.
        Assert.Equal(second - first, Find(run, "creak.wav").Seconds - second, 0.001);
    }

    [Fact]
    public void Changing_the_pitch_starts_the_loop_again_at_the_new_pitch()
    {
        using var run = Start();
        Entity entity = run.Game.World.Spawn(new Sound(run.Game.Creak));
        run.Ticks(10);

        run.Game.World.Add(entity, new Sound(run.Game.Creak, Pitch: 2f));
        // The old voice fades out over 0.3 s beside the new one.
        run.Ticks(15);
        double before = Find(run, "creak.wav").Seconds;
        run.Ticks(15);

        Assert.Equal(1.0, Find(run, "creak.wav").Seconds - before, 0.02);
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(-1f)]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    public void A_pitch_not_above_zero_throws_naming_the_entity(float pitch)
    {
        using var run = Start();
        Entity entity = run.Game.World.Spawn(new Sound(run.Game.Creak, Pitch: pitch));

        var problem = Assert.Throws<ArgumentOutOfRangeException>(() => run.Frame(1f));

        Assert.StartsWith($"Entity {entity.Id}'s Sound has Pitch {pitch}; it must be a number above 0.", problem.Message);
    }

    [Theory]
    [InlineData(-0.1f)]
    [InlineData(1f)]
    [InlineData(float.NaN)]
    public void A_pitch_variation_outside_zero_to_one_throws_naming_the_entity(float variation)
    {
        using var run = Start();
        Entity entity = run.Game.World.Spawn(new Sound(run.Game.Creak, PitchVariation: variation));

        var problem = Assert.Throws<ArgumentOutOfRangeException>(() => run.Frame(1f));

        Assert.StartsWith($"Entity {entity.Id}'s Sound has PitchVariation {variation}; it must be from 0 up to, but not including, 1.", problem.Message);
    }

    [Fact]
    public void ANonFinitePositionThrowsNamingTheEntity()
    {
        using var run = Start();
        Entity entity = Make(run, run.Game.Creak, new Vector3(float.NaN, 0f, 0f));

        var problem = Assert.Throws<ArgumentOutOfRangeException>(() => run.Frame(1f));

        Assert.StartsWith($"Entity {entity.Id}'s Sound is at", problem.Message);
        Assert.Contains("isn't a finite position", problem.Message);
    }

    [Fact]
    public void ABadAmbienceVolumeThrowsNamingTheEntity()
    {
        using var run = Start();
        Entity entity = run.Game.World.Create();
        run.Game.World.Add(entity, new Ambience(run.Game.Forest, -2f));

        var problem = Assert.Throws<ArgumentOutOfRangeException>(() => run.Frame(1f));

        Assert.StartsWith($"Entity {entity.Id}'s Ambience has Volume -2; it must be a number of at least 0.", problem.Message);
    }

    [Fact]
    public void SoundWithoutTransformIsFlat()
    {
        using var run = Start();
        Make(run, run.Game.Creak);

        run.Ticks(1);

        PlayingSound creak = Find(run, "creak.wav");
        Assert.Equal(0f, creak.Pan);
        Assert.Equal(Channel.Effects, creak.Channel);
    }

    [Fact]
    public void ChangingVolumeFadesToIt()
    {
        using var run = Start();
        Entity entity = Make(run, run.Game.Creak, volume: 1f);
        run.Ticks(6);
        float full = Find(run, "creak.wav").Gain;
        Assert.True(full > 0f);

        // The fade takes 0.1 s, 3 ticks, and the first tick only hands the change over.
        run.Game.World.Add(entity, new Sound(run.Game.Creak, 0.5f));
        run.Ticks(2);
        float midway = Find(run, "creak.wav").Gain;
        run.Ticks(5);

        Assert.True(midway < full);
        Assert.Equal(full * 0.5f, Find(run, "creak.wav").Gain, 0.001f);
    }

    [Fact]
    public void ASoundThatFoundNoFreeIdStartsOnceOneIsFree()
    {
        using var run = Start();
        var quiet = new Entity[AudioLoops.MaxIds];
        for (int i = 0; i < quiet.Length; i++)
        {
            quiet[i] = Make(run, run.Game.Creak, volume: 0.1f);
        }

        // Every id is taken, so this one can't start yet.
        Make(run, run.Game.Hum);
        run.Ticks(2);
        Assert.DoesNotContain(run.Sounds, sound => sound.Clip == "hum.wav");

        run.Game.World.Destroy(quiet[0]);
        run.Ticks(2);

        Assert.Contains(run.Sounds, sound => sound.Clip == "hum.wav");
    }

    private static void Burst(HeadlessRun<Hearing> run)
    {
        for (int i = 0; i < Mixer.MaxVoices; i++)
        {
            run.Game.Audio.Play(run.Game.Shot);
        }
    }

    [Fact]
    public void ASoundCutForABurstOfLouderSoundsComesBackWhenTheyEnd()
    {
        using var run = Start();
        Make(run, run.Game.Hum, volume: 0.1f);
        run.Ticks(3);
        Assert.Single(run.Sounds, sound => sound.Clip == "hum.wav");

        Burst(run);
        run.Ticks(2);
        Assert.Equal(Mixer.MaxVoices, run.Sounds.Count);
        Assert.DoesNotContain(run.Sounds, sound => sound.Clip == "hum.wav");

        // The shots last 0.2 s, 6 ticks.
        run.Ticks(10);

        PlayingSound hum = Find(run, "hum.wav");
        Assert.True(hum.Looping);
        Assert.Single(run.Sounds);
    }

    [Fact]
    public void ASoundTheLimitRefusedStartsOnceASlotIsFreeAndSendsNothingUntilThen()
    {
        using var run = Start();
        Burst(run);
        Make(run, run.Game.Hum, volume: 0.1f);
        run.Ticks(2);
        Assert.Equal(Mixer.MaxVoices, run.Sounds.Count);
        Assert.DoesNotContain(run.Sounds, sound => sound.Clip == "hum.wav");

        // While every slot is taken, frames send what a frame with no sound sends.
        long empty = EmptyFrameCommands();
        for (int i = 0; i < 3; i++)
        {
            long before = run.Game.Audio.Commands.Written;
            run.Frame(1f);
            Assert.Equal(empty, run.Game.Audio.Commands.Written - before);
        }

        run.Ticks(10);

        Assert.Equal("hum.wav", Assert.Single(run.Sounds).Clip);
    }

    [Fact]
    public void ChildSoundUsesParentPosition()
    {
        using var run = Start();
        World world = run.Game.World;
        Entity parent = world.Create();
        world.Add(parent, Transform.At(new Vector3(-10f, 0f, 0f)));
        Entity child = Make(run, run.Game.Creak, Vector3.Zero);
        world.Add(child, new Parent(parent));

        run.Ticks(1);

        Assert.Equal(-1f, Find(run, "creak.wav").Pan, 0.001f);
    }

    [Fact]
    public void AddingATransformMovesAFlatSoundIntoTheWorld()
    {
        using var run = Start();
        Entity entity = Make(run, run.Game.Creak);
        run.Ticks(2);
        Assert.Equal(0f, Find(run, "creak.wav").Pan);

        run.Game.World.Add(entity, Transform.At(new Vector3(10f, 0f, 0f)));
        run.Ticks(1);

        Assert.Contains(run.Sounds, sound => sound.Pan > 0.99f);
    }

    [Fact]
    public void AStillEntitySendsNothingFromFrameToFrame()
    {
        using var run = Start();
        Entity entity = Make(run, run.Game.Creak, new Vector3(5f, 0f, 0f));
        AudioService audio = run.Game.Audio;
        long empty = EmptyFrameCommands();

        // The first frame starts the sound.
        run.Frame(1f);
        long before = audio.Commands.Written;
        run.Frame(1f);
        Assert.Equal(empty, audio.Commands.Written - before);

        before = audio.Commands.Written;
        run.Frame(1f);
        Assert.Equal(empty, audio.Commands.Written - before);

        // The same check does see a move, so a still frame sending nothing means something.
        run.Game.World.Add(entity, Transform.At(new Vector3(6f, 0f, 0f)));
        before = audio.Commands.Written;
        run.Frame(1f);
        Assert.Equal(empty + 1, audio.Commands.Written - before);
    }

    /// <summary>What a frame sends with no sound at all: the listener and the time scale.</summary>
    private static long EmptyFrameCommands()
    {
        using var run = Start();
        run.Frame(1f);
        long before = run.Game.Audio.Commands.Written;
        run.Frame(1f);
        return run.Game.Audio.Commands.Written - before;
    }

    [Fact]
    public void SyncAllocatesNothingOnceWarm()
    {
        using var run = Start();
        World world = run.Game.World;
        var entities = new Entity[10];
        for (int i = 0; i < entities.Length; i++)
        {
            entities[i] = Make(run, run.Game.Creak, new Vector3(i, 0f, -5f));
        }

        Entity ambient = world.Create();
        world.Add(ambient, new Ambience(run.Game.Forest));
        for (int i = 0; i < 5; i++)
        {
            run.Frame(1f);
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++)
        {
            // Moving, so the sync sends moves too.
            world.Add(entities[i % entities.Length], Transform.At(new Vector3(i % entities.Length, 0f, -5f - i)));
            run.Frame(1f);
        }

        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }
}
