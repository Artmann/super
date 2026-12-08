using System.Numerics;
using Rendition;

namespace Super.Tests;

public sealed class ShaderBufferTests
{
    [Fact]
    public void A_buffer_is_a_positive_whole_number_of_words()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new ShaderBuffer(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ShaderBuffer(6));
        Assert.Equal(8, new ShaderBuffer(8).Size);
    }

    [Fact]
    public void Writes_must_be_whole_words_inside_the_buffer()
    {
        var buffer = new ShaderBuffer(16);

        buffer.Write(12, new byte[4]);
        buffer.Write<float>(0, [1f, 2f, 3f, 4f]);
        Assert.Throws<ArgumentOutOfRangeException>(() => buffer.Write(2, new byte[4]));
        Assert.Throws<ArgumentOutOfRangeException>(() => buffer.Write(0, new byte[3]));
        Assert.Throws<ArgumentOutOfRangeException>(() => buffer.Write(12, new byte[8]));
    }

    [Fact]
    public void Writes_that_touch_or_overlap_join_and_a_gap_between_them_stays_unsent()
    {
        var buffer = new ShaderBuffer(128);

        buffer.Write(8, new byte[4]);
        buffer.Write(0, new byte[4]);
        Assert.Equal([(0, 4), (8, 12)], buffer.Unsent);

        buffer.Write(100, new byte[4]);
        buffer.Write(4, new byte[4]);
        Assert.Equal([(0, 12), (100, 104)], buffer.Unsent);

        buffer.Write(12, new byte[96]);
        Assert.Equal([(0, 108)], buffer.Unsent);
    }

    [Fact]
    public void Writing_the_same_bytes_every_frame_without_drawing_keeps_one_range()
    {
        var buffer = new ShaderBuffer(64);
        for (int frame = 0; frame < 1000; frame++)
        {
            buffer.Write<float>(16, [frame, frame]);
        }

        Assert.Equal([(16, 24)], buffer.Unsent);
    }

    [Fact]
    public void Nothing_reads_back_before_a_renderer_has_used_the_buffer()
    {
        var buffer = new ShaderBuffer(16, readable: true);

        Assert.False(buffer.TryRead(new byte[16]));
        Assert.Equal(-1, buffer.ReadFrame);
        var error = Assert.Throws<InvalidOperationException>(() => new ShaderBuffer(16).TryRead(new byte[16]));
        Assert.Equal("The buffer was not made readable.", error.Message);
    }

    [Fact]
    public void A_disposed_buffer_cannot_be_written()
    {
        var buffer = new ShaderBuffer(16);
        buffer.Dispose();

        Assert.True(buffer.IsDisposed);
        Assert.Throws<ObjectDisposedException>(() => buffer.Write(0, new byte[4]));
        buffer.Dispose();
    }

    [Fact]
    public void Only_a_readable_buffer_is_read_back()
    {
        var inputs = new ViewShaderInputs();

        var error = Assert.Throws<ArgumentException>(() => inputs.ReadBack(new ShaderBuffer(16)));
        Assert.StartsWith("Only a buffer made readable can be read back.", error.Message);
        inputs.ReadBack(new ShaderBuffer(16, readable: true));
    }

    [Fact]
    public void The_surface_shaders_data_is_at_most_a_mebibyte()
    {
        var inputs = new ViewShaderInputs();

        var error = Assert.Throws<ArgumentException>(() => inputs.SurfaceData(new ShaderBuffer(1024 * 1024 + 4)));
        Assert.StartsWith("The surface shaders' data can be at most 1048576 bytes, not 1048580.", error.Message);
        inputs.SurfaceData(new ShaderBuffer(1024 * 1024));
    }

    [Fact]
    public void A_frame_binds_at_most_its_limit_of_buffers_and_a_name_again_replaces_it()
    {
        var inputs = new ViewShaderInputs();
        for (int i = 0; i < FrameShaderBuffer.MaxPerFrame; i++)
        {
            inputs.Buffer($"buffer{i}", new ShaderBuffer(4));
        }

        inputs.Buffer("buffer0", new ShaderBuffer(4));
        var error = Assert.Throws<InvalidOperationException>(() => inputs.Buffer("one too many", new ShaderBuffer(4)));
        Assert.Equal($"At most {FrameShaderBuffer.MaxPerFrame} shader buffers fit in a frame.", error.Message);
    }

    [Fact]
    public void A_buffer_only_dispatch_counts_toward_the_frame_limit()
    {
        var inputs = new ViewShaderInputs();
        for (int i = 0; i < FrameComputeDispatch.MaxPerFrame; i++)
        {
            inputs.Dispatch("step.comp", new ComputeGroups(1), Vector4.Zero);
        }

        Assert.Throws<InvalidOperationException>(() => inputs.Dispatch("step.comp", new ComputeGroups(1)));
    }
}
