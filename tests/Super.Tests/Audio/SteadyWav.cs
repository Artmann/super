using Super.Testing;

namespace Super.Tests.Audio;

/// <summary>Sounds for the audio tests whose every sample is the same, so any part of them is easy to find in a mix.</summary>
internal static class SteadyWav
{
    /// <summary>A mono 48 kHz WAV this many seconds long, every sample at half volume.</summary>
    public static byte[] Make(double seconds)
    {
        var samples = new float[(int)Math.Round(seconds * Mixer.SampleRate)];
        Array.Fill(samples, 0.5f);
        return TestWav.Make(Mixer.SampleRate, 1, samples, asFloat: false);
    }

    /// <summary>Audio with no device, over content holding <c>bang.wav</c>, five seconds of that sound.</summary>
    public static (Super.Audio Audio, Content Content) AudioWithBang()
    {
        var content = new Content(new MemoryContent().Add("bang.wav", Make(5)));
        return (new Super.Audio(content, seed: 1), content);
    }
}
