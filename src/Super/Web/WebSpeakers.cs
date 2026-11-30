using System.Runtime.InteropServices;
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;

namespace Super;

/// <summary>
/// The page's speakers: an AudioWorklet in <c>audio.js</c> that the game fills once a frame through
/// <see cref="PumpedOutput"/>. The blocks a frame mixes are gathered here and sent to the page in one call.
/// </summary>
[SupportedOSPlatform("browser")]
internal sealed partial class WebSpeakers : IPumpedSink
{
    private float[] _gathered = new float[PumpedOutput.MostLead * 2];
    private int _count;

    public int Queued => Ahead();

    public void Queue(ReadOnlySpan<float> stereo)
    {
        if (_count + stereo.Length > _gathered.Length)
        {
            Array.Resize(ref _gathered, Math.Max(_gathered.Length * 2, _count + stereo.Length));
        }

        stereo.CopyTo(_gathered.AsSpan(_count));
        _count += stereo.Length;
    }

    public void KeepPlaying()
    {
        if (_count == 0)
        {
            return;
        }

        Send(MemoryMarshal.AsBytes(_gathered.AsSpan(0, _count)));
        _count = 0;
    }

    public void Dispose()
    {
    }

    [JSImport("ahead", "audio")]
    private static partial int Ahead();

    [JSImport("send", "audio")]
    private static partial void Send([JSMarshalAs<JSType.MemoryView>] Span<byte> samples);
}
