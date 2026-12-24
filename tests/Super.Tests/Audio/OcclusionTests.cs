using System.Numerics;
using Super.Testing;

namespace Super.Tests.Audio;

/// <summary>
/// Muffling, heard in the mixed output. The sounds are tones straight ahead at full volume, so a clear one plays at
/// cos 45° = 0.7071 on each side. A fully blocked one goes through a two-pole Butterworth low-pass at 800 Hz and 9 dB
/// down, a gain of 10^(-9/20) = 0.35481.
/// </summary>
public class OcclusionTests
{
    private const float Side = 0.70710677f;
    private const float Down = 0.35481f;
    private const int Glide = 7200;

    private static readonly Vector3 Ahead = new(0, 0, -1);

    private sealed class Walls : IAudioOcclusion
    {
        public float Blocked { get; set; }

        public List<(Vector3 Listener, Vector3 Source)> Asked { get; } = [];

        public float Occlusion(Vector3 listener, Vector3 source)
        {
            Asked.Add((listener, source));
            return Blocked;
        }
    }

    /// <summary>A second of a sine, which loops without a seam for a whole number of hertz.</summary>
    private static SoundClip Tone(int hertz)
    {
        var samples = new float[Mixer.SampleRate];
        for (int i = 0; i < samples.Length; i++)
        {
            samples[i] = MathF.Sin(2 * MathF.PI * hertz * i / Mixer.SampleRate);
        }

        return SoundClip.Read("tone.wav", TestWav.Make(Mixer.SampleRate, 1, samples, asFloat: true));
    }

    private static SoundPath Path(float blocked)
    {
        var path = new SoundPath();
        path.Take(-1, Ahead, 50, 1);
        path.Blocked = blocked;
        return path;
    }

    private static Mixer Playing(SoundClip clip, SoundPath? path)
    {
        var mixer = TestMixer.Make();
        mixer.Start(new VoiceStart { Clip = clip, Channel = Channel.Effects, Loop = true, Position = Ahead, Path = path });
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

    /// <summary>How loud the steady part of a tone is: its RMS as the peak of a sine.</summary>
    private static double Level(ReadOnlySpan<float> samples)
    {
        double sum = 0;
        foreach (float sample in samples)
        {
            sum += (double)sample * sample;
        }

        return Math.Sqrt(2 * sum / samples.Length);
    }

    /// <summary>Every sample is the clip's own times the pan's gain, as it was before anything could be muffled.</summary>
    [Fact]
    public void AClearSoundIsBitForBitUnchanged()
    {
        float side = Spatial.EqualPower(0).Left;

        float[] left = Left(Playing(Tone(1000), Path(0)), 9600);

        for (int i = 0; i < left.Length; i++)
        {
            Assert.Equal(MathF.Sin(2 * MathF.PI * 1000 * i / Mixer.SampleRate) * side, left[i]);
        }
    }

    /// <summary>
    /// With f far below half the sample rate, the filter's gain is 1 / sqrt(1 + (f / 800)^4). At 100 Hz that's 1, at
    /// 800 Hz 0.7071 and at 3200 Hz 1 / sqrt(257) = 0.0624. The bilinear transform bends the top one a little, to 0.0605.
    /// </summary>
    [Theory]
    [InlineData(100, 0.9999)]
    [InlineData(800, 0.7071)]
    [InlineData(3200, 0.0605)]
    public void AFullyBlockedSoundLosesItsHighsAndNineDecibels(int hertz, double filter)
    {
        float[] left = Left(Playing(Tone(hertz), Path(1)), Mixer.SampleRate);

        Assert.Equal(Side * Down * filter, Level(left.AsSpan(24000)), 2e-4);
    }

    [Fact]
    public void TheCutoffAndTheDropAreTheGames()
    {
        Mixer mixer = Playing(Tone(400), Path(1));
        mixer.Listening.Blocked = new BlockedSound(400, -6);

        // -6 dB is a gain of 0.50119, and a Butterworth filter is 3 dB down at its cutoff.
        Assert.Equal(Side * 0.50119 * 0.70711, Level(Left(mixer, Mixer.SampleRate).AsSpan(24000)), 2e-4);
    }

    /// <summary>
    /// A 100 Hz tone changes by at most 2π·100 / 48000 × 0.7071 = 0.00926 from one sample to the next. A gain that
    /// stepped would jump further than that.
    /// </summary>
    [Fact]
    public void GettingBlockedAndClearAgainGlidesWithNoClick()
    {
        SoundPath path = Path(0);
        Mixer mixer = Playing(Tone(100), path);
        var heard = new List<float>(Left(mixer, 4800));
        path.Blocked = 1;
        heard.AddRange(Left(mixer, 14400));
        path.Blocked = 0;
        heard.AddRange(Left(mixer, 14400));

        float largest = 0;
        for (int i = 1; i < heard.Count; i++)
        {
            largest = MathF.Max(largest, MathF.Abs(heard[i] - heard[i - 1]));
        }

        Assert.InRange(largest, 0.009f, 0.0095f);
        Assert.Equal(Side * Down, Level(heard.ToArray().AsSpan(14400, 4800)), 1e-3);
        Assert.Equal(Side, Level(heard.ToArray().AsSpan(28800, 4800)), 1e-3);
    }

    [Fact]
    public void TheGlideTakesFifteenHundredthsOfASecond()
    {
        SoundPath path = Path(0);
        Mixer mixer = Playing(Tone(100), path);
        path.Blocked = 1;
        var playing = new PlayingSound[1];

        Left(mixer, Glide / 2);
        mixer.Snapshot(playing);
        Assert.Equal(0.5f, playing[0].Occlusion, 1e-5f);

        // Half way in decibels: -4.5 dB is 0.59566.
        Assert.Equal(0.59566f, playing[0].Gain, 1e-4f);

        Left(mixer, Glide / 2);
        mixer.Snapshot(playing);
        Assert.Equal(1f, playing[0].Occlusion);
        Assert.Equal(Down, playing[0].Gain, 1e-4f);
    }

    [Fact]
    public void TheBlockSizeDoesNotChangeTheMix()
    {
        float[] Mixed(int block)
        {
            SoundPath path = Path(0.25f);
            Mixer mixer = Playing(Tone(1000), path);
            var heard = new List<float>(Left(mixer, 4800, block));
            path.Blocked = 1;
            heard.AddRange(Left(mixer, 9600, block));
            return [.. heard];
        }

        float[] whole = Mixed(4800);

        Assert.Equal(whole, Mixed(480));
        Assert.Equal(whole, Mixed(7));
    }

    [Fact]
    public void MufflingAllocatesNothing()
    {
        SoundPath path = Path(0);
        Mixer mixer = Playing(Tone(1000), path);
        var stereo = new float[1024];
        mixer.Mix(stereo);

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++)
        {
            path.Blocked = i % 20 < 10 ? 1 : 0;
            mixer.Mix(stereo);
        }

        Assert.Equal(before, GC.GetAllocatedBytesForCurrentThread());
    }

    private static readonly Camera Ear = new(Vector3.Zero, -Vector3.UnitZ, 1f);

    [Fact]
    public void ASoundBehindAWallStartsMuffled()
    {
        (Super.Audio audio, Content content) = SteadyWav.AudioWithBang();
        var walls = new Walls { Blocked = 1 };
        audio.Occlude(walls, cutoff: 500, decibels: -6);

        audio.Play(content.Sounds.Sound("bang.wav"), at: new Vector3(0, 0, -2));
        audio.EndFrame(Ear, 1, 0);

        PlayingSound bang = Assert.Single(audio.Device.Playing);
        Assert.Equal(1f, bang.Occlusion);
        Assert.Equal(0.50119f, bang.Gain, 1e-4f);
        Assert.Equal((Vector3.Zero, new Vector3(0, 0, -2)), Assert.Single(walls.Asked));
    }

    [Fact]
    public void ASoundsOwnOcclusionScalesTheGamesAnswer()
    {
        (Super.Audio audio, Content content) = SteadyWav.AudioWithBang();
        audio.Occlude(new Walls { Blocked = 0.5f });
        SoundRef bang = content.Sounds.Sound("bang.wav");

        audio.Play(bang, at: Ahead, occlusion: 0.5f);
        audio.Play(bang, at: Ahead, occlusion: 0);
        audio.EndFrame(Ear, 1, 0);

        Assert.Equal([0, 0.25f], audio.Device.Playing.Select(sound => sound.Occlusion).Order());
    }

    [Fact]
    public void FlatSoundsAndMusicAreNeverAskedAbout()
    {
        (Super.Audio audio, Content content) = SteadyWav.AudioWithBang();
        var walls = new Walls { Blocked = 1 };
        audio.Occlude(walls);
        audio.Play(content.Sounds.Sound("bang.wav"));
        audio.Music(content.Sounds.Sound("bang.wav"));
        audio.EndFrame(Ear, 1, 0);

        Assert.Empty(walls.Asked);
        Assert.Equal([0, 0], audio.Device.Playing.Select(sound => sound.Occlusion));
    }

    [Fact]
    public void TheGameIsAskedTenTimesASecondWhileASoundPlaysWithinReach()
    {
        (Super.Audio audio, Content content) = SteadyWav.AudioWithBang();
        var walls = new Walls();
        audio.Occlude(walls);
        int loop = audio.Loops.Start(new SoundLoop { Clip = content.Sounds.Sound("bang.wav"), Channel = Channel.Effects, At = Ahead, Far = 10 });

        // A frame every 1/64 s, which floating point holds exactly: asked at 0, then every 7th frame (0.109 s).
        double now = 0;
        void Frames(int count)
        {
            for (int i = 0; i < count; i++)
            {
                audio.EndFrame(Ear, 1, now);
                audio.Advance(1f / 64);
                now += 1.0 / 64;
            }
        }

        Frames(64);
        Assert.Equal(10, walls.Asked.Count);

        audio.Loops.Move(loop, new Vector3(0, 0, -20), Vector3.Zero, 0);
        walls.Asked.Clear();
        Frames(64);
        Assert.Empty(walls.Asked);

        // Back within reach it's asked at once, about where it is now.
        audio.Loops.Move(loop, new Vector3(0, 0, -5), Vector3.Zero, 0);
        Frames(1);
        Assert.Equal((Vector3.Zero, new Vector3(0, 0, -5)), Assert.Single(walls.Asked));

        audio.Loops.Stop(loop);
        Frames(32);
        walls.Asked.Clear();
        Frames(32);
        Assert.Empty(walls.Asked);
    }

    [Fact]
    public void ALoopNoLongerPlayingDoesNotMoveTheSoundThatTookItsPath()
    {
        (Super.Audio audio, Content content) = SteadyWav.AudioWithBang();
        var walls = new Walls();
        SoundRef bang = content.Sounds.Sound("bang.wav");
        int loop = audio.Loops.Start(new SoundLoop { Clip = bang, Channel = Channel.Effects, At = Ahead, Volume = 0 });
        audio.EndFrame(Ear, 1, 0);
        audio.Advance(0.01f);

        // 64 louder sounds cut the loop, whose id the game still holds.
        for (int i = 0; i < Mixer.MaxVoices; i++)
        {
            audio.Play(bang, at: Ahead);
        }

        audio.EndFrame(Ear, 1, 0.01);
        audio.Advance(0.01f);
        Assert.True(audio.Loops.WasDropped(loop));

        // The frame's end finds the loop's path free, and the next sound takes it.
        audio.EndFrame(Ear, 1, 0.02);
        audio.Play(bang, at: Ahead);

        audio.Loops.Move(loop, new Vector3(9, 0, 0), Vector3.Zero, 0);
        audio.Occlude(walls);
        audio.EndFrame(Ear, 1, 0.03);

        Assert.Equal(Mixer.MaxVoices + 1, walls.Asked.Count);
        Assert.All(walls.Asked, asked => Assert.Equal(Ahead, asked.Source));
    }

    [Fact]
    public void OccludeWithNullClearsEverySound()
    {
        (Super.Audio audio, Content content) = SteadyWav.AudioWithBang();
        audio.Occlude(new Walls { Blocked = 1 });
        audio.Play(content.Sounds.Sound("bang.wav"), at: Ahead);
        audio.EndFrame(Ear, 1, 0);
        audio.Advance(0.2f);
        Assert.Equal(1f, Assert.Single(audio.Device.Playing).Occlusion);

        audio.Occlude(null);
        audio.EndFrame(Ear, 1, 0.2);
        audio.Advance(0.2f);

        Assert.Equal(0f, Assert.Single(audio.Device.Playing).Occlusion);
    }

    [Theory]
    [InlineData(-0.1f)]
    [InlineData(1.5f)]
    [InlineData(float.NaN)]
    public void AnAnswerOutsideRangeExplains(float blocked)
    {
        (Super.Audio audio, Content content) = SteadyWav.AudioWithBang();
        audio.Occlude(new Walls { Blocked = blocked });
        audio.Play(content.Sounds.Sound("bang.wav"), at: Ahead);

        var problem = Assert.Throws<InvalidOperationException>(() => audio.EndFrame(Ear, 1, 0));

        Assert.Contains("Walls.Occlusion gave", problem.Message);
        Assert.Contains("must be from 0 (clear) to 1 (fully blocked)", problem.Message);
    }

    [Theory]
    [InlineData(10f, -9f, "cutoff", "cutoff must be from 20 to 20000 hertz.")]
    [InlineData(30000f, -9f, "cutoff", "cutoff must be from 20 to 20000 hertz.")]
    [InlineData(800f, 1f, "decibels", "decibels must be a number of 0 or below.")]
    public void OccludeRefusesBadAmounts(float cutoff, float decibels, string param, string message)
    {
        (Super.Audio audio, _) = SteadyWav.AudioWithBang();

        var problem = Assert.Throws<ArgumentOutOfRangeException>(() => audio.Occlude(null, cutoff, decibels));

        Assert.Equal(param, problem.ParamName);
        Assert.StartsWith(message, problem.Message);
    }

    [Fact]
    public void PlayRefusesAnOcclusionAboveOne()
    {
        (Super.Audio audio, Content content) = SteadyWav.AudioWithBang();
        SoundRef bang = content.Sounds.Sound("bang.wav");

        var problem = Assert.Throws<ArgumentOutOfRangeException>(() => audio.Play(bang, at: Ahead, occlusion: 1.5f));

        Assert.Equal("occlusion", problem.ParamName);
        Assert.StartsWith("occlusion must be from 0 to 1.", problem.Message);
    }
}
