using Super;
using Super.Ui;

namespace Gallery;

/// <summary>
/// What two keys change during play, to show the reflection probes catching up without stopping the game: L puts the
/// chapel's lantern out and lights it again, and C dims the sky. The probes the change reaches take new pictures over
/// the next few frames.
/// </summary>
public sealed class LiveChanges
{
    /// <summary>How bright the sky is with C pressed, against 1 for a clear day.</summary>
    private const float DimSkyBrightness = 0.3f;

    /// <summary>
    /// Key presses for profiling the probes catching up. A profile from a shot's tick warms up for 60 ticks first, and
    /// each press comes 15 ticks after that, 30 frames into the measured ones. "dim" dims the sky in the colour room
    /// (tick 1065), which photographs every probe again. "lantern" puts the chapel's lantern out (tick 2415), which
    /// photographs the probes it reached again.
    /// </summary>
    public static IReadOnlyDictionary<string, InputScript> Scripts => new Dictionary<string, InputScript>
    {
        ["dim"] = new InputScript().Wait(1065 + 75).Press(Key.C),
        ["lantern"] = new InputScript().Wait(2415 + 75).Press(Key.L),
    };

    public bool LanternLit { get; private set; } = true;

    public bool SkyDimmed { get; private set; }

    public float SkyBrightness => SkyDimmed ? DimSkyBrightness : 1f;

    /// <summary>Adds L and C to the demo's keys, each in bold while its change is on.</summary>
    public void AddTo(DemoKeys keys) => keys
        .Toggle(Key.L, "Lantern lit", () => LanternLit, lit => LanternLit = lit)
        .Toggle(Key.C, "Dim sky", () => SkyDimmed, dimmed => SkyDimmed = dimmed);
}
