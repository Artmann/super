using System.ComponentModel;

namespace Super;

/// <summary>
/// Development help for a game run from source: writes the schemas, runs <c>super-cook --watch</c>, and asks for a
/// reload whenever the cooked manifest is written again. It never runs without a window.
/// </summary>
internal sealed class ContentLive
{
    /// <summary>How long the cooked manifest must be quiet before a reload, since a cook can write it more than once.</summary>
    private static readonly TimeSpan ReloadQuietTime = TimeSpan.FromMilliseconds(100);

    private readonly Func<(string Folder, DevSettings Dev)?> _source;
    private readonly Action<string> _writeSchemas;
    private ContentWatcher? _watcher;
    private ICookProcess? _cook;
    private volatile bool _reloadWanted;
    private volatile bool _cookFailed;
    private bool _reloadFailed;
    private int _version;

    /// <param name="source">
    /// The cooked folder and what the build wrote beside it when the game runs from source, or null, as in a
    /// published game, when there's nothing to watch.
    /// </param>
    /// <param name="writeSchemas">Writes a schema for every catalog into a content root.</param>
    public ContentLive(Func<(string Folder, DevSettings Dev)?> source, Action<string> writeSchemas)
    {
        _source = source;
        _writeSchemas = writeSchemas;
        StartCook = (dev, outFolder) => new CookProcess(dev, outFolder, HeardCook);
    }

    /// <summary>Whether files are being watched. This never happens without a window.</summary>
    public bool IsLive => _watcher is not null;

    /// <summary>Starts <c>super-cook --watch</c> over the sources into the cooked folder. Tests swap it for a stand-in.</summary>
    public Func<DevSettings, string, ICookProcess> StartCook { get; set; }

    /// <summary>Set when a file changed. The next tick reads everything again.</summary>
    public bool ReloadWanted
    {
        get => _reloadWanted;
        set => _reloadWanted = value;
    }

    /// <summary>
    /// Whether the game runs with older content than what was saved, since the newest couldn't be cooked or read. The
    /// console says why.
    /// </summary>
    public bool Failing => _cookFailed || _reloadFailed;

    /// <summary>
    /// How many reloads read everything and brought in something new. The cook that starts with the game writes the
    /// manifest the build already wrote, and reading that again isn't an update.
    /// </summary>
    public int GoodReloads { get; private set; }

    /// <summary>Notes how a reload went. One that has to be tried again isn't over yet.</summary>
    /// <param name="version">
    /// Which version of the content the game now has, where the one it started with is 0, or null when a mistake kept
    /// some of it out.
    /// </param>
    public void Reloaded(int? version)
    {
        _reloadFailed = version is null;
        if (version is { } read && read != _version)
        {
            _version = read;
            GoodReloads++;
        }
    }

    /// <summary>Notes a line the cook wrote. Called from another thread.</summary>
    public void HeardCook(string line)
    {
        if (CookLines.Worked(line) is { } worked)
        {
            _cookFailed = !worked;
        }
    }

    /// <summary>
    /// Starts watching for a game run from source, which the build marks with <c>content.dev.json</c> beside the
    /// cooked folder: it writes the schemas into the first content root, starts <c>super-cook --watch</c>, and asks
    /// for a reload whenever the cooked manifest is written again. Without that file it does nothing.
    /// </summary>
    public void GoLive()
    {
        if (_watcher is not null || _source() is not (var folder, var dev))
        {
            return;
        }

        WriteSchemas();

        // Watching starts first, so a cook that lands while the tool starts up isn't missed.
        Directory.CreateDirectory(folder);
        _watcher = new ContentWatcher(folder, ContentManifest.FileName, () => ReloadWanted = true, ReloadQuietTime);
        try
        {
            _cook = StartCook(dev, folder);
        }
        catch (Win32Exception problem)
        {
            // Without dotnet on the path the game still runs, and a cook started by hand is still heard.
            Console.Error.WriteLine($"Could not start super-cook to watch the content: {problem.Message}");
        }
    }

    /// <summary>Writes the schemas into the first content root of a game run from source. A published game has none, so nothing is written.</summary>
    public void WriteSchemas()
    {
        if (_source() is { Dev.Roots: [var root, ..] } && Directory.Exists(root))
        {
            _writeSchemas(root);
        }
    }

    /// <summary>Stops the cook and stops watching files.</summary>
    public void StopLive()
    {
        _watcher?.Dispose();
        _watcher = null;
        _cook?.Dispose();
        _cook = null;
    }
}
