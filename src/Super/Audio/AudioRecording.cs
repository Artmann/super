using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace Super;

/// <summary>
/// Writes mixed sound to a WAV file: 48 kHz, 32-bit float, in stereo or with every speaker. The sizes in the header aren't known until
/// the end, so <see cref="Finish"/> goes back and fixes them.
/// </summary>
internal sealed class AudioRecording : IDisposable
{
    private const int FoldedFrames = 512;

    private readonly Stream _file;
    private readonly int _channels;
    private long _frames;
    private bool _finished;

    /// <summary>Records stereo.</summary>
    public AudioRecording(string wavPath)
        : this(wavPath, SpeakerLayout.Stereo, allSpeakers: false)
    {
    }

    /// <param name="speakers">What's mixed for as long as this records, whatever the player chooses meanwhile.</param>
    /// <param name="allSpeakers">Writes a channel for each speaker. Otherwise more than two are folded to stereo.</param>
    public AudioRecording(string wavPath, SpeakerLayout speakers, bool allSpeakers)
        : this(OpenNew(wavPath), speakers, allSpeakers)
    {
    }

    /// <summary>Writes to this stream instead of a file, which must be seekable. For tests.</summary>
    internal AudioRecording(Stream stream)
        : this(stream, SpeakerLayout.Stereo, allSpeakers: false)
    {
    }

    internal AudioRecording(Stream stream, SpeakerLayout speakers, bool allSpeakers)
    {
        Speakers = speakers;
        _channels = allSpeakers ? speakers.Channels : 2;
        _file = stream;
        _file.Write(Header(0));
    }

    /// <summary>What the sound given to <see cref="Write"/> is mixed for.</summary>
    public SpeakerLayout Speakers { get; }

    /// <summary>Frames written so far.</summary>
    public long Frames => _frames;

    /// <summary>Adds interleaved samples, one for each speaker in every frame.</summary>
    public void Write(ReadOnlySpan<float> samples)
    {
        int speakers = Speakers.Channels;
        if (samples.Length % speakers != 0)
        {
            throw new ArgumentException(speakers == 2
                ? "Stereo samples come in left/right pairs, so the length must be even."
                : $"Every frame has a sample for each of the {speakers} speakers, so the length must divide by that.", nameof(samples));
        }

        ObjectDisposedException.ThrowIf(_finished, this);
        if (speakers == _channels)
        {
            _file.Write(MemoryMarshal.AsBytes(samples));
        }
        else
        {
            WriteFolded(samples);
        }

        _frames += samples.Length / speakers;
    }

    private void WriteFolded(ReadOnlySpan<float> samples)
    {
        int speakers = Speakers.Channels;
        Span<float> stereo = stackalloc float[FoldedFrames * 2];
        while (samples.Length > 0)
        {
            int frames = Math.Min(FoldedFrames, samples.Length / speakers);
            for (int frame = 0; frame < frames; frame++)
            {
                (stereo[frame * 2], stereo[frame * 2 + 1]) = Speakers.Fold(samples.Slice(frame * speakers, speakers));
            }

            _file.Write(MemoryMarshal.AsBytes(stereo[..(frames * 2)]));
            samples = samples[(frames * speakers)..];
        }
    }

    /// <summary>Fixes the header and closes the file. Calling it again does nothing.</summary>
    public void Finish()
    {
        if (_finished)
        {
            return;
        }

        _finished = true;
        try
        {
            _file.Flush();
            _file.Position = 0;
            _file.Write(Header(_frames));
        }
        finally
        {
            _file.Dispose();
        }
    }

    public void Dispose() => Finish();

    // KSDATAFORMAT_SUBTYPE_IEEE_FLOAT.
    private static ReadOnlySpan<byte> FloatFormat => [3, 0, 0, 0, 0, 0, 16, 0, 128, 0, 0, 170, 0, 56, 155, 113];

    private static FileStream OpenNew(string wavPath)
    {
        ArgumentException.ThrowIfNullOrEmpty(wavPath);
        return new FileStream(wavPath, FileMode.Create, FileAccess.Write, FileShare.Read, bufferSize: 1 << 16);
    }

    private byte[] Header(long frames)
    {
        // More than two channels take the longer format, which says which speaker each one is.
        bool extensible = _channels > 2;
        int formatBytes = extensible ? 40 : 16;
        int bytesPerFrame = _channels * sizeof(float);
        long dataBytes = Math.Min(frames * bytesPerFrame, uint.MaxValue - 20 - formatBytes);
        var header = new byte[28 + formatBytes];
        var span = header.AsSpan();
        "RIFF"u8.CopyTo(span);
        BinaryPrimitives.WriteUInt32LittleEndian(span[4..], (uint)(20 + formatBytes + dataBytes));
        "WAVEfmt "u8.CopyTo(span[8..]);
        BinaryPrimitives.WriteUInt32LittleEndian(span[16..], (uint)formatBytes);
        BinaryPrimitives.WriteUInt16LittleEndian(span[20..], extensible ? (ushort)0xFFFE : (ushort)3); // extensible, or IEEE float
        BinaryPrimitives.WriteUInt16LittleEndian(span[22..], (ushort)_channels);
        BinaryPrimitives.WriteUInt32LittleEndian(span[24..], Mixer.SampleRate);
        BinaryPrimitives.WriteUInt32LittleEndian(span[28..], (uint)(Mixer.SampleRate * bytesPerFrame));
        BinaryPrimitives.WriteUInt16LittleEndian(span[32..], (ushort)bytesPerFrame);
        BinaryPrimitives.WriteUInt16LittleEndian(span[34..], 32);
        if (extensible)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(span[36..], 22);
            BinaryPrimitives.WriteUInt16LittleEndian(span[38..], 32);
            BinaryPrimitives.WriteUInt32LittleEndian(span[40..], Speakers.Mask);
            FloatFormat.CopyTo(span[44..]);
        }

        "data"u8.CopyTo(span[(20 + formatBytes)..]);
        BinaryPrimitives.WriteUInt32LittleEndian(span[(24 + formatBytes)..], (uint)dataBytes);
        return header;
    }
}
