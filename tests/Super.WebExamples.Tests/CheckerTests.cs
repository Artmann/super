using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace Super.WebExamples.Tests;

public class CheckerTests
{
    private static readonly byte[] Drawn = Png(2, 2, [10, 20, 30, 10, 20, 30, 10, 20, 30, 200, 20, 30]);

    [Fact]
    public void A_page_that_played_and_drew_passes()
    {
        var result = Checker.Judge("Fox", Played(frames: 120), Drawn);

        Assert.True(result.Passed, string.Join(", ", result.Problems));
    }

    [Fact]
    public void A_page_that_posted_nothing_fails_and_says_so()
    {
        var result = Checker.Judge("Fox", null, null);

        Assert.Equal(["The page posted nothing in 2 minutes."], result.Problems);
    }

    [Fact]
    public void Every_logged_error_is_a_problem_and_warnings_are_not()
    {
        var report = Played(frames: 120) with { Errors = ["first", "second"], Warnings = ["a light moved"] };

        var result = Checker.Judge("Fox", report, Drawn);

        Assert.Equal(["first", "second"], result.Problems);
        Assert.Equal(["a light moved"], result.Warnings);
    }

    [Fact]
    public void A_GPU_error_already_logged_is_listed_once()
    {
        var report = Played(frames: 120) with
        {
            Errors = ["WebGPU: Nothing fills 'grass' in group 2"],
            GpuErrors = ["Nothing fills 'grass' in group 2", "Binding 3 is out of range"],
        };

        var result = Checker.Judge("Terrain", report, Drawn);

        Assert.Equal(["WebGPU: Nothing fills 'grass' in group 2", "Binding 3 is out of range"], result.Problems);
    }

    [Fact]
    public void A_page_that_failed_without_an_error_says_so()
    {
        var report = Played(frames: 0) with { Failed = true };

        var result = Checker.Judge("Fox", report, null);

        Assert.Equal(["The page failed without saying why."], result.Problems);
    }

    [Fact]
    public void Too_few_frames_after_the_warm_up_fail()
    {
        var result = Checker.Judge("Archer", Played(frames: 3), Drawn);

        Assert.Equal(["It played 3 frames in 8 s after warming up, fewer than 16."], result.Problems);
    }

    [Fact]
    public void A_canvas_of_one_color_fails()
    {
        var black = Png(2, 2, [1, 1, 1, 0, 2, 1, 1, 1, 1, 2, 2, 2]);

        var result = Checker.Judge("Fox", Played(frames: 120), black);

        Assert.Equal(["Its canvas is one color everywhere: it drew nothing."], result.Problems);
    }

    [Fact]
    public void A_page_that_posted_no_picture_fails()
    {
        var result = Checker.Judge("Fox", Played(frames: 120), null);

        Assert.Equal(["It posted no picture of its canvas."], result.Problems);
    }

    [Fact]
    public void A_pixel_three_steps_from_the_first_is_another_color()
    {
        Assert.True(Checker.IsOneColor(Png(1, 2, [100, 100, 100, 102, 98, 100])));
        Assert.False(Checker.IsOneColor(Png(1, 2, [100, 100, 100, 100, 100, 103])));
    }

    [Fact]
    public void The_times_are_the_median_frame_the_slow_frame_and_the_median_dotnet_time()
    {
        // Ten frames 20 ms apart, then one of 500 ms: the median is 20 ms, so 50 fps, and the 95th percentile the
        // slow one.
        var gaps = Enumerable.Repeat(20.0, 10).Append(500.0).ToArray();
        var report = Played(frames: 21) with { Gaps = gaps, Spent = [3, 1, 2], FirstFrameMs = 4500 };

        var result = Checker.Judge("Fox", report, Drawn);

        Assert.Equal(50, result.Fps, 6);
        Assert.Equal(500, result.SlowFrameMs);
        Assert.Equal(2, result.DotnetMs);
        Assert.Equal(4.5, result.FirstFrameSeconds);
    }

    private static CheckReport Played(int frames) => new() { Frames = frames, Gaps = [16, 17, 16] };

    // A PNG of 8-bit RGB pixels, made by hand so the test needs nothing that writes them.
    private static byte[] Png(int width, int height, byte[] rgb)
    {
        using var raw = new MemoryStream();
        using (var zlib = new ZLibStream(raw, CompressionLevel.Fastest, leaveOpen: true))
        {
            for (int y = 0; y < height; y++)
            {
                zlib.WriteByte(0);
                zlib.Write(rgb, y * width * 3, width * 3);
            }
        }

        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
        header[8] = 8;
        header[9] = 2;

        using var png = new MemoryStream();
        png.Write([137, 80, 78, 71, 13, 10, 26, 10]);
        Chunk(png, "IHDR", header);
        Chunk(png, "IDAT", raw.ToArray());
        Chunk(png, "IEND", []);
        return png.ToArray();
    }

    private static void Chunk(Stream png, string type, byte[] data)
    {
        var length = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(length, data.Length);
        png.Write(length);
        var typed = Encoding.ASCII.GetBytes(type).Concat(data).ToArray();
        png.Write(typed);
        var crc = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crc, Crc32(typed));
        png.Write(crc);
    }

    private static uint Crc32(byte[] bytes)
    {
        uint crc = 0xFFFFFFFF;
        foreach (byte b in bytes)
        {
            crc ^= b;
            for (int bit = 0; bit < 8; bit++)
            {
                crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320 : crc >> 1;
            }
        }

        return ~crc;
    }
}
