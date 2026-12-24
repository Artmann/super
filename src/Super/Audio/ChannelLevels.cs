namespace Super;

/// <summary>How loud each channel is: its volume, times what a snapshot scales it by, which glides.</summary>
internal sealed class ChannelLevels
{
    private readonly float[] _volumes = new float[Enum.GetValues<Channel>().Length];
    private readonly Ramp[] _scales = new Ramp[Enum.GetValues<Channel>().Length];

    public ChannelLevels()
    {
        Array.Fill(_volumes, 1f);
        foreach (ref Ramp scale in _scales.AsSpan())
        {
            scale.Set(1);
        }
    }

    public void SetVolume(Channel channel, float volume)
    {
        _volumes[(int)channel] = volume;
    }

    /// <summary>Glides what the channel's volume is scaled by, on top of the volume itself.</summary>
    public void SetScale(Channel channel, float scale, int frames)
    {
        _scales[(int)channel].To(scale, frames);
    }

    /// <summary>Moves the scales on to where they are at the end of a block.</summary>
    public void Advance(int frames)
    {
        foreach (ref Ramp scale in _scales.AsSpan())
        {
            scale.Advance(frames);
        }
    }

    /// <summary>The channel's own gain, before Master's.</summary>
    public float Gain(Channel channel) => _volumes[(int)channel] * _scales[(int)channel].Value;
}
