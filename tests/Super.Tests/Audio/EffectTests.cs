using Super.Testing;

namespace Super.Tests.Audio;

/// <summary>
/// Channel effects, reverbs, snapshots and the master's compressor and limiter, heard in the mixed output. Sounds are
/// flat on Effects at full volume, so with nothing on, a sample comes out as it is in the clip.
/// </summary>
public class EffectTests
{
    private const int Rate = Mixer.SampleRate;

    /// <summary>A second of a sine, which loops without a seam for a whole number of hertz.</summary>
    private static float[] Tone(int hertz, float peak = 1)
    {
        var samples = new float[Rate];
        for (int i = 0; i < samples.Length; i++)
        {
            samples[i] = peak * MathF.Sin(2 * MathF.PI * hertz * i / Rate);
        }

        return samples;
    }

    /// <summary>This many frames of noise, the same every time.</summary>
    private static float[] Noise(int frames)
    {
        var random = new Random(1);
        var samples = new float[frames];
        for (int i = 0; i < frames; i++)
        {
            samples[i] = (float)random.NextDouble() - 0.5f;
        }

        return samples;
    }

    private static VoiceStart Sound(float[] samples, bool loop = true, Channel channel = Channel.Effects)
    {
        SoundClip clip = SoundClip.Read("sound.wav", TestWav.Make(Rate, 1, samples, asFloat: true));
        return new VoiceStart { Clip = clip, Channel = channel, Loop = loop };
    }

    private static Mixer Playing(float[] samples, bool loop = true)
    {
        var mixer = TestMixer.Make();
        mixer.Start(Sound(samples, loop));
        return mixer;
    }

    /// <summary>Mixes this many frames in blocks of this size and returns the left side.</summary>
    private static float[] Left(Mixer mixer, int frames, int block = 480)
    {
        var left = new float[frames];
        var stereo = new float[block * 2];
        for (int at = 0; at < frames; at += block)
        {
            int count = Math.Min(block, frames - at);
            mixer.Mix(stereo.AsSpan(0, count * 2));
            for (int i = 0; i < count; i++)
            {
                left[at + i] = stereo[i * 2];
            }
        }

        return left;
    }

    /// <summary>How loud a steady tone is: its RMS as the peak of a sine.</summary>
    private static double Level(ReadOnlySpan<float> samples)
    {
        double sum = 0;
        foreach (float sample in samples)
        {
            sum += (double)sample * sample;
        }

        return Math.Sqrt(2 * sum / samples.Length);
    }

    private static double Decibels(double ratio) => 20 * Math.Log10(ratio);

    private static void WithReverb(Mixer mixer, Reverb settings, float send = 1)
    {
        mixer.Buses.SetReverb(0, settings, new ReverbUnit());
        mixer.Buses.SetSend(Channel.Effects, 0, send, 0);
    }

    [Fact]
    public void ASendOfZeroAndNoEffectsLeaveTheMixBitForBit()
    {
        float[] noise = Noise(9600);
        Mixer mixer = Playing(noise);
        WithReverb(mixer, Reverb.Hall, send: 0);
        mixer.Buses.SetEffects(Channel.Effects, default, 480);
        mixer.Buses.SetEffects(Channel.Master, default, 480);

        Assert.Equal(noise, Left(mixer, 9600));
    }

    [Fact]
    public void ASendKeepsTheSoundItselfAndAddsTheEchoesAfterThePreDelay()
    {
        float[] noise = Noise(9600);
        Mixer mixer = Playing(noise);

        // The shortest line is a quarter of 1439 frames at size 0, so nothing comes back for 4800 + 359 frames.
        WithReverb(mixer, new Reverb { PreDelay = 0.1f, Size = 0, Level = 1 });

        float[] left = Left(mixer, 9600);

        Assert.Equal(noise[..5159], left[..5159]);
        float[] echoes = [.. left.Zip(noise, (both, dry) => both - dry).Skip(6000).Take(3000)];
        Assert.True(Level(echoes) > Level(noise.AsSpan(6000, 3000)) * 0.1, $"The echoes are only {Level(echoes)} loud.");
    }

    /// <summary>
    /// A fifth of a second of noise, then silence. The echoes fall 60 dB in the decay time, so half of it is 30 dB. The
    /// windows are a tenth of a second, long enough to even out the echoes' own swings.
    /// </summary>
    [Theory]
    [InlineData(0.6f, 0.2f)]
    [InlineData(1.5f, 0.5f)]
    [InlineData(3f, 1f)]
    public void TheEchoesFadeBySixtyDecibelsInTheDecayTime(float decay, float size)
    {
        Mixer mixer = Playing(Noise(Rate / 5), loop: false);
        WithReverb(mixer, new Reverb { Decay = decay, Size = size, Damping = 0, PreDelay = 0, Level = 1 });
        int half = (int)(decay * Rate / 2);
        int start = Rate / 5 + Rate / 10;

        float[] left = Left(mixer, start + half + Rate / 10);

        double early = Level(left.AsSpan(start, Rate / 10));
        double late = Level(left.AsSpan(start + half, Rate / 10));
        Assert.True(early > 0.01, $"The echoes are only {early} loud.");
        Assert.InRange(Decibels(late / early), -32, -28);
    }

    [Fact]
    public void DampingDullsTheEchoes()
    {
        double Late(int hertz, float damping)
        {
            Mixer mixer = Playing(Tone(hertz)[..9600], loop: false);
            WithReverb(mixer, new Reverb { Decay = 2, Damping = damping, Level = 1 });
            return Level(Left(mixer, Rate).AsSpan(Rate / 2));
        }

        Assert.InRange(Decibels(Late(100, 0.8f) / Late(100, 0)), -3, 3);
        Assert.True(Decibels(Late(8000, 0.8f) / Late(8000, 0)) < -20);
    }

    [Fact]
    public void ALongReverbIsAboutAsLoudAsAShortOne()
    {
        double Steady(float decay)
        {
            Mixer mixer = Playing(Noise(Rate));
            float[] dry = Left(Playing(Noise(Rate)), Rate * 4);
            WithReverb(mixer, new Reverb { Decay = decay, Damping = 0, Level = 1 });
            float[] wet = Left(mixer, Rate * 4);
            for (int i = 0; i < wet.Length; i++)
            {
                wet[i] -= dry[i];
            }

            return Decibels(Level(wet.AsSpan(Rate * 3)) / Level(dry.AsSpan(Rate * 3)));
        }

        // The clip loops each second, so its pitches line up with some echoes and not others: a wide allowance.
        Assert.InRange(Steady(0.5f), -3, 3);
        Assert.InRange(Steady(4), -3, 3);
    }

    [Fact]
    public void ARungOutReverbIsSilentAndWakesForTheNextSound()
    {
        Mixer mixer = Playing(Noise(4800), loop: false);
        WithReverb(mixer, Reverb.Room);
        Left(mixer, Rate * 3);
        Assert.All(Left(mixer, 480), sample => Assert.Equal(0f, sample));

        mixer.Start(Sound(Noise(4800), loop: false));

        Assert.True(Level(Left(mixer, 9600).AsSpan(4800)) > 0.001);
    }

    [Fact]
    public void ASoundCanStayOutOfTheReverb()
    {
        float[] noise = Noise(9600);
        var mixer = TestMixer.Make();
        VoiceStart dry = Sound(noise);
        dry.Reverb = 0;
        mixer.Start(dry);
        WithReverb(mixer, Reverb.Cave);

        Assert.Equal(noise, Left(mixer, 9600));
    }

    /// <summary>
    /// A low-pass at 800 Hz is 3 dB down there and passes 50 Hz, and a high-pass is the mirror of it. Treble at -12 dB is
    /// 0.2512 well above 4 kHz and 1 well below, and Middle at 6 dB is 1.9953 at 1 kHz.
    /// </summary>
    [Theory]
    [InlineData(800, 0, 0, 0, 0, 800, 0.7071)]
    [InlineData(800, 0, 0, 0, 0, 50, 1)]
    [InlineData(0, 800, 0, 0, 0, 800, 0.7071)]
    [InlineData(0, 800, 0, 0, 0, 16000, 1)]
    [InlineData(0, 0, 6, 0, 0, 10, 1.9953)]
    [InlineData(0, 0, 6, 0, 0, 5000, 1)]
    [InlineData(0, 0, 0, 6, 0, 1000, 1.9953)]
    [InlineData(0, 0, 0, 0, -12, 20000, 0.2512)]
    [InlineData(0, 0, 0, 0, -12, 100, 1)]
    public void EachEffectShapesTheChannel(float lowPass, float highPass, float bass, float middle, float treble, int hertz, double gain)
    {
        Mixer mixer = Playing(Tone(hertz));
        mixer.Buses.SetEffects(Channel.Effects, new ChannelEffects(lowPass, highPass, bass, middle, treble), 0);

        Assert.Equal(gain, Level(Left(mixer, Rate * 2).AsSpan(Rate)), 0.005);
    }

    [Fact]
    public void EffectsOnMasterReachEveryChannelAndTheEchoes()
    {
        Mixer mixer = Playing(Tone(8000));
        mixer.Start(Sound(Tone(8000), channel: Channel.Music));
        WithReverb(mixer, Reverb.Hall);
        mixer.Buses.SetEffects(Channel.Master, new ChannelEffects(LowPass: 200), 0);

        // 8 kHz is over five octaves above 200 Hz, so at least 60 dB down.
        Assert.True(Level(Left(mixer, Rate).AsSpan(Rate / 2)) < 0.004);
    }

    /// <summary>A 100 Hz tone changes by at most 2π·100 / 48000 = 0.0131 from one sample to the next.</summary>
    [Fact]
    public void EffectsComeAndGoWithNoClick()
    {
        Mixer mixer = Playing(Tone(100));
        var heard = new List<float>(Left(mixer, 4800));
        mixer.Buses.SetEffects(Channel.Effects, new ChannelEffects(LowPass: 300, Bass: -6), 4800);
        heard.AddRange(Left(mixer, 9600));
        mixer.Buses.SetEffects(Channel.Effects, default, 4800);
        heard.AddRange(Left(mixer, 9600));

        for (int i = 1; i < heard.Count; i++)
        {
            Assert.InRange(MathF.Abs(heard[i] - heard[i - 1]), 0, 0.0135f);
        }

        Assert.Equal(Tone(100)[23520..24000], heard.ToArray()[^480..]);
    }

    [Fact]
    public void TheBlockSizeDoesNotChangeEffectsReverbOrDynamics()
    {
        float[] Mixed(int block)
        {
            Mixer mixer = Playing(Noise(4800), loop: false);
            WithReverb(mixer, Reverb.Room);
            mixer.Buses.Dynamics.SetCompressor(new Compressor { Threshold = -30 });
            mixer.Buses.Dynamics.SetCeiling(0.2f);
            var heard = new List<float>(Left(mixer, 960, block));
            mixer.Buses.SetEffects(Channel.Effects, new ChannelEffects(LowPass: 1000, HighPass: 100, Treble: 3), 2000);
            mixer.Buses.SetSend(Channel.Effects, 0, 0.3f, 1000);
            mixer.Buses.SetEffects(Channel.Master, new ChannelEffects(Middle: -4), 700);
            heard.AddRange(Left(mixer, 9600, block));
            return [.. heard];
        }

        float[] whole = Mixed(9600);

        Assert.Equal(whole, Mixed(480));
        Assert.Equal(whole, Mixed(7));
    }

    [Fact]
    public void TheLimiterKeepsEverySampleUnderTheCeiling()
    {
        var mixer = TestMixer.Make();
        for (int i = 0; i < 8; i++)
        {
            mixer.Start(Sound(Tone(100 + 37 * i)));
        }

        mixer.Buses.Dynamics.SetCeiling(0.9f);
        float[] left = Left(mixer, Rate);

        Assert.Equal(0.9f, left.Max(MathF.Abs), 1e-4f);
        Assert.All(left, sample => Assert.True(MathF.Abs(sample) <= 0.9f));
    }

    [Fact]
    public void TheLimiterLeavesWhatIsUnderTheCeilingBitForBitAndComesBackAfterAPeak()
    {
        float[] tone = Tone(100, peak: 0.8f);
        Mixer mixer = Playing(tone);
        mixer.Buses.Dynamics.SetCeiling(0.9f);
        Assert.Equal(tone[..9600], Left(mixer, 9600));

        // Twice as loud as the ceiling allows for a moment, then alone again. It's back within 0.15 s.
        int peak = mixer.Start(Sound(Tone(100)));
        Assert.All(Left(mixer, 4800), sample => Assert.True(MathF.Abs(sample) <= 0.9f));
        mixer.Stop(peak, 0);
        Left(mixer, 9600);

        Assert.Equal(tone[24000..28800], Left(mixer, 4800));
    }

    /// <summary>
    /// A tone at full scale is 20 dB over a threshold of -20 dB. At a ratio of 4 a quarter of that is left, so it comes
    /// down 15 dB, to 0.17783. With 6 dB of gain it's 9 dB down, 0.35481.
    /// </summary>
    [Theory]
    [InlineData(0, 0.17783)]
    [InlineData(6, 0.35481)]
    public void TheCompressorTurnsDownWhatIsOverTheThreshold(float gain, double level)
    {
        Mixer mixer = Playing(Tone(1000));
        mixer.Buses.Dynamics.SetCompressor(new Compressor { Threshold = -20, Ratio = 4, Attack = 0.001f, Release = 1, Gain = gain });

        Assert.Equal(level, Level(Left(mixer, Rate).AsSpan(Rate / 2)), 0.002);
    }

    [Fact]
    public void TheCompressorLeavesWhatIsUnderTheThresholdBitForBit()
    {
        float[] tone = Tone(1000, peak: 0.05f);
        Mixer mixer = Playing(tone);
        mixer.Buses.Dynamics.SetCompressor(new Compressor { Threshold = -20 });

        Assert.Equal(tone[..9600], Left(mixer, 9600));
    }

    [Fact]
    public void MixingWithEverythingOnAllocatesNothing()
    {
        Mixer mixer = Playing(Noise(Rate));
        WithReverb(mixer, Reverb.Cave);
        mixer.Buses.Dynamics.SetCompressor(new Compressor());
        mixer.Buses.Dynamics.SetCeiling(0.5f);
        var stereo = new float[1024];
        mixer.Mix(stereo);

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++)
        {
            mixer.Buses.SetEffects(Channel.Effects, new ChannelEffects(LowPass: 500 + i * 10, Bass: 2), 480);
            mixer.Mix(stereo);
        }

        Assert.Equal(before, GC.GetAllocatedBytesForCurrentThread());
    }
}
