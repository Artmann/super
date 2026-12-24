using System.Diagnostics.CodeAnalysis;
using System.Runtime.Versioning;
using Microsoft.Extensions.DependencyInjection;
using Rendition;

namespace Super;

/// <summary>
/// What <see cref="Game.Run{TGame}"/> does in a browser: builds the game, hands it to the page, and returns. The page
/// plays it a frame at a time through <see cref="WebExports"/> from then on.
/// </summary>
internal static class WebGame
{
    /// <summary>
    /// Where <see cref="UserData"/> keeps its files in the browser. It is in the page's memory, and
    /// <see cref="KeptUserData"/> copies it to the page's storage and back.
    /// </summary>
    internal const string UserDataFolder = "/user-data";

    // The runs without a window, and the options that only go with them.
    private static readonly HashSet<string> DesktopOnly =
    [
        "--screenshot", "--record", "--seconds", "--fps", "--profile", "--frames", "--ticks", "--neutral-lut", "--bake",
        "--bake-check", "--bake-quality", "--check-content",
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
        string gameId = Game.CheckedId(options);
        Game.ApplyGraphicsArguments(options.Graphics, arguments, gpu: null);

        // The page owns the game from here until it closes, so nothing disposes it.
        var host = new GameHost<TGame>(
            seed, options.TicksPerSecond, KeepUserData(arguments, gameId, services), arguments.UserDataFolder ?? UserDataFolder,
            Random.Shared.Next(), options.Graphics);
        Game.Prepare(host, arguments, options);

        // The page's speakers, which the frames fill. They play once the player clicks or presses a key.
        host.Audio.Device.UseOutput(new WebSpeakers(), Console.Error);
        var input = new DomInput(host.Input, host.Stats) { Log = arguments.LogInput ? Console.Out : null };
        // The canvas gets its real size from the page as the frames start; the renderer follows it.
        var scene = new SceneRenderer(new RendererOptions
        {
            Surface = RendererSurface.Canvas(),
            Width = Math.Max(1, host.ScreenWidth),
            Height = Math.Max(1, host.ScreenHeight),
            ShadowResolution = options.Graphics.Shadowing.ShadowResolution,
            RenderScale = options.Graphics.Screen.RenderScale,
            Upscaler = options.Graphics.Screen.Upscaler,
        });
        WebExports.Begin(new BrowserPlay(host, scene), input, new DomGamepad(host.Input));
    }

    /// <summary>
    /// The game's services, after user data that lasts in the page's storage, so the game can still swap it. A folder
    /// given with <c>?user-data</c> is only in memory, for a run that mustn't touch the player's own.
    /// </summary>
    [SupportedOSPlatform("browser")]
    private static Action<IServiceCollection>? KeepUserData(GameArguments arguments, string gameId, Action<IServiceCollection>? services)
    {
        if (arguments.UserDataFolder is not null)
        {
            return services;
        }

        var kept = KeptUserData.Open(UserDataFolder, gameId, new WebStorage());
        return collection =>
        {
            collection.AddSingleton(kept);
            services?.Invoke(collection);
        };
    }
}
