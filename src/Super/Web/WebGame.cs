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

    /// <summary>
    /// The sentence for the first argument a browser can't run, or null when it can run them all. The game still starts:
    /// a query string is easy to get wrong, and a page that stays blank says nothing.
    /// </summary>
    public static string? Refuse(GameArguments arguments)
    {
        (bool Given, string Option)[] desktopOnly =
        [
            (arguments.ScreenshotPath is not null, "--screenshot"),
            (arguments.RecordPath is not null, "--record"),
            (arguments.ProfilePath is not null, "--profile"),
            (arguments.Bake, "--bake"),
            (arguments.BakeCheck, "--bake-check"),
        ];
        foreach (var (given, option) in desktopOnly)
        {
            if (given)
            {
                return $"A browser can't run {option}, which needs the desktop, so the game plays instead.";
            }
        }

        return null;
    }

    [SupportedOSPlatform("browser")]
    public static void Start<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TGame>(
        GameOptions options, Action<IServiceCollection>? services, GameArguments arguments)
        where TGame : class, IGame
    {
        if (Refuse(arguments) is { } refusal)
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
