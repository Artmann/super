using Silk.NET.OpenAL;

namespace Super;

/// <summary>
/// The format <see cref="OpenAlSpeakers"/> sends its blocks in, which follows the speakers the player chose. It also has
/// the numbers Silk.NET has no names for, from ALC_SOFT_output_mode, ALC_SOFT_HRTF and AL_SOFT_direct_channels_remix.
/// </summary>
/// <param name="own">How the device itself is set up.</param>
internal sealed class OpenAlFormat(AL al, SpeakerLayout own)
{
    public const int OutputMode = 0x19AC;
    public const int Hrtf = 0x1992;

    private const int QuadMode = 0x1503;
    private const int Surround51Mode = 0x1504;
    private const int Surround61Mode = 0x1505;
    private const int Surround71Mode = 0x1506;
    private const int DirectChannels = 0x1033;
    private const int RemixUnmatched = 2;

    private readonly bool _playsSurround = al.IsExtensionPresent("AL_EXT_MCFORMATS");
    private SpeakerLayout? _layout;

    /// <summary>How the samples of a block are laid out, once <see cref="Use"/> has been called.</summary>
    public BufferFormat Samples { get; private set; }

    /// <summary>The speakers of a device in this output mode, or stereo for one that isn't known.</summary>
    public static SpeakerLayout LayoutOf(int mode) => mode switch
    {
        QuadMode => SpeakerLayout.Quad,
        Surround51Mode or Surround61Mode => SpeakerLayout.Surround51,
        Surround71Mode => SpeakerLayout.Surround71,
        _ => SpeakerLayout.Stereo,
    };

    /// <summary>
    /// Changes the format for other speakers. A source plays one format at a time, so it stops first, and what was queued
    /// is lost: about 40 ms.
    /// </summary>
    public SpeakerLayout Use(Speakers chosen, uint source)
    {
        SpeakerLayout layout = SpeakerLayout.For(chosen, own);
        if (layout.Channels > 2 && !_playsSurround)
        {
            layout = SpeakerLayout.Stereo;
        }

        if (layout == _layout)
        {
            return layout;
        }

        al.SourceStop(source);
        _layout = layout;
        Samples = (BufferFormat)al.GetEnumValue(layout.Channels switch
        {
            4 => "AL_FORMAT_QUAD32",
            6 => "AL_FORMAT_51CHN32",
            8 => "AL_FORMAT_71CHN32",
            _ => "AL_FORMAT_STEREO_FLOAT32",
        });

        // Each channel goes straight to its own speaker, and only one the device hasn't got is panned to the others.
        bool direct = layout.Channels > 2 && al.IsExtensionPresent("AL_SOFT_direct_channels_remix");
        al.SetSourceProperty(source, (SourceInteger)DirectChannels, direct ? RemixUnmatched : 0);
        ThrowOnError(al);
        return layout;
    }

    public static void ThrowOnError(AL al)
    {
        AudioError error = al.GetError();
        if (error != AudioError.NoError)
        {
            throw new InvalidOperationException($"OpenAL error {error}");
        }
    }
}
