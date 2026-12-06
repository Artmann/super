using Rendition;
using Super.Testing;

namespace Super.Tests;

/// <summary>Pictures and sounds read from files while the game runs, outside the cooked content.</summary>
public class LooseFileTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory().FullName;

    public void Dispose()
    {
        Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public void A_png_that_isnt_square_decodes_to_its_size_and_pixels()
    {
        byte[] pixels = Ramp(3, 2);

        var texture = GeneratedTexture.Read(WritePng("wide.png", pixels, 3, 2));

        Assert.Equal((3, 2), (texture.Width, texture.Height));
        Assert.Equal(pixels, texture.Pixels);
    }

    [Fact]
    public void A_picture_that_isnt_square_uploads_at_its_size_with_its_mips()
    {
        var content = new Content(new MemoryContent());
        var texture = content.Texture(new GeneratedTexture(4, 2, Ramp(4, 2)));

        var data = ItemReads.LoadTexture((TextureItem)content.Store.Items[texture.Index - 1]);

        Assert.Equal((4, 2), (data.Width, data.Height));
        // 4x2, 2x1 and 1x1.
        Assert.Equal([32, 8, 4], data.Mips.Select(mip => mip.Length));
    }

    [Fact]
    public void A_nearest_picture_that_isnt_square_keeps_its_one_level()
    {
        var content = new Content(new MemoryContent());
        var texture = content.Texture(new GeneratedTexture(1, 3, Ramp(1, 3)) { Filter = TextureFilter.Nearest });

        var data = ItemReads.LoadTexture((TextureItem)content.Store.Items[texture.Index - 1]);

        Assert.Equal((1, 3), (data.Width, data.Height));
        Assert.Single(data.Mips);
    }

    [Fact]
    public void Bytes_that_arent_a_picture_name_the_file()
    {
        var error = Assert.Throws<ContentException>(() => GeneratedTexture.Decode([1, 2, 3, 4], "mods/cat.png"));

        Assert.Contains("mods/cat.png", error.Message);
    }

    [Fact]
    public void A_picture_file_that_isnt_there_names_the_path()
    {
        string path = Path.Combine(_folder, "missing.png");

        var error = Assert.Throws<ContentException>(() => GeneratedTexture.Read(path));

        Assert.Contains(path, error.Message);
    }

    [Theory]
    [InlineData(0, 1, 0)]
    [InlineData(2, 1, 4)]
    [InlineData(2, 3, 25)]
    public void Pixels_that_dont_fit_the_size_stop_when_the_picture_is_made(int width, int height, int bytes)
    {
        Assert.Throws<ArgumentException>(() => new GeneratedTexture(width, height, new byte[bytes]));
    }

    [Fact]
    public void A_wav_file_becomes_a_sound_with_its_rate_and_channels()
    {
        string path = Path.Combine(_folder, "chirp.wav");
        File.WriteAllBytes(path, TestWav.Make(22050, 2, new float[2 * 2205], asFloat: false));
        var content = new Content(new MemoryContent());

        var clip = content.Sounds.ClipOf(content.Sounds.Read(path));

        Assert.Equal((22050, 2), (clip.SampleRate, clip.Channels));
        Assert.Equal(0.1, clip.Seconds, 6);
    }

    [Fact]
    public void Each_sound_read_is_a_new_one()
    {
        byte[] wav = TestWav.Make(Mixer.SampleRate, 1, new float[100], asFloat: true);
        var content = new Content(new MemoryContent());

        Assert.NotEqual(content.Sounds.Decode(wav, "a.wav"), content.Sounds.Decode(wav, "a.wav"));
    }

    [Theory]
    [InlineData("broken.wav")]
    [InlineData("broken.ogg")]
    [InlineData("broken.flac")]
    public void Bytes_that_arent_a_sound_name_the_file(string name)
    {
        var content = new Content(new MemoryContent());

        var error = Assert.Throws<ContentException>(() => content.Sounds.Decode([1, 2, 3, 4], name));

        Assert.Contains(name, error.Message);
    }

    [Fact]
    public void A_sound_file_that_isnt_there_names_the_path()
    {
        string path = Path.Combine(_folder, "missing.wav");
        var content = new Content(new MemoryContent());

        var error = Assert.Throws<ContentException>(() => content.Sounds.Read(path));

        Assert.Contains(path, error.Message);
    }

    [Fact]
    public void A_picture_wider_than_the_limit_is_refused_from_its_header()
    {
        int width = GeneratedTexture.MaxDecodedSide + 1;
        string path = WritePng("wide.png", new byte[width * 4], width, 1);

        var error = Assert.Throws<ContentException>(() => GeneratedTexture.Read(path));

        Assert.Contains($"{width}x1", error.Message);
    }

    [Fact]
    public void A_sound_with_an_impossible_sample_rate_is_refused()
    {
        byte[] wav = TestWav.Make(SoundClip.MaxSampleRate + 1, 1, new float[100], asFloat: true);
        var content = new Content(new MemoryContent());

        var error = Assert.Throws<ContentException>(() => content.Sounds.Decode(wav, "fast.wav"));

        Assert.Contains("sample rate", error.Message);
    }

    [Fact]
    public void A_clip_that_runs_past_its_limit_is_left_to_stream()
    {
        Assert.Null(SoundClip.DecodeAll(new EndlessReader(), 1, limit: 10_000));
    }

    [Fact]
    public void A_clip_that_ends_within_its_limit_is_decoded_whole()
    {
        Assert.Equal(5_000, SoundClip.DecodeAll(new EndlessReader(stopAfter: 5_000), 1, limit: 10_000)?.Length);
    }

    private string WritePng(string name, byte[] pixels, int width, int height)
    {
        string path = Path.Combine(_folder, name);
        PngFile.Write(path, pixels, width, height);
        return path;
    }

    /// <summary>Distinct opaque pixels, so a swapped row or column shows.</summary>
    private static byte[] Ramp(int width, int height)
    {
        var pixels = new byte[width * height * 4];
        for (int i = 0; i < width * height; i++)
        {
            pixels[i * 4] = (byte)(i * 20);
            pixels[i * 4 + 1] = (byte)(255 - i * 20);
            pixels[i * 4 + 2] = (byte)(i * 7);
            pixels[i * 4 + 3] = 255;
        }

        return pixels;
    }

    /// <summary>A mono clip whose header says it's empty, and which then gives silence until it stops, or forever.</summary>
    private sealed class EndlessReader(long stopAfter = long.MaxValue) : ISampleReader
    {
        private long _given;

        public long Frames => 0;

        public int Read(Span<float> interleaved)
        {
            int frames = (int)Math.Min(interleaved.Length, stopAfter - _given);
            interleaved[..frames].Clear();
            _given += frames;
            return frames;
        }

        public void Seek(long frame) => _given = frame;

        public void Dispose()
        {
        }
    }
}
