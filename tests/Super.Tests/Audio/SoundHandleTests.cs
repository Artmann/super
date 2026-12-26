using System.Numerics;
using Microsoft.Extensions.DependencyInjection;
using Super.Testing;
using AudioService = Super.Audio;

namespace Super.Tests;

public class SoundHandleTests
{
    /// <summary>Looks from the origin down −Z, so −X is straight to the left and +X to the right.</summary>
    private sealed class Hearing(World world, AudioService audio, Content content) : IGame
    {
        public World World => world;

        public AudioService Audio => audio;

        public SoundRef Hum { get; private set; }

        public SoundRef Creak { get; private set; }

        public void Load()
        {
            Hum = content.Sounds.Sound("hum.wav");
            Creak = content.Sounds.Sound("creak.wav");
        }

        public void Update(GameTime time)
        {
        }

        public void Draw(View view) => view.Camera(Vector3.Zero, -Vector3.UnitZ);
    }

    private static HeadlessRun<Hearing> Run()
    {
        var files = new MemoryContent().Add("hum.wav", SoundTests.Wav(4)).Add("creak.wav", SoundTests.Wav(4));
        return HeadlessGame.Create<Hearing>(1, services => services.AddContentFiles(files));
    }

    [Fact]
    public void A_started_loop_is_playing_until_stopped()
    {
        using var run = Run();
        var audio = run.Game.Audio;

        SoundHandle hum = audio.Start(run.Game.Hum);
        run.Ticks(1);

        Assert.False(hum.IsNone);
        Assert.True(audio.IsPlaying(hum));
        PlayingSound playing = Assert.Single(run.Sounds);
        Assert.Equal(("hum.wav", Channel.Interface, true), (playing.Clip, playing.Channel, playing.Looping));

        audio.Stop(hum);
        Assert.False(audio.IsPlaying(hum));

        // The fade out takes 0.3 s, which is nine ticks.
        run.Ticks(5);
        Assert.Single(run.Sounds);
        run.Ticks(5);
        Assert.Empty(run.Sounds);
    }

    [Fact]
    public void Stop_fades_over_the_time_it_is_given()
    {
        using var run = Run();
        SoundHandle hum = run.Game.Audio.Start(run.Game.Hum);
        run.Ticks(6);

        run.Game.Audio.Stop(hum, fadeSeconds: 0f);
        run.Ticks(1);

        Assert.Empty(run.Sounds);
    }

    [Fact]
    public void Stop_twice_does_nothing_to_the_sound_that_took_its_place()
    {
        using var run = Run();
        var audio = run.Game.Audio;
        SoundHandle hum = audio.Start(run.Game.Hum);
        audio.Stop(hum, fadeSeconds: 0f);
        SoundHandle creak = audio.Start(run.Game.Creak);

        audio.Stop(hum);
        audio.Volume(hum, 0f);
        audio.Move(hum, Vector3.One);
        run.Ticks(6);

        Assert.True(audio.IsPlaying(creak));
        PlayingSound playing = Assert.Single(run.Sounds);
        Assert.Equal("creak.wav", playing.Clip);
        Assert.Equal(1f, playing.Gain, 0.001f);
    }

    [Fact]
    public void A_default_handle_is_not_playing_and_every_call_ignores_it()
    {
        using var run = Run();
        var audio = run.Game.Audio;
        SoundHandle playing = audio.Start(run.Game.Hum);

        SoundHandle none = default;
        Assert.True(none.IsNone);
        Assert.False(audio.IsPlaying(none));
        audio.Stop(none);
        audio.Move(none, Vector3.One);
        audio.Volume(none, 0f);
        run.Ticks(6);

        Assert.True(audio.IsPlaying(playing));
        Assert.Equal(1f, Assert.Single(run.Sounds).Gain, 0.001f);
    }

    [Fact]
    public void Move_changes_where_the_voice_is_heard()
    {
        using var run = Run();
        SoundHandle hum = run.Game.Audio.Start(run.Game.Hum, at: new Vector3(-10f, 0f, 0f));
        run.Ticks(2);
        PlayingSound left = Assert.Single(run.Sounds);
        Assert.Equal(Channel.Effects, left.Channel);
        Assert.Equal(-1f, left.Pan, 0.001f);

        run.Game.Audio.Move(hum, new Vector3(10f, 0f, 0f));
        run.Ticks(2);

        Assert.Equal(1f, Assert.Single(run.Sounds).Pan, 0.001f);
    }

    [Fact]
    public void Volume_fades_to_the_new_volume()
    {
        using var run = Run();
        SoundHandle hum = run.Game.Audio.Start(run.Game.Hum);
        run.Ticks(6);
        Assert.Equal(1f, Assert.Single(run.Sounds).Gain, 0.001f);

        // Over 0.2 s, six ticks: half way after three.
        run.Game.Audio.Volume(hum, 0.5f, fadeSeconds: 0.2f);
        run.Ticks(3);
        Assert.Equal(0.75f, Assert.Single(run.Sounds).Gain, 0.01f);
        run.Ticks(4);

        Assert.Equal(0.5f, Assert.Single(run.Sounds).Gain, 0.001f);
    }

    [Fact]
    public void Sound_component_and_Start_make_the_same_voice()
    {
        var at = new Vector3(-3f, 0f, -4f);
        using var held = Run();
        held.Game.World.Spawn(Transform.At(at), new Sound(held.Game.Hum, Volume: 0.5f, Near: 1f, Far: 20f, Pitch: 1.5f));
        using var started = Run();
        started.Game.Audio.Start(started.Game.Hum, at, volume: 0.5f, near: 1f, far: 20f, pitch: 1.5f);

        // The component's sound starts after its first frame is drawn and the call's before it, so they're a tick apart.
        held.Ticks(7);
        started.Ticks(6);

        PlayingSound fromStart = Assert.Single(started.Sounds);
        Assert.Equal(Assert.Single(held.Sounds), fromStart);
        Assert.InRange(fromStart.Gain, 0.01f, 0.49f);
    }
}
