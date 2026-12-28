namespace Super;

/// <summary>The saved code the running game doesn't have yet.</summary>
/// <param name="Newest">The name of the file saved last.</param>
/// <param name="Count">How many files are waiting.</param>
/// <param name="SavedAt">When the newest was saved, as a timestamp.</param>
internal sealed record PendingSaves(string Newest, int Count, long SavedAt);

/// <summary>
/// Keeps, for each source file, the code the running game has and the code on disk, and so which saves still wait for
/// an update. The runtime only says that an update was applied, not which files were in it, so an update stands for
/// every save made before it. Saves and updates come from other threads than the game's, which only reads
/// <see cref="Pending"/>.
/// </summary>
internal sealed class SourceSaves
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, SourceFile> _files = new(StringComparer.OrdinalIgnoreCase);
    private long _appliedAt;
    private volatile PendingSaves? _pending;
    private volatile bool _ready;

    /// <summary>What waits for an update, or null when the game runs the newest code. The same object until it changes.</summary>
    public PendingSaves? Pending => _pending;

    /// <summary>When the newest update was applied, as a timestamp, or 0 before the first.</summary>
    public long AppliedAt => Volatile.Read(ref _appliedAt);

    /// <summary>Whether every source file was read once, so that nothing waiting means the game is up to date.</summary>
    public bool Ready
    {
        get => _ready;
        set => _ready = value;
    }

    /// <summary>Says what a file's code is in the running game, or null when that isn't known.</summary>
    public void Running(string path, ulong? code)
    {
        lock (_gate)
        {
            _files[path] = new SourceFile { Running = code, Saved = code };
            Look();
        }
    }

    /// <summary>Says what a file's code was when the game was built, which is what runs while nothing else is known.</summary>
    public void Compiled(string path, ulong code)
    {
        lock (_gate)
        {
            if (_files.TryGetValue(path, out var file) && file.Running is null)
            {
                file.Running = code;
                Look();
            }
        }
    }

    /// <summary>
    /// Takes in what a file holds after a save made at a time. A file not heard of before is new, and the game runs
    /// none of it.
    /// </summary>
    public void Saved(string path, ulong code, long at)
    {
        lock (_gate)
        {
            if (!_files.TryGetValue(path, out var file))
            {
                file = new SourceFile { Running = CodeText.Empty, Saved = CodeText.Empty };
                _files.Add(path, file);
            }

            // An editor or a virus scanner may touch a file it doesn't change.
            if (file.Saved == code)
            {
                return;
            }

            file.Saved = code;
            file.SavedAt = at;

            // An update can land before the save it holds was read.
            if (at <= _appliedAt)
            {
                file.Running = code;
            }

            Look();
        }
    }

    /// <summary>Takes in that an update was applied at a time, with every save made before it.</summary>
    public void Applied(long at)
    {
        lock (_gate)
        {
            Volatile.Write(ref _appliedAt, at);
            foreach (var file in _files.Values)
            {
                if (file.SavedAt <= at)
                {
                    file.Running = file.Saved;
                }
            }

            Look();
        }
    }

    private void Look()
    {
        string? newest = null;
        long savedAt = 0;
        int count = 0;
        foreach (var (path, file) in _files)
        {
            if (file.Running == file.Saved)
            {
                continue;
            }

            count++;
            if (newest is null || file.SavedAt > savedAt)
            {
                newest = path;
                savedAt = file.SavedAt;
            }
        }

        _pending = newest is null ? null : new PendingSaves(Path.GetFileName(newest), count, savedAt);
    }

    private sealed class SourceFile
    {
        /// <summary>The code in the running game, or null when it isn't known.</summary>
        public ulong? Running { get; set; }

        /// <summary>The code on disk.</summary>
        public ulong? Saved { get; set; }

        public long SavedAt { get; set; }
    }
}
