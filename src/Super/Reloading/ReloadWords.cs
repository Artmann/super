using System.Globalization;

namespace Super;

/// <summary>What the line about reloads is about.</summary>
internal enum ReloadState
{
    None,
    CodeWaits,
    ShadersBroken,
    ShadersMoved,
    ContentBroken,
    Applying,
    UpToDate,
}

/// <summary>Everything the line's text depends on, so an equal one has the same text.</summary>
/// <param name="Subject">What the state is about: the saves, the shaders, or what last changed.</param>
/// <param name="Age">How long ago that was, from <see cref="ReloadWords.AgeSteps"/>.</param>
internal readonly record struct ReloadStanding(ReloadState State, object? Subject = null, int Age = 0);

/// <summary>The texts of the line about reloads.</summary>
internal static class ReloadWords
{
    /// <summary>The line for how things stand.</summary>
    /// <param name="code">How saved code gets into the game, which decides what to do about code that waits.</param>
    public static ReloadLine Write(ReloadStanding standing, CodeReloads code)
    {
        switch (standing.State)
        {
            case ReloadState.CodeWaits:
                return new ReloadLine(ReloadTone.Bad, Waiting((PendingSaves)standing.Subject!, code));
            case ReloadState.ShadersBroken:
                var broken = (IReadOnlyList<string>)standing.Subject!;
                return new ReloadLine(ReloadTone.Bad, $"{Names(broken[0], broken.Count)} not reloaded · see the console");
            case ReloadState.ShadersMoved:
                return new ReloadLine(ReloadTone.Bad, "Shaders are from another commit · restart to use them");
            case ReloadState.ContentBroken:
                return new ReloadLine(ReloadTone.Bad, "Content not reloaded · see the console");
            case ReloadState.Applying:
                var applying = (PendingSaves)standing.Subject!;
                return new ReloadLine(ReloadTone.Busy, $"Applying {Names(applying.Newest, applying.Count)}…");
            default:
                return new ReloadLine(ReloadTone.Good, $"Up to date · {standing.Subject} {AgeText(standing.Age)}");
        }
    }

    /// <summary>
    /// An age in whole seconds, in steps that grow with it: none under ten seconds, then tens of seconds, minutes and
    /// hours. Each step draws a frame in a window that rests, and nobody needs the exact second.
    /// </summary>
    public static int AgeSteps(TimeSpan age)
    {
        int seconds = (int)age.TotalSeconds;
        int step = seconds < 60 ? 10 : seconds < 3600 ? 60 : 3600;
        return seconds / step * step;
    }

    private static string Waiting(PendingSaves pending, CodeReloads code)
    {
        string names = Names(pending.Newest, pending.Count);
        string them = pending.Count == 1 ? "it" : "them";
        return code switch
        {
            CodeReloads.DotnetWatch => $"{names} not applied · check the dotnet watch console",
            CodeReloads.Ide => $"{names} changed · apply {them} with hot reload",
            _ => $"{names} changed · restart to use {them}",
        };
    }

    private static string Names(string first, int count) =>
        count == 1 ? first : string.Create(CultureInfo.InvariantCulture, $"{first} and {count - 1} more");

    private static string AgeText(int seconds) => seconds switch
    {
        0 => "just now",
        < 60 => string.Create(CultureInfo.InvariantCulture, $"{seconds} s ago"),
        < 3600 => string.Create(CultureInfo.InvariantCulture, $"{seconds / 60} min ago"),
        _ => string.Create(CultureInfo.InvariantCulture, $"{seconds / 3600} h ago"),
    };
}
