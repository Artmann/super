namespace Super.WebExamples;

/// <summary>What the command was asked to do, read from its arguments.</summary>
internal sealed record WebExamplesOptions
{
    public const string Usage = """
        Publishes every example for the browser, writes a gallery page that plays them, then serves it and opens it
        in the browser.

        Usage: dotnet run -c Release --project tools/Super.WebExamples -- [options]

          --only A,B       Publishes only these examples. The others already published stay in the gallery.
          --aot            Compiles ahead of time: faster frames, but several minutes an example.
          --own-trim       Trims and publishes each example by itself, as dotnet publish does, so each page is as
                           it ships. Slower: by default they are trimmed together, which keeps what any of them
                           uses, and those that use the same assemblies share one published runtime.
          --no-pictures    Skips the desktop screenshot each card shows.
          --no-serve       Stops once the gallery is written, without serving it.
          --check          Plays each published example in a headless Chrome on this GPU and fails when one logs
                           an error, doesn't start or draws nothing. Prints each one's frame times.
          serve            Serves what was published before, without publishing anything.
          check            Checks what was published before, without publishing or serving anything.
        """;

    /// <summary>The examples to publish, or every one when empty.</summary>
    public IReadOnlyList<string> Only { get; init; } = [];

    /// <summary>Whether the publish compiles to WebAssembly ahead of time.</summary>
    public bool Aot { get; init; }

    /// <summary>Whether each example is trimmed by itself rather than all of them together.</summary>
    public bool OwnTrim { get; init; }

    /// <summary>Whether each example gets a desktop screenshot for its card.</summary>
    public bool Pictures { get; init; } = true;

    /// <summary>Whether to publish anything at all, which is false for <c>serve</c>.</summary>
    public bool Publish { get; init; } = true;

    /// <summary>Whether to serve the gallery afterwards, which is false for <c>--no-serve</c>.</summary>
    public bool Serve { get; init; } = true;

    /// <summary>Whether to play each example in Chrome and say which failed, which <c>--check</c> and <c>check</c> ask for.</summary>
    public bool Check { get; init; }

    /// <summary>Whether the arguments asked for the usage.</summary>
    public bool Help { get; init; }

    /// <summary>Reads the arguments. Throws <see cref="ArgumentException"/> for one it doesn't know.</summary>
    public static WebExamplesOptions Parse(IReadOnlyList<string> args)
    {
        var options = new WebExamplesOptions();
        for (int i = 0; i < args.Count; i++)
        {
            if (args[i] == "--only")
            {
                if (i + 1 == args.Count)
                {
                    throw new ArgumentException("--only needs the examples' names, such as --only Hamlet,Reef.");
                }

                options = options with { Only = SplitNames(args[++i]) };
            }
            else
            {
                options = WithFlag(options, args[i]);
            }
        }

        return options;
    }

    private static WebExamplesOptions WithFlag(WebExamplesOptions options, string flag) => flag switch
    {
        "--aot" => options with { Aot = true },
        "--own-trim" => options with { OwnTrim = true },
        "--no-pictures" => options with { Pictures = false },
        "--no-serve" => options with { Serve = false },
        "--check" => options with { Check = true },
        "serve" => options with { Publish = false, Serve = true },
        "check" => options with { Publish = false, Serve = false, Check = true },
        "-h" or "--help" => options with { Help = true },
        _ => throw new ArgumentException($"Unknown argument '{flag}'. Run with --help for the options."),
    };

    private static string[] SplitNames(string names) =>
        names.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
