namespace Super;

/// <summary>
/// A set of volumes, effects and sends to blend to together, such as how everything sounds under water. Name it with
/// <see cref="AudioMix.AddSnapshot"/> and blend to it with <see cref="AudioMix.Snapshot"/>. What it doesn't name stays as the
/// game set it.
/// </summary>
public sealed class AudioSnapshot
{
    internal Dictionary<Channel, float> Volumes { get; } = [];

    internal Dictionary<Channel, ChannelEffects> ChannelEffects { get; } = [];

    internal Dictionary<(Channel Channel, string Bus), float> Sends { get; } = [];

    /// <summary>
    /// Scales the channel's volume, from 0 to 1. It's on top of what <see cref="Audio.Volume(Channel, float)"/> set, so
    /// the player's own choice still counts.
    /// </summary>
    public AudioSnapshot Volume(Channel channel, float scale)
    {
        AudioChecks.CheckChannel(channel, nameof(channel));
        AudioChecks.CheckShare(scale, nameof(scale));
        Volumes[channel] = scale;
        return this;
    }

    /// <summary>Gives the channel these effects in place of its own. <see cref="Channel.Master"/> is the whole mix.</summary>
    public AudioSnapshot Effects(Channel channel, ChannelEffects effects)
    {
        AudioChecks.CheckChannel(channel, nameof(channel));
        effects.Check(nameof(effects));
        ChannelEffects[channel] = effects;
        return this;
    }

    /// <summary>Sends this much of the channel to a reverb bus, in place of the channel's own amount.</summary>
    public AudioSnapshot Send(Channel channel, string bus, float amount)
    {
        AudioChecks.CheckSendChannel(channel, nameof(channel));
        AudioChecks.CheckShare(amount, nameof(amount));
        Sends[(channel, bus)] = amount;
        return this;
    }
}
