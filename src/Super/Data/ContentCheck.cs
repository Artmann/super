using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;

namespace Super;

/// <summary>
/// The <c>--check-content</c> run: starts a game without a window, so it loads its catalogs, prints every mistake in
/// them, and writes the schemas of a game run from source. Nothing is ever drawn, so it needs no GPU.
/// </summary>
internal static class ContentCheck
{
    // The game's constructor and Load may draw random numbers, and a check should find the same each time.
    private const int DefaultSeed = 1;

    /// <summary>
    /// Checks a game's content and gives the exit code: 0 when all of it is right. Each mistake is a line of its own on
    /// <paramref name="output"/>, with the fix under it when a rule gave one, and what else there is to say goes to
    /// <paramref name="errors"/>.
    /// </summary>
    public static int Run<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TGame>(
        GameOptions options, GameArguments arguments, Action<IServiceCollection>? configure, TextWriter output, TextWriter errors)
        where TGame : class, IGame
    {
        int seed = arguments.Seed ?? options.Seed ?? DefaultSeed;
        var services = HostServices.Build<TGame>(
            seed, options.TicksPerSecond, configure, arguments.UserDataFolder, graphics: options.Graphics, savesFolder: arguments.SavesFolder);
        // Until the game is loaded there are only its services to close. The game closes them with itself.
        IDisposable running = services;
        int code = Run(services.Provider.GetRequiredService<Content>().Data, () => running = new GameHost<TGame>(seed, services), output, errors);
        Close(running, errors);
        return code;
    }

    /// <summary>
    /// Closes the game once its content is checked. Its own clean-up may count on a tick or a frame that never came, and
    /// that is no mistake in the content.
    /// </summary>
    private static void Close(IDisposable running, TextWriter errors)
    {
        try
        {
            running.Dispose();
        }
        catch (Exception problem)
        {
            errors.WriteLine($"The content was checked, but closing the game failed: {problem.GetType().Name}: {problem.Message}");
        }
    }

    private static int Run(ContentReader content, Action load, TextWriter output, TextWriter errors)
    {
        content.Mistakes.Noted = true;
        var problems = content.Mistakes.Found;
        string? stopped = Stopped(() =>
        {
            load();
            content.Scenes.ReadAll();
            content.RequireReferences();
        }, problems);
        // Without all of its catalogs a rule would find mistakes that aren't there.
        bool ruled = stopped is null && content.Mistakes.Rules.Run(errors, mistakes: problems.Count > 0);
        // Files two games read, or read again once content is mounted, give the same mistake twice.
        foreach (string problem in problems.Distinct())
        {
            output.WriteLine(problem);
        }

        if (stopped is not null)
        {
            errors.WriteLine($"The game stopped while it was loading, so what it loads after that wasn't checked and the schemas weren't written: {stopped}");
            if (content.Mistakes.Rules.Any)
            {
                errors.WriteLine("The game's own rules weren't checked either.");
            }

            return 1;
        }

        WriteSchemas(content.Live, errors);
        if (problems.Count > 0 || !ruled)
        {
            return 1;
        }

        var folders = content.Mistakes.Folders;
        output.WriteLine(folders.Count > 0 ? $"No mistakes in {string.Join(", ", folders)}." : "The game loads no data, so there's nothing to check.");
        return 0;
    }

    /// <summary>Writes the schemas. A checkout that can only be read, as in CI, is no mistake in the content.</summary>
    private static void WriteSchemas(ContentLive live, TextWriter errors)
    {
        try
        {
            live.WriteSchemas();
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
        {
            errors.WriteLine($"The schemas couldn't be written: {problem.Message}");
        }
    }

    /// <summary>Loads the game and says what stopped it, or null when nothing did.</summary>
    private static string? Stopped(Action load, List<string> problems)
    {
        try
        {
            load();
            return null;
        }
        catch (ContentException mistake)
        {
            // Something the game asks for by name, such as a model or the palette.
            problems.AddRange(mistake.Problems);
            return "the last problem above";
        }
        catch (Exception exception)
        {
            // Any other error is most likely the game missing a record that has a mistake.
            return $"{exception.GetType().Name}: {exception.Message}";
        }
    }
}
