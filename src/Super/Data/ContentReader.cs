using System.Text.Json;

namespace Super;

/// <summary>A file that passed its checks, waiting to become a record.</summary>
internal sealed record CheckedFile(string Path, ReadOnlyMemory<byte> Bytes, string Id)
{
    public ReadOnlySpan<byte> Json => Bytes.Span;
}

/// <summary>
/// Reads JSON content: the catalogs, all or nothing, the references between them, and their schemas, and reads them
/// again when the files change. It belongs to one <see cref="Content"/>, so nothing is shared between games.
/// </summary>
internal sealed class ContentReader
{
    private readonly IContentFiles _files;
    private readonly ContentItems _store;
    private readonly Dictionary<(Type Type, string Folder), ICatalog> _catalogs = [];
    private readonly WaitingReferences _waiting = new();

    /// <param name="source">The cooked folder and its development settings when the game runs from source; see <see cref="ContentLive"/>.</param>
    public ContentReader(Content content, ContentItems store, Func<(string Folder, DevSettings Dev)?> source)
    {
        _files = store.Files;
        _store = store;
        Live = new ContentLive(source, WriteSchemas);
        Options = ContentJson.Options(content);
        Scenes = new SceneLibrary(this, store, content);
    }

    public JsonSerializerOptions Options { get; }

    /// <summary>The scenes read from files.</summary>
    public SceneLibrary Scenes { get; }

    /// <summary>Watches the files of a game run from source, and says when they changed.</summary>
    public ContentLive Live { get; }

    /// <summary>How many times the files have been read again by <see cref="Reload"/>, so what was read from them before can be forgotten.</summary>
    public int Reloads { get; private set; }

    /// <summary>What happens to the mistakes found while loading. An inner game's content shares the outer game's.</summary>
    public ContentMistakes Mistakes { get; set; } = new();

    /// <summary>
    /// Reads every JSON file under a folder of the content folder, one record per file. Anything wrong stops here with
    /// a <see cref="ContentException"/> listing every problem. Loading the same folder again hands back the same catalog.
    /// </summary>
    public Catalog<T> LoadAll<T>(string folder)
        where T : notnull
    {
        if (_catalogs.TryGetValue((typeof(T), folder), out var known))
        {
            return (Catalog<T>)known;
        }

        ContentJson.RequireId(typeof(T), Options);
        FieldHints.RequireValid(typeof(T), Options);
        var catalog = new Catalog<T>(folder);
        Mistakes.Folders.Add(folder);
        LoadCatalogs([catalog], [.. _catalogs.Values, catalog]);
        _catalogs.Add((typeof(T), folder), catalog);
        return catalog;
    }

    /// <summary>
    /// Fails if a reference still has no catalog to point at. Files can load in any order
    /// within one Load or one tick, so this runs when those end.
    /// </summary>
    public void RequireReferences() => _waiting.Require(Mistakes);

    /// <summary>The schema for a type of record, as text.</summary>
    public string SchemaText(Type type) => ContentSchema.Text(type, Options, _catalogs.Values);

    /// <summary>Writes a schema for every catalog into a content folder.</summary>
    public void WriteSchemas(string root)
    {
        foreach (var catalog in _catalogs.Values)
        {
            SchemaFile.Write(root, catalog.Folder, SchemaText(catalog.RecordType));
        }

        Scenes.WriteSchema(root, _catalogs.Values);
    }

    /// <summary>Every catalog that was loaded.</summary>
    public IReadOnlyCollection<ICatalog> Catalogs => _catalogs.Values;

    /// <summary>
    /// Reads content that isn't a catalog but can point into one, all or nothing. A reference with no catalog to point
    /// at yet waits, as a catalog's does.
    /// </summary>
    public void Read(Action<List<string>, List<ContentReference>> read)
    {
        var problems = Mistakes.Begin();
        var references = new List<ContentReference>();
        read(problems, references);
        var waiting = _waiting.Resolve(references, [.. _catalogs.Values], problems);
        Mistakes.End(problems);
        _waiting.Keep(waiting);
    }

    /// <summary>
    /// Reads every catalog again, all or nothing. A mistake is written to the log and the old
    /// catalog data stays, because a typo shouldn't end a play session. The cooked folder has
    /// already swapped to the new manifest by then, so what's read by name afterwards sees the
    /// new content. A file that can't be read yet is likely still being saved, so it's tried
    /// again on the next tick.
    /// </summary>
    public bool Reload(TextWriter log)
    {
        Live.ReloadWanted = false;
        ICatalog[] all = [.. _catalogs.Values];
        string? wrongScenes;
        bool catalogsAreIn = false;
        try
        {
            _files.Refresh();
            Reloads++;
            _store.Identities.ForgetHashes(); // A cooked file named again may hash differently now.
            LoadCatalogs(all, all);
            catalogsAreIn = true;
            Scenes.Files.Settle();
            wrongScenes = Scenes.ReadAgain();
        }
        catch (ContentException mistake)
        {
            log.WriteLine($"Content not reloaded:{Environment.NewLine}{mistake.Message}");
            Live.Reloaded(version: null);
            return false;
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
        {
            // A scene file that's still being saved holds back only the scenes. The catalogs are in by then, so
            // the game is told of them now and not a reload later.
            Array.ForEach(all, catalogsAreIn ? catalog => catalog.Announce() : catalog => catalog.Drop());
            Live.ReloadWanted = true;
            return false;
        }

        Array.ForEach(all, catalog => catalog.Announce());

        // Only a cooked folder can tell that nothing changed, so files from elsewhere count as new each time.
        int version = _files is CookedFolder folder ? folder.Version : Reloads;
        Live.Reloaded(wrongScenes is null ? version : null);
        log.WriteLine(wrongScenes is null ? "Content reloaded." : $"Content reloaded, but the scenes are as they were:{Environment.NewLine}{wrongScenes}");
        return true;
    }

    /// <summary>
    /// Reads every catalog again once content was mounted, so each holds the mounted records too. A mistake throws a
    /// <see cref="ContentException"/> and leaves every catalog as it was. What a scene file named was there before, and a
    /// mounted name can't take another's place, so scenes stay as they were read.
    /// </summary>
    public void ReadMounted()
    {
        ICatalog[] all = [.. _catalogs.Values];
        LoadCatalogs(all, all);
        foreach (var catalog in all)
        {
            catalog.Announce();
        }
    }

    /// <summary>
    /// Reads catalogs all or nothing, so a mistake in one leaves every one of them as it
    /// was. References are checked against everything known, including what's being read.
    /// </summary>
    private void LoadCatalogs(ICatalog[] catalogs, ICatalog[] known)
    {
        var problems = Mistakes.Begin();
        var references = new List<ContentReference>();
        foreach (var catalog in catalogs)
        {
            catalog.Check(this, problems, references);
        }

        var waiting = _waiting.Resolve(references, known, problems);

        if (problems.Count == 0 || Mistakes.Noted)
        {
            foreach (var catalog in catalogs)
            {
                catalog.Build(this, problems);
            }
        }

        foreach (var catalog in catalogs)
        {
            if (problems.Count > 0 && !Mistakes.Noted)
            {
                catalog.Drop();
            }
            else
            {
                catalog.Commit();
            }
        }

        Mistakes.End(problems);
        _waiting.Keep(waiting);
    }

    /// <summary>
    /// Reads a folder and writes down what's wrong with it. Only files that passed come back. The ids of
    /// files that failed go in <paramref name="broken"/>, so a reference to one isn't reported a second time. Null when
    /// there's no such folder.
    /// </summary>
    public IReadOnlyList<CheckedFile>? Check(string folder, Type type, List<string> problems, List<ContentReference> references, HashSet<string> broken)
    {
        if (_files.List(folder) is not { } paths)
        {
            problems.Add($"content/{folder}: there is no such folder");
            return null;
        }

        var found = new List<CheckedFile>(paths.Count);
        var ids = new Dictionary<string, string>();
        foreach (string path in paths)
        {
            var json = ContentJson.Read(_files, path);
            var log = new JsonProblemLog(path, json.Span, problems);
            var validator = new ContentValidator(log, json, Options, _files, references);
            validator.Check(type);
            if (log.Passed)
            {
                validator.CheckId(path, ids);
            }

            if (log.Passed)
            {
                found.Add(new CheckedFile(path, json, validator.Id!));
            }
            else if (validator.Id is { Length: > 0 } id)
            {
                broken.Add(id);
            }
        }

        return found;
    }
}
