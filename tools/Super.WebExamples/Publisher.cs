using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security;
using System.Text.RegularExpressions;

namespace Super.WebExamples;

/// <summary>
/// Publishes examples into the gallery's folder: each one's page in a folder of its name, its card's picture in
/// <c>pictures</c>, and what dotnet printed in <c>logs</c>. One MSBuild run publishes them all side by side, so the
/// engine's projects build once for all of them. That run builds in <c>publish/browser-build</c>, away from each
/// project's <c>bin</c> and <c>obj</c>, so the desktop builds for the pictures, and the ones made while working on a
/// game, never take turns with it rebuilding the engine.
/// </summary>
internal sealed partial class Publisher(string root, string gallery, WebExamplesOptions options)
{
    /// <summary>The size of a card's picture, which the page shows at half that or less.</summary>
    public const string PictureSize = "640x360";

    /// <summary>How many pictures are taken at once. Each runs a game on the GPU, so a few at a time beats all at once.</summary>
    private static readonly int PicturesAtOnce = Math.Clamp(Environment.ProcessorCount / 4, 1, 4);

    private string Logs => Path.Combine(gallery, "logs");

    /// <summary>Where the browser builds go, in the artifacts layout: a folder for each project in <c>bin</c>, <c>obj</c> and <c>publish</c>.</summary>
    private string Builds => Path.Combine(root, "publish", "browser-build");

    /// <summary>
    /// Publishes the examples for the browser into the gallery, and returns those that published. Each one that didn't
    /// is said, with what dotnet said about it in its log.
    /// </summary>
    public async Task<IReadOnlyList<Example>> Publish(IReadOnlyList<Example> examples)
    {
        Directory.CreateDirectory(Logs);
        foreach (var example in examples)
        {
            File.Delete(Log(example));
        }

        var aot = options.Aot ? "true" : "false";
        var log = Path.Combine(Logs, "publish.log");
        File.Delete(log);
        var finished = new ConcurrentDictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        await Run(log, line => SayPublished(line, finished), "msbuild", WriteTraversal("publish", examples), "-restore",
            "-t:Publish", "-m", "-nologo", "-v:m", "-p:Configuration=Release", "-p:RuntimeIdentifier=browser-wasm",
            "-p:_CommandLineDefinedRuntimeIdentifier=true", $"-p:RunAOTCompilation={aot}", "-p:_IsPublishing=true",
            "-p:UseArtifactsOutput=true", $"-p:ArtifactsPath={Builds}");

        var output = await File.ReadAllLinesAsync(log);
        var published = new List<Example>();
        foreach (var example in examples)
        {
            // The bundle from an earlier run is still there when this one fails, so the line publish prints says
            // whether it worked.
            if (!finished.ContainsKey(example.Name))
            {
                await File.WriteAllLinesAsync(Log(example), WhatWentWrong(output, example));
                Console.WriteLine($"  {example.Name} didn't publish. What dotnet said is in {Log(example)}");
                continue;
            }

            Mirror(Bundle(example), Path.Combine(gallery, example.Name));
            published.Add(example);
        }

        return published;
    }

    /// <summary>
    /// Takes the cards' pictures on the desktop, for the examples whose published page changed since their picture
    /// was taken. Says which failed; the gallery shows those without a picture.
    /// </summary>
    public async Task TakePictures(IReadOnlyList<Example> examples)
    {
        // A page that was just published is read for the first time here, which the virus scanner makes slow, so they
        // are read side by side.
        var stale = examples.AsParallel().AsOrdered()
            .Where(example => !PictureStamp.IsCurrent(Picture(example), Path.Combine(gallery, example.Name)))
            .ToList();
        if (stale.Count == 0)
        {
            Console.WriteLine("Every picture is of the page as it's published now.");
            return;
        }

        Console.WriteLine($"Taking {stale.Count} pictures on the desktop");
        Directory.CreateDirectory(Path.Combine(gallery, "pictures"));
        var log = Path.Combine(Logs, "desktop.log");
        File.Delete(log);
        var programs = new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        await Run(log, line => NoteBuilt(line, programs), "msbuild", WriteTraversal("desktop", stale), "-restore",
            "-t:Build", "-m", "-nologo", "-v:m", "-p:Configuration=Release");

        await Parallel.ForEachAsync(stale, new ParallelOptions { MaxDegreeOfParallelism = PicturesAtOnce }, async (example, _) =>
        {
            var picture = Picture(example);
            File.Delete(picture);
            // The built program is run itself, since dotnet run spends a second or two reading the project first, and
            // without validation, which about doubles how long a shot takes and isn't what a card's picture is for.
            if (programs.TryGetValue(Path.GetFullPath(example.Project), out var program) && await Run(Log(example), null,
                program, "--screenshot", picture, "--size", PictureSize, "--seed", "1", "--ticks", "120", "--no-validate"))
            {
                PictureStamp.Write(picture, Path.Combine(gallery, example.Name));
            }
            else
            {
                Console.WriteLine($"  {example.Name}'s picture failed. What dotnet said is in {Log(example)}, and {log}");
            }
        });
    }

    /// <summary>
    /// An MSBuild project that restores the projects in one go, the way a solution does, then builds or publishes them
    /// side by side. MSBuild builds a project they share once, and the others wait for it rather than race. Restoring
    /// them one after another took three times as long, since each walked the engine's projects again.
    /// </summary>
    internal static string Traversal(IReadOnlyCollection<string> projects)
    {
        var items = string.Join(Environment.NewLine,
            projects.Select(project => $"    <Example Include=\"{SecurityElement.Escape(project)}\" />"));
        var restore = SecurityElement.Escape(string.Join(';', projects));
        return $"""
            <Project>
              <ItemGroup>
            {items}
              </ItemGroup>
              <PropertyGroup>
                <RestoreGraphProjectInput>{restore}</RestoreGraphProjectInput>
              </PropertyGroup>
              <Import Project="$(MSBuildToolsPath)\NuGet.targets" />
              <Target Name="Build">
                <MSBuild Projects="@(Example)" Targets="Build" BuildInParallel="true" ContinueOnError="true">
                  <Output TaskParameter="TargetOutputs" ItemName="Built" />
                </MSBuild>
                <Message Importance="high" Text="Built %(Built.MSBuildSourceProjectFile) -> %(Built.Identity)" />
              </Target>
              <Target Name="Publish">
                <MSBuild Projects="@(Example)" Targets="Publish" BuildInParallel="true" ContinueOnError="true" />
              </Target>
            </Project>
            """;
    }

    /// <summary>
    /// The lines of a run over many examples that bear on <paramref name="example"/>: those that name its project,
    /// and every error, since one in a project they share stops them all.
    /// </summary>
    internal static IEnumerable<string> WhatWentWrong(IEnumerable<string> output, Example example) =>
        output.Where(line => line.Contains(example.Project, StringComparison.OrdinalIgnoreCase) || line.Contains(": error ", StringComparison.Ordinal))
            .Distinct();

    /// <summary>Writes a traversal of the examples into the logs folder, and returns its path.</summary>
    private string WriteTraversal(string name, IEnumerable<Example> examples)
    {
        var file = Path.Combine(Logs, name + ".proj");
        File.WriteAllText(file, Traversal(examples.Select(example => example.Project).ToList()));
        return file;
    }

    /// <summary>
    /// Where the runtime makes the example's page, which publish then copies to its publish folder. The runtime makes
    /// this folder afresh each time the page changes, so unlike the publish folder it holds nothing a page from before
    /// left behind.
    /// </summary>
    private string Bundle(Example example) =>
        Path.Combine(Builds, "bin", example.Name, "release_browser-wasm", "AppBundle");

    private string Log(Example example) => Path.Combine(Logs, example.Name + ".log");

    private string Picture(Example example) => Path.Combine(gallery, "pictures", example.Name + ".png");

    /// <summary>
    /// Says each example as MSBuild finishes publishing it, so a long run shows it's getting somewhere, and notes it in
    /// <paramref name="finished"/>.
    /// </summary>
    private static void SayPublished(string line, ConcurrentDictionary<string, bool> finished)
    {
        var published = PublishedLine().Match(line);
        if (published.Success && finished.TryAdd(published.Groups["name"].Value, true))
        {
            Console.WriteLine($"  {published.Groups["name"].Value}");
        }
    }

    /// <summary>Notes the program the desktop build made for each project, from the line the traversal prints for it.</summary>
    private static void NoteBuilt(string line, ConcurrentDictionary<string, string> programs)
    {
        var built = BuiltLine().Match(line);
        if (built.Success)
        {
            programs[Path.GetFullPath(built.Groups["project"].Value)] = built.Groups["program"].Value.Trim();
        }
    }

    /// <summary>
    /// Makes <paramref name="to"/> hold what <paramref name="from"/> holds, leaving out the runtime's <c>.stamp</c>.
    /// Each file gets a second name rather than a copy, or a copy where the drive can't. A file whose size and time
    /// already match is left alone, which is nearly all of them after a small change, and a file that isn't in
    /// <paramref name="from"/> any more is deleted. Nothing writes into a published file; a new one replaces it.
    /// </summary>
    internal static void Mirror(string from, string to)
    {
        var kept = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(from, file);
            if (relative == ".stamp")
            {
                continue;
            }

            kept.Add(relative);
            var target = Path.Combine(to, relative);
            if (Same(file, target))
            {
                continue;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Delete(target);
            if (!Super.Cook.HardLink.TryCreate(file, target))
            {
                File.Copy(file, target);
            }
        }

        if (!Directory.Exists(to))
        {
            return;
        }

        foreach (var file in Directory.EnumerateFiles(to, "*", SearchOption.AllDirectories).ToList())
        {
            if (!kept.Contains(Path.GetRelativePath(to, file)))
            {
                File.Delete(file);
            }
        }
    }

    private static bool Same(string file, string target)
    {
        var source = new FileInfo(file);
        var existing = new FileInfo(target);
        return existing.Exists && existing.Length == source.Length && existing.LastWriteTimeUtc == source.LastWriteTimeUtc;
    }

    /// <summary>
    /// Runs dotnet from the repository's root, adding what it prints to the log and handing each line to
    /// <paramref name="line"/>. True when it exits with 0.
    /// </summary>
    private async Task<bool> Run(string log, Action<string>? line, params string[] arguments)
    {
        var start = new ProcessStartInfo("dotnet", arguments)
        {
            WorkingDirectory = root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        // The output is read to its end. MSBuild nodes this build starts would hold it open for the 15 minutes they
        // wait to be reused, whenever no nodes were running already.
        start.Environment["MSBUILDDISABLENODEREUSE"] = "1";

        await using var writer = new StreamWriter(log, append: true);
        await writer.WriteLineAsync($"> dotnet {string.Join(' ', arguments)}");
        using var process = Process.Start(start) ?? throw new InvalidOperationException("dotnet didn't start.");
        await Task.WhenAll(Copy(process.StandardOutput), Copy(process.StandardError));
        await process.WaitForExitAsync();
        return process.ExitCode == 0;

        async Task Copy(StreamReader from)
        {
            while (await from.ReadLineAsync() is { } text)
            {
                lock (writer)
                {
                    writer.WriteLine(text);
                }

                line?.Invoke(text);
            }
        }
    }

    /// <summary>The line the browser build prints for a published game, such as <c>  Reef -> bin\...\publish\ (serve this folder; ...)</c>.</summary>
    [GeneratedRegex(@"^\s*(?<name>\w+) -> .*\(serve this folder")]
    private static partial Regex PublishedLine();

    /// <summary>The line the traversal prints for each project it built, such as <c>Built C:\...\Reef.csproj -> C:\...\Reef.dll</c>.</summary>
    [GeneratedRegex(@"^\s*Built (?<project>.+?) -> (?<program>.+)$")]
    private static partial Regex BuiltLine();
}
