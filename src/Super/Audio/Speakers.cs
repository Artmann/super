using System.Text.Json.Serialization;

namespace Super;

/// <summary>What the player hears the game through. Set it with <see cref="AudioMix.Speakers"/>.</summary>
public enum Speakers
{
    /// <summary>However the sound device is set up: stereo, quad, 5.1 or 7.1. Stereo without a device.</summary>
    Auto,

    /// <summary>Two speakers in front.</summary>
    Stereo,

    /// <summary>Headphones: sounds in the world are heard all round the head, behind and above too.</summary>
    Headphones,

    /// <summary>Two speakers in front and two behind.</summary>
    Quad,

    /// <summary>Left, right and centre in front, two at the sides towards the back, and a subwoofer.</summary>
    Surround51,

    /// <summary>As 5.1, with two at the sides and two behind.</summary>
    Surround71,
}

/// <summary>The player's own choice of speakers, kept in <see cref="UserData"/> as <c>AudioSpeakers.json</c>.</summary>
internal sealed class AudioSpeakers
{
    [JsonConverter(typeof(JsonStringEnumConverter<Speakers>))]
    public Speakers Speakers { get; set; }

    /// <summary>The speakers <c>--speakers</c> names.</summary>
    public static Speakers Named(string text) => text switch
    {
        "stereo" => Super.Speakers.Stereo,
        "headphones" => Super.Speakers.Headphones,
        "quad" => Super.Speakers.Quad,
        "5.1" => Super.Speakers.Surround51,
        "7.1" => Super.Speakers.Surround71,
        _ => throw new ArgumentException($"--speakers needs stereo, headphones, quad, 5.1 or 7.1, not '{text}'."),
    };
}
