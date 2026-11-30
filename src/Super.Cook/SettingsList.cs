namespace Super.Cook;

/// <summary>
/// A setting whose list the <c>cook.json</c> rules and the sidecar add to rather than replace: the sidecar's items come
/// first, then the deepest <c>cook.json</c>'s, up to the root's, and within one <c>cook.json</c> a later rule's before an
/// earlier one's. A cooker that takes the first item that fits lets a nearer one win that way.
/// </summary>
/// <param name="Key">The setting, such as <c>materials</c>.</param>
/// <param name="PathFields">
/// The fields of each item that hold paths, such as <c>graph</c>, or <c>toon.ramp</c> inside an object. A path in a
/// <c>cook.json</c> is written from that file's folder, and is rewritten from the source's folder, the way the cooker
/// reads it. A field may hold one path or a list of them.
/// </param>
public sealed record SettingsList(string Key, IReadOnlyList<string> PathFields);
