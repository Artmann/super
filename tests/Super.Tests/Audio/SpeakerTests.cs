using System.Buffers.Binary;
using System.Numerics;
using Super.Testing;
using AudioService = Super.Audio;

namespace Super.Tests.Audio;

/// <summary>
/// Sound for more than two speakers and for headphones. The listener stands at the origin facing -Z, so +X is to the
/// right and +Z behind. Channels go front left, front right, centre, subwoofer, back left, back right, side left, side
/// right.
/// </summary>
public class SpeakerTests
{
    private const int Rate = Mixer.SampleRate;

    // cos 45°: two speakers sharing a sound evenly.
    private const float Even = 0.70711f;

    private static readonly Vector3 Ahead = new(0, 0, -1);
    private static readonly Vector3 Behind = new(0, 0, 1);
    private static readonly Vector3 Right = new(1, 0, 0);
    private static readonly Vector3 Left = new(-1, 0, 0);

    private static SpeakerLayout Layout(Speakers speakers) => SpeakerLayout.For(speakers, SpeakerLayout.Stereo);

    private static SoundClip Clip(float[] samples, int channels = 1) =>
        SoundClip.Read("sound.wav", TestWav.Make(Rate, channels, samples, asFloat: true));

    private static SoundClip Steady(float value) => Clip([.. Enumerable.Repeat(value, Rate)]);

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

    private static Mixer Playing(SoundClip clip, Vector3? at)
    {
        var mixer = TestMixer.Make();
        mixer.Start(new VoiceStart { Clip = clip, Channel = Channel.Effects, Loop = true, Position = at });
        return mixer;
    }

    private static float[] Mix(Mixer mixer, SpeakerLayout layout, int frames)
    {
        var samples = new float[frames * layout.Channels];
        mixer.Mix(samples, layout);
        return samples;
    }

    /// <summary>One channel of interleaved samples.</summary>
    private static float[] Channels(float[] samples, int channels, int channel) =>
        [.. Enumerable.Range(0, samples.Length / channels).Select(frame => samples[frame * channels + channel])];

    private static double Power(float[] samples) => samples.Sum(sample => (double)sample * sample) / samples.Length;

    private static void AssertGains(float[] expected, ReadOnlySpan<float> actual)
    {
        Assert.Equal(expected.Length, actual.Length);
        for (int i = 0; i < expected.Length; i++)
        {
            Assert.True(MathF.Abs(expected[i] - actual[i]) < 1e-4f, $"Channel {i} is {actual[i]}, not {expected[i]}.");
        }
    }

    [Fact]
    public void ASourceStraightBehindComesFromTheTwoBackSpeakersOf51()
    {
        // The back speakers are at 110° each side, so behind is half way between them, and each has cos 45° of it.
        Mixer mixer = Playing(Steady(0.5f), Behind);

        float[] mixed = Mix(mixer, SpeakerLayout.Surround51, 64);

        AssertGains([0, 0, 0, 0, 0.35355f, 0.35355f], mixed.AsSpan(63 * 6, 6));
    }

    // Straight to the right in 5.1 is 60° past the front right speaker (30°) and 20° short of the back right one (110°).
    // The gains go as sin 20° to sin 60°: 0.34202 and 0.86603, over their length of 0.93112.
    [Theory]
    [InlineData(Speakers.Surround51, 0f, new[] { 0, 0, 1f, 0, 0, 0 })]
    [InlineData(Speakers.Surround51, 90f, new[] { 0, 0.36732f, 0, 0, 0, 0.93009f })]
    [InlineData(Speakers.Surround51, -90f, new[] { 0.36732f, 0, 0, 0, 0.93009f, 0 })]
    [InlineData(Speakers.Surround51, 15f, new[] { 0, Even, Even, 0, 0, 0 })]
    [InlineData(Speakers.Quad, 0f, new[] { Even, Even, 0, 0 })]
    [InlineData(Speakers.Quad, 90f, new[] { 0, Even, 0, Even })]
    [InlineData(Speakers.Quad, 180f, new[] { 0, 0, Even, Even })]
    [InlineData(Speakers.Surround71, 90f, new[] { 0, 0, 0, 0, 0, 0, 0, 1f })]
    [InlineData(Speakers.Surround71, 180f, new[] { 0, 0, 0, 0, Even, Even, 0, 0 })]
    [InlineData(Speakers.Surround71, -120f, new[] { 0, 0, 0, 0, Even, 0, Even, 0 })]
    public void ASourceIsSharedByTheTwoSpeakersItIsBetween(Speakers speakers, float degrees, float[] expected)
    {
        SpeakerLayout layout = Layout(speakers);
        var gains = new float[layout.Channels];
        (float sin, float cos) = MathF.SinCos(degrees * MathF.PI / 180);

        layout.Pan(new Vector3(sin, 0, -cos) * 7, gains);

        AssertGains(expected, gains);
    }

    [Theory]
    [InlineData(Speakers.Quad)]
    [InlineData(Speakers.Surround51)]
    [InlineData(Speakers.Surround71)]
    public void ASourceIsAsLoudEverywhereRoundAndOverTheListener(Speakers speakers)
    {
        SpeakerLayout layout = Layout(speakers);
        var gains = new float[layout.Channels];
        for (int height = -90; height <= 90; height += 15)
        {
            for (int degrees = -180; degrees <= 180; degrees++)
            {
                (float sin, float cos) = MathF.SinCos(degrees * MathF.PI / 180);
                (float up, float across) = MathF.SinCos(height * MathF.PI / 180);
                layout.Pan(new Vector3(sin * across, up, -cos * across), gains);

                float power = gains.Sum(gain => gain * gain);
                Assert.True(MathF.Abs(power - 1) < 1e-4f, $"The power is {power} at {degrees}° and {height}° up.");
            }
        }
    }

    [Fact]
    public void ASourceOverheadComesFromEverySpeakerButTheSubwoofer()
    {
        var gains = new float[6];

        SpeakerLayout.Surround51.Pan(Vector3.UnitY, gains);

        // Five speakers with a fifth of the power each: 1 / √5.
        AssertGains([0.44721f, 0.44721f, 0.44721f, 0, 0.44721f, 0.44721f], gains);
    }

    [Fact]
    public void AFlatSoundKeepsToTheTwoFrontSpeakers()
    {
        Mixer mixer = Playing(Clip([.. Enumerable.Repeat(new[] { 0.25f, 0.5f }, 1000).SelectMany(pair => pair)], channels: 2), at: null);

        float[] mixed = Mix(mixer, SpeakerLayout.Surround71, 64);

        Assert.Equal([0.25f, 0.5f, 0, 0, 0, 0, 0, 0], mixed[(63 * 8)..]);
    }

    [Fact]
    public void WhereASourceIsFollowsHowTheListenerTurns()
    {
        Mixer mixer = Playing(Steady(0.5f), Right);

        // Facing +X and a little down, the source is straight ahead but for the tilt.
        mixer.Listening.SetListener(Vector3.Zero, new Vector3(1, -0.2f, 0));
        float[] mixed = Mix(mixer, SpeakerLayout.Surround51, 64);

        AssertGains([0, 0, 0.5f, 0, 0, 0], mixed.AsSpan(63 * 6, 6));
    }

    [Theory]
    [InlineData(Speakers.Quad)]
    [InlineData(Speakers.Surround51)]
    [InlineData(Speakers.Surround71)]
    public void ACentredSourceFoldsToTheSameOnBothSides(Speakers speakers)
    {
        SpeakerLayout layout = Layout(speakers);
        foreach (Vector3 at in new[] { Ahead, Behind })
        {
            float[] mixed = Mix(Playing(Steady(0.5f), at), layout, 64);

            (float left, float right) = layout.Fold(mixed.AsSpan(63 * layout.Channels));

            Assert.True(left > 0.2f, $"The left side is {left}.");
            Assert.Equal(left, right, 1e-6f);
        }
    }

    [Fact]
    public void FoldingPutsTheCentreOnBothSidesAndTheBackOnTheirOwn()
    {
        // 0.1 + 0.70711 × (0.4 + 0.2) and 0.3 + 0.70711 × (0.4 + 0.8). The subwoofer's 9 is left out.
        (float left, float right) = SpeakerLayout.Surround51.Fold([0.1f, 0.3f, 0.4f, 9, 0.2f, 0.8f]);

        Assert.Equal(0.52426f, left, 1e-4f);
        Assert.Equal(1.14853f, right, 1e-4f);
    }

    [Fact]
    public void EchoesComeFromBehindTooAndAreNoLouderForIt()
    {
        double[] PowerOf(SpeakerLayout layout)
        {
            Mixer mixer = Playing(Clip(Noise(Rate)), at: null);
            mixer.Buses.SetReverb(0, new Reverb { Decay = 1, Level = 1, PreDelay = 0 }, new ReverbUnit());
            mixer.Buses.SetSend(Channel.Effects, 0, 1, 0);
            mixer.Mix(new float[Rate * layout.Channels], layout);

            // Stopped, so all that's left is the echoes.
            mixer.StopAll();
            float[] tail = Mix(mixer, layout, 4800);
            return [.. Enumerable.Range(0, layout.Channels).Select(channel => Power(Channels(tail, layout.Channels, channel)))];
        }

        double[] stereo = PowerOf(SpeakerLayout.Stereo);
        double[] surround = PowerOf(SpeakerLayout.Surround51);

        Assert.Equal(0, surround[2]);
        Assert.Equal(0, surround[3]);
        Assert.InRange(surround[4] / surround[0], 0.5, 2);
        Assert.InRange(surround[5] / surround[1], 0.5, 2);
        Assert.InRange(surround.Sum() / stereo.Sum(), 0.7, 1.4);
    }

    [Fact]
    public void TheLimiterTurnsEverySpeakerDownTogether()
    {
        Mixer mixer = Playing(Steady(1), Behind);
        mixer.Start(new VoiceStart { Clip = Steady(0.1f), Channel = Channel.Effects, Loop = true });
        mixer.Buses.Dynamics.SetCeiling(0.35355f);

        float[] mixed = Mix(mixer, SpeakerLayout.Surround51, 64);

        // The back speakers' 0.70711 comes down to the ceiling, half, and the front's 0.1 with it.
        AssertGains([0.05f, 0.05f, 0, 0, 0.35355f, 0.35355f], mixed.AsSpan(63 * 6, 6));
    }

    [Fact]
    public void InHeadphonesASoundOnTheRightReachesTheRightEarFirstAndLoudest()
    {
        float[] mixed = Mix(Playing(Clip(Noise(Rate)), Right), SpeakerLayout.Headphones, Rate / 2);
        float[] left = Channels(mixed, 2, 0);
        float[] right = Channels(mixed, 2, 1);

        // The head shades the far ear by several decibels over all pitches.
        Assert.True(Power(right) > Power(left) * 3, $"The right ear has {Power(right)} and the left {Power(left)}.");

        // Sound takes about 0.65 ms, 31 frames, to get round a head.
        int late = Enumerable.Range(-60, 121).MaxBy(shift =>
            Enumerable.Range(100, 20000).Sum(i => (double)right[i] * left[i + shift]));
        Assert.InRange(late, 24, 40);
    }

    [Fact]
    public void InHeadphonesLeftIsTheMirrorImageOfRight()
    {
        float[] right = Mix(Playing(Clip(Noise(4800)), Right), SpeakerLayout.Headphones, 4800);
        float[] left = Mix(Playing(Clip(Noise(4800)), Left), SpeakerLayout.Headphones, 4800);

        Assert.Equal(Channels(right, 2, 0), Channels(left, 2, 1));
        Assert.Equal(Channels(right, 2, 1), Channels(left, 2, 0));
        Assert.NotEqual(Channels(right, 2, 0), Channels(right, 2, 1));
    }

    [Fact]
    public void InHeadphonesBehindAndAboveSoundUnlikeAhead()
    {
        double[] Bands(Vector3 at)
        {
            // The share of the power in 3 to 5 kHz and 7 to 10 kHz, where the outer ear tells front from back.
            float[] ear = Channels(Mix(Playing(Clip(Noise(Rate)), at), SpeakerLayout.Headphones, 4096), 2, 0)[1024..3072];
            double BandPower(int low, int high) => Enumerable.Range(low * 2048 / Rate, (high - low) * 2048 / Rate).Sum(bin =>
            {
                var sum = System.Numerics.Complex.Zero;
                for (int i = 0; i < ear.Length; i++)
                {
                    sum += ear[i] * System.Numerics.Complex.FromPolarCoordinates(1, -2 * Math.PI * bin * i / ear.Length);
                }

                return sum.Magnitude * sum.Magnitude;
            });
            return [BandPower(3000, 5000), BandPower(7000, 10000)];
        }

        double[] ahead = Bands(Ahead);
        double[] behind = Bands(Behind);
        double[] above = Bands(Vector3.UnitY);

        // More than 2 dB apart in at least one of them.
        Assert.True(Apart(ahead, behind) > 2, $"Behind is {Apart(ahead, behind)} dB from ahead.");
        Assert.True(Apart(ahead, above) > 2, $"Above is {Apart(ahead, above)} dB from ahead.");

        static double Apart(double[] a, double[] b) => a.Zip(b, (one, other) => Math.Abs(10 * Math.Log10(one / other))).Max();
    }

    [Fact]
    public void HeadphonesAreAboutAsLoudAsStereoAllTheWayRound()
    {
        double sum = 0;
        for (int degrees = 0; degrees < 360; degrees += 30)
        {
            (float sin, float cos) = MathF.SinCos(degrees * MathF.PI / 180);
            sum += Power(Mix(Playing(Clip(Noise(Rate)), new Vector3(sin, 0, -cos)), SpeakerLayout.Headphones, 4800));
        }

        double stereo = Power(Mix(Playing(Clip(Noise(Rate)), Ahead), SpeakerLayout.Stereo, 4800));
        Assert.InRange(10 * Math.Log10(sum / 12 / stereo), -3, 3);
    }

    [Fact]
    public void InHeadphonesAFlatSoundIsLeftAsItIs()
    {
        float[] noise = Noise(4800);

        float[] mixed = Mix(Playing(Clip(noise), at: null), SpeakerLayout.Headphones, 4800);

        Assert.Equal(noise, Channels(mixed, 2, 0));
        Assert.Equal(noise, Channels(mixed, 2, 1));
    }

    [Fact]
    public void InHeadphonesASoundMovesRoundTheHeadWithNoClick()
    {
        var tone = new float[Rate];
        for (int i = 0; i < Rate; i++)
        {
            tone[i] = 0.5f * MathF.Sin(2 * MathF.PI * 200 * i / Rate);
        }

        Mixer mixer = TestMixer.Make();
        int voice = mixer.Start(new VoiceStart { Clip = Clip(tone), Channel = Channel.Effects, Loop = true, Position = Left });
        var heard = new List<float>();
        for (int block = 0; block < 90; block++)
        {
            (float sin, float cos) = MathF.SinCos(block * 2 * MathF.PI / 180);
            mixer.SetPosition(voice, new Vector3(-cos, 0, -sin), Vector3.Zero, 0);
            heard.AddRange(Channels(Mix(mixer, SpeakerLayout.Headphones, 512), 2, 0));
        }

        // A 200 Hz tone at 0.5 moves by at most 0.5 × 2π × 200 / 48000 = 0.0131 a frame. The ear makes it no more than
        // twice as loud, and a click would be many times that. The first 100 frames are the sound starting.
        float steepest = heard.Skip(101).Zip(heard.Skip(100), (now, before) => MathF.Abs(now - before)).Max();
        Assert.InRange(steepest, 0.005f, 0.0262f);
    }

    // The table's first direction at each height is straight ahead, and the last one behind.
    [Fact]
    public void InHeadphonesASoundThatChangesSidesFadesOverTheBlock()
    {
        // A steady 1 is heard at a steady level from each side, so the only change is the one between them.
        var head = new HeadFilter();
        float[] From(Vector3 at)
        {
            var stereo = new float[960];
            head.Start(voice: 1, 480).Fill(1);
            head.Finish(HeadModel.Nearest(at), stereo);
            return Channels(stereo, 2, 0);
        }

        From(Right);
        float before = From(Right)[^1];
        float[] fade = From(-Right);
        float after = From(-Right)[^1];

        float change = after - before;
        Assert.True(MathF.Abs(change) > 0.01f, $"Both sides sound the same: {before} and {after}.");
        Assert.Equal(before + change / 480, fade[0], 1e-4f);
        Assert.Equal(before + change / 2, fade[239], 1e-4f);
        Assert.Equal(after, fade[^1], 1e-4f);
    }

    [Fact]
    public void InHeadphonesANewSoundHearsNothingOfTheOneBeforeIt()
    {
        var head = new HeadFilter();
        head.Start(voice: 1, 480).Fill(1);
        head.Finish(HeadModel.Nearest(Ahead), new float[960]);

        float[] Next(int voice)
        {
            var stereo = new float[960];
            head.Start(voice, 480);
            head.Finish(HeadModel.Nearest(Ahead), stereo);
            return stereo;
        }

        Assert.All(Next(voice: 2), sample => Assert.Equal(0, sample));
        head.Start(voice: 2, 480).Fill(1);
        head.Finish(HeadModel.Nearest(Ahead), new float[960]);
        Assert.Contains(Next(voice: 2), sample => sample != 0);
    }

    [Fact]
    public void TheNearestMeasuredDirectionIsFoundOnEitherSide()
    {
        // At ear height there are 72 directions round, 5° apart, 37 of them on the right side. Below it are the rows of
        // 56, 60, 72 and 72, with 29, 31, 37 and 37 on the right.
        const int EarHeight = 29 + 31 + 37 + 37;
        Assert.Equal(EarHeight, HeadModel.Nearest(Ahead));
        Assert.Equal(EarHeight + 18, HeadModel.Nearest(Right));
        Assert.Equal(~(EarHeight + 18), HeadModel.Nearest(Left));
        Assert.Equal(EarHeight + 36, HeadModel.Nearest(Behind));

        // The file has 368 directions, and the last is straight up.
        Assert.Equal(367, HeadModel.Nearest(Vector3.UnitY));
        Assert.Equal(0, HeadModel.Nearest(new Vector3(0, -1, -0.01f)));
    }

    [Theory]
    [InlineData(Speakers.Headphones)]
    [InlineData(Speakers.Surround71)]
    public void MixingForMoreSpeakersOrHeadphonesAllocatesNothing(Speakers speakers)
    {
        SpeakerLayout layout = Layout(speakers);
        Mixer mixer = Playing(Clip(Noise(Rate)), Right);
        mixer.Buses.SetReverb(0, Reverb.Cave, new ReverbUnit());
        mixer.Buses.SetSend(Channel.Effects, 0, 1, 0);
        mixer.Buses.SetEffects(Channel.Effects, new ChannelEffects(LowPass: 2000), 0);
        var samples = new float[512 * layout.Channels];
        mixer.Mix(samples, layout);

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++)
        {
            mixer.Mix(samples, layout);
        }

        Assert.Equal(before, GC.GetAllocatedBytesForCurrentThread());
    }

    /// <summary>Records a tenth of a second of a steady 0.5 straight behind the camera.</summary>
    private static byte[] RecordBehind(Speakers speakers, bool allSpeakers)
    {
        var content = new Content(new MemoryContent().Add("bang.wav", SteadyWav.Make(5)));
        var audio = new AudioService(content, seed: 1) { Mix = { Speakers = speakers, RecordsAllSpeakers = allSpeakers } };
        string path = Path.Combine(Path.GetTempPath(), $"super-speakers-{Guid.NewGuid():N}.wav");
        try
        {
            audio.Device.StartRecording(path);
            audio.Play(content.Sounds.Sound("bang.wav"), at: Behind);
            audio.EndFrame(new Camera { Position = Vector3.Zero, Target = -Vector3.UnitZ }, 1, 0);
            audio.Advance(0.1f);
            audio.Device.StopRecording();
            return File.ReadAllBytes(path);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void ARecordingIsStereoWhateverTheSpeakers()
    {
        byte[] wav = RecordBehind(Speakers.Surround51, allSpeakers: false);

        Assert.Equal(44 + 4800 * 2 * 4, wav.Length);
        Assert.Equal(2, BinaryPrimitives.ReadUInt16LittleEndian(wav.AsSpan(22)));

        // Each back speaker's 0.35355 goes to its own side at 0.70711.
        Assert.Equal(0.25f, BinaryPrimitives.ReadSingleLittleEndian(wav.AsSpan(wav.Length - 8)), 1e-4f);
        Assert.Equal(0.25f, BinaryPrimitives.ReadSingleLittleEndian(wav.AsSpan(wav.Length - 4)), 1e-4f);
    }

    [Fact]
    public void ARecordingOfAllSpeakersHasAChannelForEachAndSaysWhich()
    {
        byte[] wav = RecordBehind(Speakers.Surround51, allSpeakers: true);

        Assert.Equal(68 + 4800 * 6 * 4, wav.Length);
        Assert.Equal((uint)(wav.Length - 8), BinaryPrimitives.ReadUInt32LittleEndian(wav.AsSpan(4)));
        Assert.Equal(0xFFFE, BinaryPrimitives.ReadUInt16LittleEndian(wav.AsSpan(20)));
        Assert.Equal(6, BinaryPrimitives.ReadUInt16LittleEndian(wav.AsSpan(22)));

        // Front left and right, centre, subwoofer, back left and right: the six lowest bits.
        Assert.Equal(0b111111u, BinaryPrimitives.ReadUInt32LittleEndian(wav.AsSpan(40)));
        Assert.Equal((uint)(4800 * 6 * 4), BinaryPrimitives.ReadUInt32LittleEndian(wav.AsSpan(64)));
        var last = new float[6];
        for (int i = 0; i < 6; i++)
        {
            last[i] = BinaryPrimitives.ReadSingleLittleEndian(wav.AsSpan(wav.Length - 24 + i * 4));
        }

        AssertGains([0, 0, 0, 0, 0.35355f, 0.35355f], last);
    }

    /// <summary>Speakers set up as 5.1 that take one block a pass.</summary>
    private sealed class SurroundSpeakers : IAudioSink
    {
        public List<int> Blocks { get; } = [];

        public SpeakerLayout Use(Speakers chosen) => SpeakerLayout.For(chosen, SpeakerLayout.Surround51);

        public int Free() => 1;

        public void Queue(ReadOnlySpan<float> samples) => Blocks.Add(samples.Length);

        public void KeepPlaying()
        {
        }

        public void Dispose()
        {
        }
    }

    [Fact]
    public void ADevicesOwnSpeakersAreUsedUntilThePlayerChooses()
    {
        var audio = new AudioService(new Content(new MemoryContent()), seed: 1);
        var speakers = new SurroundSpeakers();
        var fill = new SinkFill(audio.Device.Mixing, speakers, TextWriter.Null);

        fill.Pass();
        audio.Mix.Speakers = Speakers.Quad;
        fill.Pass();
        audio.Mix.Speakers = Speakers.Auto;
        fill.Pass();

        Assert.Equal([512 * 6, 512 * 4, 512 * 6], speakers.Blocks);
    }

    /// <summary>A browser's two channels, empty at first.</summary>
    private sealed class PageSpeakers : IPumpedSink
    {
        public List<float> Heard { get; } = [];

        public int Queued => Heard.Count / 2;

        public void Queue(ReadOnlySpan<float> stereo) => Heard.AddRange(stereo);

        public void KeepPlaying()
        {
        }

        public void Dispose()
        {
        }
    }

    [Fact]
    public void ABrowserPlaysHeadphonesAndTakesSurroundAsStereo()
    {
        float[] Heard(Speakers speakers)
        {
            (AudioService audio, Content content) = SteadyWav.AudioWithBang();
            var page = new PageSpeakers();
            audio.Device.UseOutput(page, TextWriter.Null);
            audio.Mix.Speakers = speakers;
            audio.Play(content.Sounds.Sound("bang.wav"), at: Right);
            audio.EndFrame(new Camera { Position = Vector3.Zero, Target = -Vector3.UnitZ }, 1, 0);
            audio.Device.Pump(1f / 60);
            return [.. page.Heard];
        }

        float[] stereo = Heard(Speakers.Stereo);
        float[] headphones = Heard(Speakers.Headphones);

        Assert.NotEmpty(stereo);
        Assert.Equal(stereo, Heard(Speakers.Surround71));
        Assert.Equal(stereo.Length, headphones.Length);

        // In stereo nothing of a sound on the right comes from the left, and in headphones the far ear hears it too.
        Assert.Equal(0, Power(Channels(stereo, 2, 0)), 1e-9);
        Assert.True(Power(Channels(headphones, 2, 0)) > 1e-3);
    }

    [Fact]
    public void TheChoiceIsKeptWithThePlayersOwnFiles()
    {
        string folder = Path.Combine(Path.GetTempPath(), "super-speakers-" + Guid.NewGuid().ToString("N"));
        var content = new Content(new MemoryContent());
        try
        {
            var first = new AudioService(content, seed: 1, new UserData(folder, TextWriter.Null));
            Assert.Equal(Speakers.Auto, first.Mix.Speakers);
            first.Mix.UseSpeakers(Speakers.Quad);
            Assert.Equal(Speakers.Quad, first.Mix.Speakers);
            Assert.False(Directory.Exists(folder), "A choice for one run was saved.");
            first.Mix.Speakers = Speakers.Headphones;

            Assert.Equal(Speakers.Headphones, new AudioService(content, seed: 1, new UserData(folder, TextWriter.Null)).Mix.Speakers);
            Assert.Contains("\"Headphones\"", File.ReadAllText(Path.Combine(folder, "AudioSpeakers.json")));
        }
        finally
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
    }

    [Fact]
    public void SpeakersThatDoNotExistExplain()
    {
        var audio = new AudioService(new Content(new MemoryContent()), seed: 1);

        var error = Assert.Throws<ArgumentOutOfRangeException>(() => audio.Mix.Speakers = (Speakers)99);

        Assert.StartsWith("Speakers must be one of the named choices.", error.Message);
        Assert.Equal(Speakers.Auto, audio.Mix.Speakers);
    }
}
