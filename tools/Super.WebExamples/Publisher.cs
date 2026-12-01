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
        await Run(log, line => SayPublished(line, finished), ["msbuild", WriteTraversal("publish", examples), "-restore",
            "-t:Publish", "-m", "-nologo", "-v:m", "-p:Configuration=Release", "-p:RuntimeIdentifier=browser-wasm",
            "-p:_CommandLineDefinedRuntimeIdentifier=true", $"-p:RunAOTCompilation={aot}", "-p:_IsPublishing=true",
            "-p:UseArtifactsOutput=true", $"-p:ArtifactsPath={Builds}", .. SharedTrim(examples)]);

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
                foreach (var error in ItsErrors(output, example).Take(3))
                {
                    Console.WriteLine($"    {error}");
                }

                continue;
            }

            PageMirror.Mirror(Bundle(example), Path.Combine(gallery, example.Name));
            published.Add(example);
        }

        return published;
    }

    /// <summary>
    /// Takes the cards' pictures on the desktop, for the examples whose published page changed since their picture
    /// was taken. Says which failed; the gallery shows those with the picture they had, or none. False when every
    /// picture was current, so none was taken.
    /// </summary>
    public async Task<bool> TakePictures(IReadOnlyList<Example> examples)
    {
        // A page that was just published is read for the first time here, which the virus scanner makes slow, so they
        // are read side by side.
        var stale = examples.AsParallel().AsOrdered()
            .Where(example => !PictureStamp.IsCurrent(Picture(example), Path.Combine(gallery, example.Name)))
            .ToList();
        if (stale.Count == 0)
        {
            Console.WriteLine("Every picture is of the page as it's published now.");
            return false;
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
            if (!programs.TryGetValue(Path.GetFullPath(example.Project), out var program) || !await TakePicture(example, program))
            {
                Console.WriteLine($"  {example.Name}'s picture failed. What dotnet said is in {Log(example)}, and {log}");
            }
        });
        return true;
    }

    /// <summary>
    /// Takes one card's picture by running the built program itself, since dotnet run spends a second or two reading
    /// the project first, and without validation, which about doubles how long a shot takes and isn't what a card's
    /// picture is for. The gallery may be served while this runs, so the old picture stays until the new one is whole.
    /// </summary>
    private async Task<bool> TakePicture(Example example, string program)
    {
        var picture = Picture(example);
        var taking = Path.ChangeExtension(picture, ".new.png");
        File.Delete(taking);
        if (!await Run(Log(example), null, program, "--screenshot", taking, "--size", PictureSize, "--seed", "1",
            "--ticks", "120", "--no-validate") || !File.Exists(taking))
        {
            return false;
        }

        File.Move(taking, picture, overwrite: true);
        PictureStamp.Write(picture, Path.Combine(gallery, example.Name));
        return true;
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
                <MSBuild Projects="@(Example)" Targets="SuperTrimInputs" BuildInParallel="true" ContinueOnError="true" Condition="'$(SuperSharedTrim)' != ''">
                  <Output TaskParameter="TargetOutputs" ItemName="TrimInput" />
                </MSBuild>
                <ItemGroup>
                  <Trimmable Include="@(TrimInput->WithMetadataValue('SuperTrim', 'Settings'))" />
                </ItemGroup>
                <PropertyGroup>
                  <TrimmableList>@(Trimmable)</TrimmableList>
                  <Lead>$(TrimmableList.Split(';')[0])</Lead>
                </PropertyGroup>
                <MSBuild Projects="$(Lead)" Targets="SuperSharedTrim" Condition="'$(Lead)' != ''" ContinueOnError="true" />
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

    /// <summary>
    /// The errors MSBuild gave <paramref name="example"/>'s own project, each once and without the project's path that
    /// ends the line, such as Super.targets saying Jolt isn't built for WebAssembly.
    /// </summary>
    internal static IEnumerable<string> ItsErrors(IEnumerable<string> output, Example example) =>
        output.Where(line => line.Contains(": error ", StringComparison.Ordinal) && line.TrimEnd().EndsWith($"[{example.Project}]", StringComparison.OrdinalIgnoreCase))
            .Select(line => line.Trim()[..^(example.Project.Length + 2)].TrimEnd())
            .Distinct();

    /// <summary>
    /// The properties that make the build trim the examples together with SharedTrim.targets, or none when each is to
    /// be trimmed by itself. A trim of them all keeps what any of them uses, so a page is a little bigger, about 6%
    /// for Shapes, but it takes 11 seconds where trimming them one by one took about a minute and a half.
    /// </summary>
    private string[] SharedTrim(IEnumerable<Example> examples) => options.OwnTrim ? [] :
    [
        $"-p:AfterMicrosoftNETSdkTargets={Path.Combine(root, "tools", "Super.WebExamples", "SharedTrim.targets")}",
        $"-p:SuperSharedTrim={WriteTrimList(examples)}",
    ];

    /// <summary>
    /// Writes the list of examples SharedTrim.targets trims together, and returns its path. The file is only rewritten
    /// when the list changes, since its time tells the trim whether to run again.
    /// </summary>
    private string WriteTrimList(IEnumerable<Example> examples)
    {
        var file = Path.Combine(Builds, "shared-trim", "examples.txt");
        var lines = string.Join('\n', examples.Select(example => Path.GetFullPath(example.Project)));
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        if (!File.Exists(file) || File.ReadAllText(file) != lines)
        {
            File.WriteAllText(file, lines);
        }

        return file;
    }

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
