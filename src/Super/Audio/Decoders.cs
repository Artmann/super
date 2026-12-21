using System.Buffers.Binary;
using NLayer;
using NVorbis;

namespace Super;

/// <summary>What a reader knows about the clip it reads.</summary>
internal interface IClipFormat
{
    int SampleRate { get; }

    int Channels { get; }
}

/// <summary>How many frames a compressed reader has decoded since it was made, so tests can see how much work a seek did.</summary>
internal interface IDecodeCount
{
    long FramesDecoded { get; }
}

/// <summary>Streaming readers over compressed audio held in memory.</summary>
internal static class Decoders
{
    public static ISampleReader Ogg(byte[] bytes)
    {
        return new OggReader(bytes);
    }

    public static ISampleReader Mp3(byte[] bytes)
    {
        return new Mp3Reader(bytes);
    }

    private static void SkipFrames(ISampleReader reader, long frames)
    {
        Span<float> scratch = stackalloc float[2048];
        int channels = ((IClipFormat)reader).Channels;
        Span<float> whole = scratch[..(scratch.Length / channels * channels)];
        while (frames > 0)
        {
            int read = reader.Read(whole[..(int)Math.Min(whole.Length, frames * channels)]);
            if (read == 0)
            {
                return;
            }

            frames -= read;
        }
    }

    private static InvalidDataException TooManyChannels(int channels)
    {
        return new InvalidDataException($"only mono and stereo are supported, found {channels} channels");
    }

    private sealed class OggReader : ISampleReader, IClipFormat, IDecodeCount
    {
        private readonly byte[] _bytes;
        private readonly long[] _pageEnds;
        private VorbisReader _reader;

        public OggReader(byte[] bytes)
        {
            _bytes = bytes;
            _reader = Open();
            _pageEnds = AudioPageEnds(bytes);
        }

        /// <summary>
        /// NVorbis rewinds to frame 0 exactly, except when all the audio is in one Ogg page, where it starts a packet
        /// late. Only a clip of a second or so fits in one page, and a streamed clip is over 10 s.
        /// </summary>
        private bool RewindsExactly => _pageEnds.Length > 1;

        /// <summary>
        /// The frame each page of audio ends at, in order. The header pages have granule 0, and a page in which no
        /// packet ends has -1, so neither is listed. Stops at the first page that is cut short.
        /// </summary>
        private static long[] AudioPageEnds(byte[] bytes)
        {
            var ends = new List<long>();
            int at = 0;
            while (at + 27 <= bytes.Length && bytes[at] == 'O' && bytes[at + 1] == 'g' && bytes[at + 2] == 'g' && bytes[at + 3] == 'S')
            {
                long granule = BinaryPrimitives.ReadInt64LittleEndian(bytes.AsSpan(at + 6));
                int segments = bytes[at + 26];
                if (at + 27 + segments > bytes.Length)
                {
                    break;
                }

                int length = 0;
                for (int i = 0; i < segments; i++)
                {
                    length += bytes[at + 27 + i];
                }

                if (granule > 0)
                {
                    ends.Add(granule);
                }

                at += 27 + segments + length;
            }

            return [.. ends];
        }

        private VorbisReader Open()
        {
            var reader = new VorbisReader(new MemoryStream(_bytes), closeOnDispose: true);
            if (reader.Channels > 2)
            {
                int channels = reader.Channels;
                reader.Dispose();
                throw TooManyChannels(channels);
            }

            return reader;
        }

        public int SampleRate => _reader.SampleRate;

        public int Channels => _reader.Channels;

        public long Frames => _reader.TotalSamples;

        public long FramesDecoded { get; private set; }

        public int Read(Span<float> interleaved)
        {
            int frames = _reader.ReadSamples(interleaved[..(interleaved.Length / Channels * Channels)]) / Channels;
            FramesDecoded += frames;
            return frames;
        }

        public void Seek(long frame)
        {
            frame = Math.Clamp(frame, 0, Frames);
            if (RewindsExactly)
            {
                // Rewinding the decoder it has is far cheaper than opening a new one, which builds its codebooks again
                // (about 800 KB), so a loop can go round while mixing. A decoder that hasn't read yet is already at
                // the start, and NVorbis throws when asked to seek one of those.
                if (_reader.SamplePosition != 0)
                {
                    _reader.SeekTo(0);
                }
            }
            else
            {
                _reader.Dispose();
                _reader = Open();
            }

            if (frame > 0)
            {
                // NVorbis's seek to anywhere else lands about 30 frames late in this encoder's files, so decode on from
                // the start instead.
                SkipFrames(this, frame);
            }
        }

        public void SeekNear(long frame)
        {
            frame = Math.Clamp(frame, 0, Frames);
            int page = PageOf(frame);
            if (page <= 0 || (page == _pageEnds.Length - 1 && page == 1))
            {
                // NVorbis's seek into the first page of audio can hang its next read, so decode on from the start,
                // which reads that one page at most.
                Seek(frame);
            }
            else if (page == _pageEnds.Length - 1)
            {
                // Its seek into the last page can too. Seek into the middle of the page before, which it does
                // right, and decode on from there.
                _reader.SeekTo((_pageEnds[page - 2] + _pageEnds[page - 1]) / 2);
                SkipFrames(this, frame - _reader.SamplePosition);
            }
            else
            {
                // NVorbis's own seek: quick, and a few dozen frames out at most.
                _reader.SeekTo(frame);
            }
        }

        /// <summary>The page of audio the frame is in, the last for a frame past its end, or -1 when there's none.</summary>
        private int PageOf(long frame)
        {
            for (int page = 0; page < _pageEnds.Length; page++)
            {
                if (_pageEnds[page] > frame)
                {
                    return page;
                }
            }

            return _pageEnds.Length - 1;
        }

        public void Dispose()
        {
            _reader.Dispose();
        }
    }

    private sealed class Mp3Reader : ISampleReader, IClipFormat, IDecodeCount
    {
        private readonly byte[] _bytes;
        private readonly MpegFile _file;

        public Mp3Reader(byte[] bytes)
        {
            _bytes = bytes;
            _file = Open();
        }

        private MpegFile Open()
        {
            var file = new MpegFile(new MemoryStream(_bytes));
            if (file.Channels > 2)
            {
                int channels = file.Channels;
                file.Dispose();
                throw TooManyChannels(channels);
            }

            return file;
        }

        public int SampleRate => _file.SampleRate;

        public int Channels => _file.Channels;

        // MpegFile measures its length in bytes of float samples.
        public long Frames => _file.Length / (sizeof(float) * Channels);

        public long FramesDecoded { get; private set; }

        public int Read(Span<float> interleaved)
        {
            int frames = _file.ReadSamples(interleaved[..(interleaved.Length / Channels * Channels)]) / Channels;
            FramesDecoded += frames;
            return frames;
        }

        public void Seek(long frame)
        {
            frame = Math.Clamp(frame, 0, Frames);

            // Position 0 is exact, since the first granule has no overlap to lose, and rewinding allocates nothing.
            _file.Position = 0;
            if (frame > 0)
            {
                // Elsewhere NLayer only seeks to whole 1152-frame granules and starts them without their overlap, so
                // decode on from the start instead.
                SkipFrames(this, frame);
            }
        }

        public void SeekNear(long frame)
        {
            // NLayer's own seek: quick, but it lands on a granule boundary up to 1152 frames early.
            _file.Position = Math.Clamp(frame, 0, Frames) * sizeof(float) * Channels;
        }

        public void Dispose()
        {
            _file.Dispose();
        }
    }
}
