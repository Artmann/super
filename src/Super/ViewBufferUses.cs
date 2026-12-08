namespace Super;

/// <summary>
/// What a frame does with shader buffers besides binding them for compute: the ones it copies back for the CPU, and
/// the one its surface shaders read.
/// </summary>
internal sealed class ViewBufferUses
{
    private readonly List<ShaderBuffer> _readBacks = [];

    /// <summary>The buffers to copy back after the frame's dispatches, each once.</summary>
    public ReadOnlySpan<ShaderBuffer> ReadBacks => System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_readBacks);

    /// <summary>The buffer the frame's surface shaders read as shaderFrameData, or none.</summary>
    public ShaderBuffer? Data { get; set; }

    public void ReadBack(ShaderBuffer buffer)
    {
        if (!_readBacks.Contains(buffer))
        {
            _readBacks.Add(buffer);
        }
    }

    public void Clear()
    {
        _readBacks.Clear();
        Data = null;
    }
}
