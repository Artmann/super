namespace Super;

/// <summary>
/// Watches the source files of the running game and the updates hot reload applies, and tells <see cref="SourceSaves"/>
/// of both. All its work is on other threads, so the game starts and plays as fast with it.
/// </summary>
internal sealed class SourceWatch : IDisposable
{
    // An editor saves a file in several steps, so reading waits until the files have been quiet for a moment.
    private const int QuietMilliseconds = 100;

    private readonly SourceSaves _saves;
    private readonly Action<string> _log;
    private readonly long _startedAt = TimeProvider.System.GetTimestamp();
    private readonly List<FileSystemWatcher> _watchers = [];
    private readonly Timer _quiet;

    // What was saved and when each was first heard of, until it's read. An update may land before the files are quiet.
    private readonly Dictionary<string, long> _saved = new(StringComparer.OrdinalIgnoreCase);
    private readonly Lock _gate = new();
    private readonly Lock _reading = new();
    private SourceFiles? _files;
    private bool _stopped;

    /// <param name="documents">Finds the files the game was built from. Called on another thread.</param>
    /// <param name="log">Told once when the files can't be watched. Called from another thread.</param>
    public SourceWatch(SourceSaves saves, Func<IReadOnlyList<SourceDocument>> documents, Action<string> log)
    {
        _saves = saves;
        _log = log;
        _quiet = new Timer(_ => ReadSaved());
        HotReload.Applied += Applied;
        Started = Task.Run(() => Start(documents));
    }

    /// <summary>Done once every file was read, or can't be.</summary>
    public Task Started { get; }

    public void Dispose()
    {
        HotReload.Applied -= Applied;
        lock (_reading)
        {
            _stopped = true;
            _watchers.ForEach(watcher => watcher.Dispose());
            _quiet.Dispose();
        }
    }

    private void Start(Func<IReadOnlyList<SourceDocument>> documents)
    {
        try
        {
            var files = new SourceFiles(_saves, documents());
            lock (_reading)
            {
                if (_stopped)
                {
                    return;
                }

                // Watching starts first, so a save made while the files are read isn't missed.
                foreach (var folder in files.Folders)
                {
                    Watch(folder);
                }

                var unread = files.ReadAll(_startedAt);
                _files = files;
                _saves.Ready = true;
                foreach (string path in unread)
                {
                    Saved(path, _startedAt);
                }
            }

            // What was saved meanwhile found nothing to read it with.
            Soon();
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or ArgumentException)
        {
            _log($"Can't tell whether saved code is in the game: {problem.Message}");
        }
    }

    private void Watch(SourceFolder folder)
    {
        var watcher = new FileSystemWatcher(folder.Path, "*.cs")
        {
            IncludeSubdirectories = folder.Deep,
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size,
            InternalBufferSize = 64 * 1024,
        };
        _watchers.Add(watcher);
        watcher.Changed += (_, e) => Saved(e.FullPath, Now());
        watcher.Created += (_, e) => Saved(e.FullPath, Now());
        watcher.Deleted += (_, e) => Saved(e.FullPath, Now());
        watcher.Renamed += (_, e) =>
        {
            Saved(e.OldFullPath, Now());
            Saved(e.FullPath, Now());
        };

        // Too many changes at once, as when a branch is switched, overflow the watcher's buffer, so read them all again.
        watcher.Error += (_, _) =>
        {
            foreach (string path in Volatile.Read(ref _files)?.Built ?? [])
            {
                Saved(path, Now());
            }
        };
        watcher.EnableRaisingEvents = true;
    }

    private static long Now() => TimeProvider.System.GetTimestamp();

    private void Applied() => _saves.Applied(Now());

    private void Saved(string path, long at)
    {
        lock (_gate)
        {
            _saved.TryAdd(path, at);
        }

        Soon();
    }

    private void Soon()
    {
        try
        {
            _quiet.Change(QuietMilliseconds, Timeout.Infinite);
        }
        catch (ObjectDisposedException)
        {
            // The game is closing.
        }
    }

    private void ReadSaved()
    {
        lock (_reading)
        {
            if (_stopped || _files is null)
            {
                return;
            }

            KeyValuePair<string, long>[] saved;
            lock (_gate)
            {
                saved = [.. _saved];
                _saved.Clear();
            }

            foreach (var (path, at) in saved)
            {
                if (!_files.Read(path, at))
                {
                    Saved(path, at);
                }
            }
        }
    }
}
