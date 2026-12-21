namespace Super.Tests;

public class GameCaptureTests
{
    [Fact]
    public void Wants_nothing_until_asked()
    {
        using var capture = new GameCapture();

        Assert.False(capture.WantsFrame);
        Assert.False(capture.IsRecording);
    }

    [Fact]
    public void A_screenshot_saves_the_next_frame_only()
    {
        string folder = Directory.CreateTempSubdirectory().FullName;
        string path = Path.Combine(folder, "nested", "shot.png");
        try
        {
            using var capture = new GameCapture();

            capture.Screenshot(path);
            Assert.True(capture.WantsFrame);

            capture.Accept(new byte[4], 1, 1);

            Assert.True(File.Exists(path));
            Assert.False(capture.WantsFrame);

            // A second frame must not save the shot again.
            File.Delete(path);
            capture.Accept(new byte[4], 1, 1);
            Assert.False(File.Exists(path));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void Recording_lasts_until_stopped()
    {
        using var capture = new GameCapture();

        capture.StartRecording("clip.mp4", 30);

        Assert.True(capture.IsRecording);
        Assert.True(capture.WantsFrame);
        Assert.Equal(30, capture.FramesPerSecond);

        capture.StopRecording();

        Assert.False(capture.IsRecording);
    }

    [Fact]
    public void Stopping_without_recording_is_harmless()
    {
        using var capture = new GameCapture();

        capture.StopRecording();

        Assert.False(capture.IsRecording);
    }

    [Fact]
    public void Only_one_recording_runs_at_a_time()
    {
        using var capture = new GameCapture();
        capture.StartRecording("clip.mp4");

        var thrown = Assert.Throws<InvalidOperationException>(() => capture.StartRecording("other.mp4"));
        Assert.Equal("Already recording clip.mp4.", thrown.Message);
    }

    [Fact]
    public void Refuses_a_video_that_is_not_an_mp4()
    {
        using var capture = new GameCapture();

        var thrown = Assert.Throws<ArgumentException>(() => capture.StartRecording("clip.avi", 60));
        Assert.Equal("Videos are saved as .mp4, so 'clip.avi' won't work. (Parameter 'path')", thrown.Message);
    }

    [Fact]
    public void Refuses_zero_frames_a_second()
    {
        using var capture = new GameCapture();

        var thrown = Assert.Throws<ArgumentOutOfRangeException>(() => capture.StartRecording("clip.mp4", 0));
        Assert.Equal("framesPerSecond", thrown.ParamName);
    }

    [Fact]
    public void Refuses_a_video_height_of_zero()
    {
        using var capture = new GameCapture();

        var thrown = Assert.Throws<ArgumentOutOfRangeException>(() => capture.StartRecording("clip.mp4", 60, height: 0));
        Assert.Equal("height", thrown.ParamName);
    }

    [Fact]
    public void Refuses_a_video_height_over_8192()
    {
        using var capture = new GameCapture();

        var thrown = Assert.Throws<ArgumentOutOfRangeException>(() => capture.StartRecording("clip.mp4", 60, height: 8193));
        Assert.Equal("height", thrown.ParamName);
        Assert.False(capture.IsRecording);

        capture.StartRecording("clip.mp4", 60, height: 8192);
        Assert.True(capture.IsRecording);
    }

    [Fact]
    public void A_video_too_wide_to_encode_stops_at_its_first_frame()
    {
        string folder = Directory.CreateTempSubdirectory().FullName;
        try
        {
            using var capture = new GameCapture();
            capture.StartRecording(Path.Combine(folder, "clip.mp4"), 60, height: 8192);

            // Four times as wide as it is high, so 32768 pixels wide at that height.
            var thrown = Assert.Throws<InvalidOperationException>(() => capture.Accept(new byte[8 * 2 * 4], 8, 2));

            Assert.Contains("32768 pixels wide", thrown.Message);
            Assert.False(capture.IsRecording);
            Assert.Empty(Directory.GetFiles(folder));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void A_video_as_wide_as_the_encoder_takes_is_allowed()
    {
        VideoFile.CheckOutputWidth(4, 2, 8192);
        VideoFile.CheckOutputWidth(20000, 100, null);
    }

    [Fact]
    public void A_video_is_scaled_only_to_a_height_other_than_its_frames()
    {
        Assert.Equal("pad=ceil(iw/2)*2:ceil(ih/2)*2", VideoFile.Filter(1080, null));
        Assert.Equal("pad=ceil(iw/2)*2:ceil(ih/2)*2", VideoFile.Filter(1080, 1080));
        Assert.Equal("scale=-2:720:flags=lanczos,pad=ceil(iw/2)*2:ceil(ih/2)*2", VideoFile.Filter(1080, 720));
    }

    [Fact]
    public void Refuses_an_empty_path()
    {
        using var capture = new GameCapture();

        var thrown = Assert.Throws<ArgumentException>(() => capture.StartRecording("", 60));
        Assert.Equal("path", thrown.ParamName);
    }
}
