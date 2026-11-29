using System.Diagnostics.CodeAnalysis;
using System.Runtime.Versioning;
using Microsoft.Extensions.DependencyInjection;

namespace Super;

/// <summary>
/// What <see cref="Game.Run{TGame}"/> does in a browser: builds the game, hands it to the page, and returns. The page
/// plays it a frame at a time through <see cref="WebExports"/> from then on.
/// </summary>
internal static class WebGame
{
    /// <summary>
    /// Where <see cref="UserData"/> keeps its files in the browser. It is in the page's memory, so it lasts until the page
    /// reloads.
    /// </summary>
    internal const string UserDataFolder = "/user-data";

    // The runs without a window, and the options that only go with them.
    private static readonly HashSet<string> DesktopOnly =
    [
        "--screenshot", "--record", "--seconds", "--fps", "--profile", "--frames", "--ticks", "--neutral-lut", "--bake",
        "--bake-check", "--bake-quality",
    ];

    /// <summary>
    /// The page's arguments without the ones a browser can't run, and the sentence for the first of those, or null when
    /// there were none. They are left out before parsing, since some can't be parsed without others, such as
    /// <c>--record</c> without <c>--seconds</c>. The game still starts: a query string is easy to get wrong, and a page
    /// that stays blank says nothing.
    /// </summary>
    public static (GameArguments Arguments, string? Refusal) Arguments(IReadOnlyList<string> args)
    {
        var kept = new List<string>();
        string? refused = null;
        for (int i = 0; i < args.Count; i++)
        {
            if (!DesktopOnly.Contains(args[i]))
            {
                kept.Add(args[i]);
                continue;
            }

            refused ??= args[i];
            bool hasValue = i + 1 < args.Count && !args[i + 1].StartsWith("--", StringComparison.Ordinal);
            if (hasValue)
            {
                i++;
            }
        }

        string? refusal = refused is null ? null : $"A browser can't run {refused}, which needs the desktop, so the game plays instead.";
        return (GameArguments.Parse(kept.ToArray()), refusal);
    }

    [SupportedOSPlatform("browser")]
    public static void Start<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TGame>(
        GameOptions options, Action<IServiceCollection>? services, IReadOnlyList<string> args)
        where TGame : class, IGame
    {
        var (arguments, refusal) = Arguments(args);
        if (refusal is not null)
        {
            Console.WriteLine(refusal);
        }

        int seed = Game.ChooseSeed(arguments, options);
        Game.CheckedId(options);
        Game.ApplyGraphicsArguments(options.Graphics, arguments, gpu: null);

        // The page owns the game from here until it closes, so nothing disposes it.
        var host = new GameHost<TGame>(
            seed, options.TicksPerSecond, services, arguments.UserDataFolder ?? UserDataFolder, Random.Shared.Next(), options.Graphics);
        Game.Prepare(host, arguments, options);
        var input = new DomInput(host.Input, host.Stats) { Log = arguments.LogInput ? Console.Out : null };
        WebExports.Begin(new BrowserPlay(host), input, new DomGamepad(host.Input));
    }
}
