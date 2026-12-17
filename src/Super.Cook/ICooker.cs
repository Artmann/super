using System.Text.Json.Nodes;

namespace Super.Cook;

/// <summary>Turns one kind of source into cooked content. Cooking must be a pure function of its input.</summary>
public interface ICooker
{
    /// <summary>The key a <c>cook.json</c> rule uses for this cooker's settings.</summary>
    string Id { get; }

    /// <summary>Bump this when the output for the same input changes, so cached results are dropped.</summary>
    int Version { get; }

    /// <summary>
    /// The version for a source with these settings. A cooker that uses some code only when a setting asks for it folds
    /// that code's version in here, so a change to it leaves the other sources cached. <see cref="Version"/> by default.
    /// </summary>
    int VersionFor(JsonObject settings) => Version;

    /// <summary>Lowercase, with the dot. The longest matching suffix wins.</summary>
    IReadOnlyList<string> Extensions { get; }

    /// <summary>
    /// How slow this cooker's sources usually are next to others', for a cook that hasn't timed them yet: those of a higher
    /// rank start first, and the biggest first among the same rank. Once a cook has timed them, the slowest start first.
    /// </summary>
    int StartRank => 0;

    /// <summary>
    /// Settings that hold lists the <c>cook.json</c> rules and the sidecar add to rather than replace, such as the model
    /// cooker's <c>materials</c>. None by default.
    /// </summary>
    IReadOnlyList<SettingsList> SettingsLists => [];

    void Cook(CookInput input, CookOutput output);
}
