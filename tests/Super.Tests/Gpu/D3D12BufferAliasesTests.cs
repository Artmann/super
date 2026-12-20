using Rendition.Gpu.D3D12;

namespace Super.Tests.GpuLayer;

public class D3D12BufferAliasesTests
{
    private const string Message =
        "Direct3D 12 can't bind one buffer to read as 'source' and to write as 'target'; declare both without readonly, or use two buffers.";

    [Fact]
    public void One_buffer_read_and_written_is_refused_with_the_read_name_first()
    {
        var error = Assert.Throws<ArgumentException>(() => D3D12BufferAliases.Check(("source", 3, false), ("target", 3, true)));

        Assert.Equal(Message, error.Message);
    }

    [Fact]
    public void One_buffer_written_and_read_is_refused_with_the_read_name_first()
    {
        var error = Assert.Throws<ArgumentException>(() => D3D12BufferAliases.Check(("target", 3, true), ("source", 3, false)));

        Assert.Equal(Message, error.Message);
    }

    [Fact]
    public void One_buffer_written_twice_or_read_twice_is_allowed()
    {
        D3D12BufferAliases.Check(("a", 3, true), ("b", 3, true));
        D3D12BufferAliases.Check(("a", 3, false), ("b", 3, false));
    }

    [Fact]
    public void Two_buffers_one_read_and_one_written_are_allowed()
    {
        D3D12BufferAliases.Check(("source", 3, false), ("target", 4, true));
    }
}
