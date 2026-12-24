using System.Numerics;

namespace Super.Tests.Audio;

/// <summary>
/// The service's effects, sends and snapshots, over a flat bang on Effects whose every sample is 0.5. Sounds that are
/// still, at 0 hertz, pass a low-pass whole and a high-pass not at all.
/// </summary>
public class SnapshotTests
{
    private static readonly Camera Ear = new(Vector3.Zero, -Vector3.UnitZ, 1f);

    private static Super.Audio Playing()
    {
        (Super.Audio audio, Content content) = SteadyWav.AudioWithBang();
        audio.Play(content.Sounds.Sound("bang.wav"), channel: Channel.Effects);
        audio.Mix.ReverbBus("cave", Reverb.Cave);
        return audio;
    }

    /// <summary>Hands over the frame, mixes this many seconds and returns the last left sample.</summary>
    private static float After(Super.Audio audio, float seconds)
    {
        audio.EndFrame(Ear, 1, 0);
        var stereo = new float[(int)MathF.Round(seconds * Mixer.SampleRate) * 2];
        audio.Device.Mixing.Render(stereo);
        return stereo[^2];
    }

    private static float Gain(Super.Audio audio) => Assert.Single(audio.Device.Playing).Gain;

    [Fact]
    public void ASnapshotsVolumeIsHalfWayAtHalfTheFadeAndThereAtItsEnd()
    {
        Super.Audio audio = Playing();
        audio.Mix.AddSnapshot("quiet", new AudioSnapshot().Volume(Channel.Effects, 0.2f));
        Assert.Equal(0.5f, After(audio, 0.1f), 1e-4f);

        audio.Mix.Snapshot("quiet", fade: 0.5f);

        // From 1 to 0.2: 0.6 after a quarter of a second, times the clip's 0.5.
        Assert.Equal(0.3f, After(audio, 0.25f), 1e-4f);
        Assert.Equal(0.1f, After(audio, 0.25f), 1e-4f);
        Assert.Equal(0.1f, After(audio, 0.25f), 1e-4f);

        audio.Mix.Snapshot(null, fade: 0.2f);
        Assert.Equal(0.3f, After(audio, 0.1f), 1e-4f);
        Assert.Equal(0.5f, After(audio, 0.1f), 1e-4f);
    }

    [Fact]
    public void ThePlayersOwnVolumeStillCountsInASnapshot()
    {
        Super.Audio audio = Playing();
        audio.Mix.AddSnapshot("quiet", new AudioSnapshot().Volume(Channel.Effects, 0.5f).Volume(Channel.Master, 0.5f));
        audio.Mix.Snapshot("quiet", fade: 0);
        audio.Volume(Channel.Effects, 0.4f);
        After(audio, 0.1f);

        Assert.Equal(0.1f, Gain(audio), 1e-6f);
        Assert.Equal(0.4f, audio.Volume(Channel.Effects));
    }

    [Fact]
    public void ASnapshotsEffectsReplaceTheChannelsAndGoBackAfter()
    {
        Super.Audio audio = Playing();
        audio.Mix.Effects(Channel.Effects, new ChannelEffects(Bass: 6), fade: 0);
        audio.Mix.AddSnapshot("radio", new AudioSnapshot().Effects(Channel.Effects, new ChannelEffects(HighPass: 400)));
        Assert.Equal(0.99763f, After(audio, 0.5f), 1e-3f);

        audio.Mix.Snapshot("radio", fade: 0.1f);
        Assert.Equal(0f, After(audio, 0.5f), 1e-3f);

        audio.Mix.Snapshot(null, fade: 0.1f);
        Assert.Equal(0.99763f, After(audio, 0.5f), 1e-3f);
    }

    [Fact]
    public void AChannelsOwnEffectsSetDuringASnapshotWaitForItsEnd()
    {
        Super.Audio audio = Playing();
        audio.Mix.AddSnapshot("radio", new AudioSnapshot().Effects(Channel.Effects, new ChannelEffects(HighPass: 400)));
        audio.Mix.Snapshot("radio", fade: 0);
        audio.Mix.Effects(Channel.Effects, new ChannelEffects(Bass: 6), fade: 0);
        Assert.Equal(0f, After(audio, 0.5f), 1e-3f);

        audio.Mix.Snapshot(null, fade: 0);
        Assert.Equal(0.99763f, After(audio, 0.5f), 1e-3f);
    }

    [Fact]
    public void ASnapshotSendsAChannelToAReverb()
    {
        Super.Audio audio = Playing();
        audio.Mix.AddSnapshot("cave", new AudioSnapshot().Send(Channel.Effects, "cave", 1));
        Assert.Equal(0.5f, After(audio, 0.5f));

        audio.Mix.Snapshot("cave", fade: 0);
        Assert.True(MathF.Abs(After(audio, 0.5f) - 0.5f) > 0.01f);

        audio.Mix.Snapshot(null, fade: 0);
        After(audio, 5);
        audio.Advance(0.1f);
        Assert.Empty(audio.Device.Playing);
        Assert.InRange(MathF.Abs(After(audio, 4)), 0, 1e-3f);
    }

    [Fact]
    public void TheSnapshotAlreadyOnSendsNothing()
    {
        Super.Audio audio = Playing();
        audio.Mix.AddSnapshot("quiet", new AudioSnapshot().Volume(Channel.Effects, 0.5f));
        audio.Mix.Snapshot("quiet");
        long sent = audio.Commands.Written;

        audio.Mix.Snapshot("quiet");

        Assert.Equal(sent, audio.Commands.Written);
    }

    [Fact]
    public void AnUnknownSnapshotExplains()
    {
        Super.Audio audio = Playing();
        audio.Mix.AddSnapshot("quiet", new AudioSnapshot());

        var problem = Assert.Throws<ArgumentException>(() => audio.Mix.Snapshot("loud"));

        Assert.StartsWith("There's no audio snapshot named 'loud'. Add it with AddSnapshot first. There are: quiet.", problem.Message);
    }

    [Fact]
    public void AnUnknownBusExplains()
    {
        Super.Audio audio = Playing();

        var send = Assert.Throws<ArgumentException>(() => audio.Mix.Send(Channel.Effects, "hall", 1));
        var snapshot = Assert.Throws<ArgumentException>(() => audio.Mix.AddSnapshot("big", new AudioSnapshot().Send(Channel.Effects, "hall", 1)));

        Assert.StartsWith("There's no reverb bus named 'hall'. Make it with ReverbBus first. There are: cave.", send.Message);
        Assert.StartsWith("There's no reverb bus named 'hall'.", snapshot.Message);
    }

    [Fact]
    public void AFifthBusExplains()
    {
        Super.Audio audio = Playing();
        audio.Mix.ReverbBus("b", Reverb.Room);
        audio.Mix.ReverbBus("c", Reverb.Room);
        audio.Mix.ReverbBus("d", Reverb.Room);
        audio.Mix.ReverbBus("cave", Reverb.Hall);

        var problem = Assert.Throws<InvalidOperationException>(() => audio.Mix.ReverbBus("e", Reverb.Room));

        Assert.Equal("There's no room for the reverb bus 'e': there can be 4, and they are cave, b, c, d.", problem.Message);
    }

    [Fact]
    public void BadAmountsExplain()
    {
        Super.Audio audio = Playing();

        void Refuses(string message, Action call) =>
            Assert.StartsWith(message, Assert.Throws<ArgumentOutOfRangeException>(call).Message);

        Refuses("channel can't be Master", () => audio.Mix.Send(Channel.Master, "cave", 1));
        Refuses("amount must be from 0 to 1.", () => audio.Mix.Send(Channel.Effects, "cave", 2));
        Refuses("LowPass must be from 20 to 20000 hertz, or 0 for off.", () => audio.Mix.Effects(Channel.Effects, new ChannelEffects(LowPass: 5)));
        Refuses("Treble must be from -24 to 24 decibels.", () => audio.Mix.Effects(Channel.Effects, new ChannelEffects(Treble: 40)));
        Refuses("A reverb's Decay must be from 0.1 to 20, not 0.", () => audio.Mix.ReverbBus("cave", new Reverb { Decay = 0 }));
        Refuses("A compressor's Ratio must be from 1 to 100.", () => audio.Mix.Compress(new Compressor { Ratio = 0.5f }));
        Refuses("ceiling must be from -60 to 0 decibels.", () => audio.Mix.Limit(1));
        Refuses("scale must be from 0 to 1.", () => new AudioSnapshot().Volume(Channel.Music, 2));
    }

    [Fact]
    public void TheLimiterAndCompressorReachTheMix()
    {
        Super.Audio audio = Playing();

        // -12 dB is 0.25119, under the bang's 0.5.
        audio.Mix.Limit(-12);
        Assert.Equal(0.25119f, After(audio, 0.1f), 1e-4f);

        audio.Mix.Limit(null);
        Assert.Equal(0.5f, After(audio, 0.5f));

        // 0.5 is -6.02 dB, 13.98 dB over the threshold; half is left, so 6.99 dB off: 0.22361.
        audio.Mix.Compress(new Compressor { Threshold = -20, Ratio = 2 });
        Assert.Equal(0.22361f, After(audio, 0.5f), 1e-3f);

        audio.Mix.Compress(null);
        Assert.Equal(0.5f, After(audio, 3), 1e-4f);
    }
}
