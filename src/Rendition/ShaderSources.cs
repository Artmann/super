using System.Diagnostics;
using System.Text.RegularExpressions;

namespace Rendition;

/// <summary>
/// Where the compiled shaders in a folder came from and how to compile them again, read from the <c>.sources</c>
/// files that Shaders.targets leaves there: one for each project with shaders.
/// </summary>
internal sealed partial class ShaderSources
{
    private static readonly string[] StageExtensions = [".vert", ".frag", ".comp"];

    private readonly string _outputFolder;
    private readonly Source[] _sources;

    private ShaderSources(string outputFolder, Source[] sources)
    {
        _outputFolder = outputFolder;
        _sources = sources;
    }

    /// <summary>Every folder a saved file could be in: the stage files' and the includes'.</summary>
    public IEnumerable<string> Folders => _sources
        .SelectMany(source => new[] { source.Folder, source.IncludeFolder })
        .Distinct(StringComparer.OrdinalIgnoreCase);

    /// <summary>Null when the folder names no sources, or they aren't there, as in a published game.</summary>
    public static ShaderSources? Read(string outputFolder)
    {
        if (!Directory.Exists(outputFolder))
        {
            return null;
        }

        var sources = new List<Source>();
        foreach (string file in Directory.EnumerateFiles(outputFolder, "*.sources").Order(StringComparer.OrdinalIgnoreCase))
        {
            string[] lines = File.ReadAllLines(file);
            if (lines.Length >= 4 && Directory.Exists(lines[3]))
            {
                // The lines after name the surface shaders built again for the mirror and for the shadow maps, by file
                // name, between commas: mirrors=a.frag,b.frag and shadows=a.frag.
                sources.Add(new Source(lines[0], lines[1], lines[2], Path.GetFullPath(lines[3]))
                {
                    Mirrored = Listed(lines, "mirrors="),
                    Shadowed = Listed(lines, "shadows="),
                });
            }
        }

        return sources.Count == 0 ? null : new ShaderSources(outputFolder, [.. sources]);
    }

    // The names a .sources file lists on its line that starts with this prefix, or none.
    private static string[] Listed(string[] lines, string prefix)
    {
        string? line = lines.Skip(4).FirstOrDefault(listed => listed.StartsWith(prefix, StringComparison.Ordinal));
        return line is null ? [] : line[prefix.Length..].Split(',', StringSplitOptions.RemoveEmptyEntries);
    }

    /// <summary>
    /// Every shader these saved files are part of: a stage file itself, and for any other file each stage file that
    /// includes it, directly or through another include.
    /// </summary>
    public List<Stage> StagesFor(IReadOnlyCollection<string> saved)
    {
        var savedPaths = new HashSet<string>(saved.Select(Path.GetFullPath), StringComparer.OrdinalIgnoreCase);
        var stages = new List<Stage>();
        foreach (var source in _sources)
        {
            if (!Directory.Exists(source.Folder))
            {
                continue;
            }

            foreach (string stage in Directory.EnumerateFiles(source.Folder).Order(StringComparer.OrdinalIgnoreCase))
            {
                if (!StageExtensions.Contains(Path.GetExtension(stage), StringComparer.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (savedPaths.Contains(stage) || Includes(stage, source).Overlaps(savedPaths))
                {
                    stages.Add(new Stage(source, stage));
                    stages.AddRange(Variants(source, stage));
                }
            }
        }

        return stages;
    }

    // A surface shader's vertex part is compiled twice more, and a surface shader the game lists as a SurfaceMirror or a
    // SurfaceShadow once more for each, as Shaders.targets does.
    private static IEnumerable<Stage> Variants(Source source, string path)
    {
        if (source.Mirrored.Contains(Path.GetFileName(path), StringComparer.OrdinalIgnoreCase))
        {
            yield return new Stage(source, path, "SURFACE_MIRROR", SurfaceMirrorNames.For(path));
        }

        if (source.Shadowed.Contains(Path.GetFileName(path), StringComparer.OrdinalIgnoreCase))
        {
            yield return new Stage(source, path, "SURFACE_SHADOW", SurfaceShadowNames.For(path));
        }

        if (!path.EndsWith(SurfaceVertexNames.Plain, StringComparison.OrdinalIgnoreCase))
        {
            yield break;
        }

        string file = Path.GetFileName(path);
        string fragment = file[..^SurfaceVertexNames.Plain.Length] + ".frag";
        yield return new Stage(source, path, "SURFACE_CHANNELS", SurfaceVertexNames.For(fragment, SurfaceVertexNames.Channels));
        yield return new Stage(source, path, "SURFACE_SHADOW", SurfaceVertexNames.For(fragment, SurfaceVertexNames.Shadow));
    }

    /// <summary>
    /// Compiles one shader beside the compiled one, and at the same time again without optimizing as its layout, which
    /// keeps the names its bindings are found by, as the build does. Then swaps both in, so a failed compile leaves the
    /// old files. Returns what went wrong, or null.
    /// </summary>
    public string? Compile(Stage stage)
    {
        string target = Path.Combine(_outputFolder, stage.Name + ".spv");
        string layout = Path.Combine(_outputFolder, stage.Name + ".layout.spv");
        string? error;
        try
        {
            // Two glslc runs side by side, so a reload takes about as long as one, both waited for before either
            // file is touched.
            using var optimized = new GlslcRun(Command(stage, target + ".new", optimize: true));
            using var unoptimized = new GlslcRun(Command(stage, layout + ".new", optimize: false));
            string? first = optimized.Finish();
            string? second = unoptimized.Finish();
            error = first ?? second;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException)
        {
            error = $"Could not run {stage.Source.Glslc}: {e.Message}";
        }

        if (error is not null)
        {
            Discard(target + ".new", layout + ".new");
            return error;
        }

        try
        {
            File.Move(layout + ".new", layout, overwrite: true);
            File.Move(target + ".new", target, overwrite: true);
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The layout may already be the new one; the next save that swaps both in puts them together again.
            Discard(target + ".new", layout + ".new");
            return $"Could not replace the compiled {stage.Name}: {e.Message} Save it again.";
        }
    }

    // Deletes what a failed compile left; one that can't be deleted now is written over by the next.
    private static void Discard(params ReadOnlySpan<string> files)
    {
        foreach (string file in files)
        {
            try
            {
                File.Delete(file);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    // A glslc run, with what it prints read as it goes so a full pipe never stops it.
    private sealed class GlslcRun : IDisposable
    {
        private readonly Process _process;
        private readonly Task<string> _output;
        private readonly Task<string> _error;

        public GlslcRun(ProcessStartInfo command)
        {
            _process = Process.Start(command)!;
            _output = _process.StandardOutput.ReadToEndAsync();
            _error = _process.StandardError.ReadToEndAsync();
        }

        // Waits for the run and returns what it said when it failed, or null.
        public string? Finish()
        {
            _process.WaitForExit();
            return _process.ExitCode == 0 ? null : _error.Result + _output.Result;
        }

        public void Dispose() => _process.Dispose();
    }

    // The layout is built with the same flags but -O, as Shaders.targets builds it.
    private static ProcessStartInfo Command(Stage stage, string output, bool optimize)
    {
        var source = stage.Source;
        var start = new ProcessStartInfo(source.Glslc)
        {
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (string flag in source.Flags.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (optimize || flag != "-O")
            {
                start.ArgumentList.Add(flag);
            }
        }

        if (stage.Define is { } define)
        {
            start.ArgumentList.Add("-D" + define);
        }

        start.ArgumentList.Add("-I");
        start.ArgumentList.Add(source.IncludeFolder);
        start.ArgumentList.Add(stage.Path);
        start.ArgumentList.Add("-o");
        start.ArgumentList.Add(output);
        return start;
    }

    /// <summary>Every file a shader includes, directly or through another include, as glslc would find them.</summary>
    private static HashSet<string> Includes(string stage, Source source)
    {
        var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var left = new Stack<string>();
        left.Push(stage);
        while (left.Count > 0)
        {
            string file = left.Pop();
            string text;
            try
            {
                text = File.ReadAllText(file);
            }
            catch (IOException)
            {
                // Being saved right now. Its next save event compiles it.
                continue;
            }

            foreach (Match match in IncludeLine().Matches(text))
            {
                string name = match.Groups[1].Value;
                string beside = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, name));
                string included = File.Exists(beside) ? beside : Path.GetFullPath(Path.Combine(source.IncludeFolder, name));
                if (File.Exists(included) && found.Add(included))
                {
                    left.Push(included);
                }
            }
        }

        return found;
    }

    [GeneratedRegex("""^\s*#\s*include\s+"([^"]+)"\s*$""", RegexOptions.Multiline)]
    private static partial Regex IncludeLine();

    /// <summary>One project's shaders: the compiler, its flags, where includes are found and where the stage files are.</summary>
    internal sealed record Source(string Glslc, string Flags, string IncludeFolder, string Folder)
    {
        /// <summary>The file names of the surface shaders built for the mirror too, such as <c>terrain.frag</c>.</summary>
        public IReadOnlyList<string> Mirrored { get; init; } = [];

        /// <summary>The file names of the surface shaders built for the shadow maps too, such as <c>leaves.frag</c>.</summary>
        public IReadOnlyList<string> Shadowed { get; init; } = [];
    }

    /// <summary>
    /// One stage file to compile, such as <c>lighting.frag</c>, with a <paramref name="Define"/> and into a file
    /// named <paramref name="As"/> for another build of the same source.
    /// </summary>
    internal sealed record Stage(Source Source, string Path, string? Define = null, string? As = null)
    {
        /// <summary>The shader's name as <see cref="RendererAssets.ReloadShaders"/> wants it.</summary>
        public string Name => As ?? System.IO.Path.GetFileName(Path);
    }
}
