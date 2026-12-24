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
    /// <paramref name="output"/>, and what else there is to say goes to <paramref name="errors"/>.
    /// </summary>
    public static int Run<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TGame>(
        GameOptions options, GameArguments arguments, Action<IServiceCollection>? configure, TextWriter output, TextWriter errors)
        where TGame : class, IGame
    {
        int seed = arguments.Seed ?? options.Seed ?? DefaultSeed;
        var services = HostServices.Build<TGame>(
            seed, options.TicksPerSecond, configure, arguments.UserDataFolder, graphics: options.Graphics, savesFolder: arguments.SavesFolder);
        try
        {
            return Run(services.Provider.GetRequiredService<Content>().Data, () => new GameHost<TGame>(seed, services).Dispose(), output, errors);
        }
        finally
        {
            services.Dispose();
        }
    }

    private static int Run(ContentReader content, Action load, TextWriter output, TextWriter errors)
    {
        content.Mistakes.Noted = true;
        var problems = content.Mistakes.Found;
        string? stopped = Stopped(load, problems);
        // Files two games read, or read again once content is mounted, give the same mistake twice.
        foreach (string problem in problems.Distinct())
        {
            output.WriteLine(problem);
        }

        if (stopped is not null)
        {
            errors.WriteLine($"The game stopped while it was loading, so what it loads after that wasn't checked and the schemas weren't written: {stopped}");
            return 1;
        }

        WriteSchemas(content.Live, errors);
        if (problems.Count > 0)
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
