namespace Super;

/// <summary>Mixes a voice to where it's heard: between the speakers, or round the head in headphones.</summary>
internal sealed class VoicePlacer
{
    // One for each voice slot, made the first time the mix is for headphones.
    private HeadFilter[]? _heads;

    /// <summary>Adds the voice's next block, and returns false once it has finished.</summary>
    /// <param name="slot">The voice's own slot, for what its head filter keeps between blocks.</param>
    public bool Mix(Voice voice, int slot, MixListening listening, SpeakerLayout layout, Span<float> into)
    {
        double step = listening.SourceStep(voice);
        if (!layout.IsBinaural || !voice.Placed)
        {
            Span<float> gains = stackalloc float[layout.Channels];
            listening.SpeakerGains(voice, layout, gains);
            return voice.Mix(into, step, gains);
        }

        // To one channel first, then that to each ear.
        _heads ??= [.. Enumerable.Range(0, VoiceBank.SlotCount).Select(_ => new HeadFilter())];
        HeadFilter head = _heads[slot];
        float gain = listening.Falloff(voice) * listening.ChannelGain(voice.Setup.Channel);
        bool playing = voice.Mix(head.Start(voice.Id, into.Length / 2), step, [gain]);
        head.Finish(HeadModel.Nearest(listening.Towards(voice.Position)), into);
        return playing;
    }
}
