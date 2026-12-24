using System.Numerics;
using Super.Testing;
using AudioService = Super.Audio;

namespace Super.Tests.Audio;

/// <summary>Playing through speakers that the game fills once a frame, as a browser tab does. Nothing here starts a thread.</summary>
public class PumpedOutputTests
{
    /// <summary>
    /// Speakers that hold a set number of frames each frame, -1 until they play, and count the blocks they're given.
    /// 3264 frames is three blocks short of 100 ms.
    /// </summary>
    private sealed class FrameSpeakers : IPumpedSink
    {
        public int Queued { get; set; } = 4800 - 3 * 512;

        public int Blocks { get; private set; }

        public int Starts { get; private set; }

        public float Loudest { get; private set; }

        public bool Fails { get; init; }

        public void Queue(ReadOnlySpan<float> stereo)
        {
            if (Fails)
            {
                throw new InvalidOperationException("the worklet is gone");
            }

            Blocks++;
            foreach (float sample in stereo)
            {
                Loudest = Math.Max(Loudest, Math.Abs(sample));
            }
        }

        public void KeepPlaying() => Starts++;

        public void Dispose()
        {
        }
    }

    private static void PlayBang(AudioService audio, Content content)
    {
        audio.Play(content.Sounds.Sound("bang.wav"));
        audio.EndFrame(new Camera(Vector3.Zero, -Vector3.UnitZ), 1, 0);
    }

    [Fact]
    public void A_frame_tops_the_speakers_up_to_a_tenth_of_a_second_and_keeps_them_playing()
    {
        (AudioService audio, Content content) = SteadyWav.AudioWithBang();
        var speakers = new FrameSpeakers();
        audio.Device.UseOutput(speakers, TextWriter.Null);
        PlayBang(audio, content);

        audio.Device.Pump(1 / 60f);

        Assert.False(audio.Device.Manual);
        Assert.Equal(3, speakers.Blocks);
        Assert.Equal(1, speakers.Starts);
        Assert.Equal(3 * DeviceOutput.BlockFrames, audio.Device.Mixing.Clock);
        Assert.True(speakers.Loudest > 0.1f, $"The bang should be in the blocks, but the loudest sample was {speakers.Loudest}.");
    }

    [Fact]
    public void Speakers_that_are_not_playing_yet_get_nothing_while_the_frame_is_mixed_and_dropped()
    {
        (AudioService audio, Content content) = SteadyWav.AudioWithBang();
        var speakers = new FrameSpeakers { Queued = -1 };
        audio.Device.UseOutput(speakers, TextWriter.Null);
        PlayBang(audio, content);

        audio.Device.Pump(0.1f);

        // A tenth of a second at 48 kHz, so sounds started before the page could play stay in time with the game.
        Assert.Equal(4800, audio.Device.Mixing.Clock);
        Assert.Equal(0, speakers.Blocks);
        Assert.Equal(0, speakers.Starts);
    }

    [Fact]
    public void A_long_frame_before_the_speakers_play_mixes_a_quarter_second_at_most()
    {
        (AudioService audio, _) = SteadyWav.AudioWithBang();
        audio.Device.UseOutput(new FrameSpeakers { Queued = -1 }, TextWriter.Null);

        audio.Device.Pump(5);

        Assert.Equal(12000, audio.Device.Mixing.Clock);
    }

    [Fact]
    public void A_paused_pump_leaves_the_mixer_to_the_game_loop()
    {
        (AudioService audio, Content content) = SteadyWav.AudioWithBang();
        var speakers = new FrameSpeakers();
        audio.Device.UseOutput(speakers, TextWriter.Null);
        PlayBang(audio, content);

        audio.Device.Pause();
        audio.Device.Pump(1 / 60f);

        Assert.True(audio.Device.Manual);
        Assert.Equal(0, speakers.Blocks);
        Assert.Equal(0, audio.Device.Mixing.Clock);

        audio.Device.Resume();
        audio.Device.Pump(1 / 60f);

        Assert.False(audio.Device.Manual);
        Assert.Equal(3, speakers.Blocks);
    }

    [Fact]
    public void A_slow_frame_keeps_the_speakers_half_as_far_again_ahead()
    {
        (AudioService audio, _) = SteadyWav.AudioWithBang();
        var speakers = new FrameSpeakers { Queued = 0 };
        audio.Device.UseOutput(speakers, TextWriter.Null);

        audio.Device.Pump(0.15f);

        // 0.225 s is 10800 frames, which takes 22 blocks of 512.
        Assert.Equal(22, speakers.Blocks);
    }

    [Fact]
    public void The_lead_stops_at_three_tenths_of_a_second()
    {
        (AudioService audio, _) = SteadyWav.AudioWithBang();
        var speakers = new FrameSpeakers { Queued = 0 };
        audio.Device.UseOutput(speakers, TextWriter.Null);

        audio.Device.Pump(5);

        // 14400 frames takes 29 blocks of 512.
        Assert.Equal(29, speakers.Blocks);
    }

    [Fact]
    public void A_slow_frame_is_forgotten_a_twentieth_of_a_second_each_second()
    {
        (AudioService audio, _) = SteadyWav.AudioWithBang();
        var speakers = new FrameSpeakers { Queued = 20000 };
        audio.Device.UseOutput(speakers, TextWriter.Null);
        audio.Device.Pump(0.15f);
        for (int i = 0; i < 60; i++)
        {
            audio.Device.Pump(1 / 60f);
        }

        speakers.Queued = 0;
        audio.Device.Pump(1 / 60f);

        // 61 frames of a sixtieth forget 0.0508 s of the 0.15, which leaves 0.0992 s and a lead half as long again, 0.149 s: 7140 frames, 14 blocks.
        Assert.Equal(14, speakers.Blocks);
    }

    [Fact]
    public void Speakers_that_fail_stop_the_sound_with_one_line_and_the_game_carries_on()
    {
        (AudioService audio, Content content) = SteadyWav.AudioWithBang();
        var log = new StringWriter();
        audio.Device.UseOutput(new FrameSpeakers { Fails = true }, log);
        PlayBang(audio, content);

        audio.Device.Pump(1 / 60f);
        PlayBang(audio, content);
        audio.Device.Pump(1 / 60f);

        Assert.Equal("Sound stopped: the worklet is gone", log.ToString().Trim());

        // The second frame's commands were taken and thrown away, so the queue doesn't fill up.
        Assert.True(audio.Commands.Written >= 2, $"Both bangs should have been sent, but {audio.Commands.Written} commands were.");
        Assert.Equal(audio.Commands.Written, audio.Commands.Taken);
    }

    [Fact]
    public void Pumping_without_pumped_speakers_does_nothing()
    {
        (AudioService audio, Content content) = SteadyWav.AudioWithBang();
        PlayBang(audio, content);

        audio.Device.Pump(0.1f);

        Assert.True(audio.Device.Manual);
        Assert.Equal(0, audio.Device.Mixing.Clock);
    }

    [Theory]
    [InlineData(0, 10)]
    [InlineData(4800, 0)]
    [InlineData(6000, 0)]
    [InlineData(4000, 2)]
    [InlineData(4288, 1)]
    public void A_part_block_short_of_the_lead_is_filled_whole(int queuedFrames, int blocks)
    {
        // 4800 frames is 100 ms at 48 kHz; a block is 512 frames.
        Assert.Equal(blocks, PumpedOutput.BlocksBehind(queuedFrames, 4800));
    }
}
