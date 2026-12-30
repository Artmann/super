namespace Super;

/// <summary>
/// The scenes a game has as files in <c>content/scenes</c>, and its prefabs in <c>content/prefabs</c>. Each is read and
/// checked the first time it's asked for or placed by another, and built from there any number of times. It belongs to
/// one <see cref="ContentReader"/>.
/// </summary>
internal sealed class SceneLibrary
{
    private readonly ContentItems _store;
    private Dictionary<string, SceneTree> _trees = new(StringComparer.Ordinal);

    // Every scene the game has asked for. Its copies may still be in the world when the scenes were forgotten, so all
    // of them are read again when files change.
    private readonly HashSet<string> _asked = new(StringComparer.Ordinal);

    // How many names had been let go when the scenes were read, since scenes hold refs to models and textures.
    private int _forgotten;

    public SceneLibrary(ContentReader content, ContentItems store, Content from)
    {
        Content = content;
        _store = store;
        Components = new SceneComponents(content.Options, from);
    }

    public ContentReader Content { get; }

    public IContentFiles Files => _store.Files;

    /// <summary>Whether the scenes had a mistake the last time they were read again, so they are as they were before it.</summary>
    public bool Wrong { get; private set; }

    /// <summary>The components scenes can use.</summary>
    public SceneComponents Components { get; }

    /// <summary>
    /// The scene with this name, read now if it hasn't been. A name with no file, or any mistake in the file or in a
    /// scene it places, stops here with a <see cref="ContentException"/>.
    /// </summary>
    public SceneTree Get(string name)
    {
        if (_forgotten != _store.Forgotten)
        {
            // It may be a model of theirs, and reading its name again gives a new ref.
            Renew();
        }

        if (!_trees.ContainsKey(name))
        {
            if (SceneNames.Problem(Files, name) is { } problem)
            {
                throw new ContentException([problem]);
            }

            Read([name]);
        }

        _asked.Add(name);

        return _trees[name];
    }

    /// <summary>
    /// Has the scenes name their models and textures anew. Each is read again the next time it's asked for, unless the
    /// files have a mistake that's been said: then the scenes are as they were, so they're made again from what the
    /// files wrote before it.
    /// </summary>
    private void Renew()
    {
        if (!Wrong)
        {
            Forget();
            return;
        }

        _trees = _trees.ToDictionary(tree => tree.Key, tree => tree.Value.Remade(Components), StringComparer.Ordinal);
        _forgotten = _store.Forgotten;
    }

    /// <summary>Forgets the scenes, so each is read again the next time it's asked for.</summary>
    private void Forget()
    {
        _trees = new(StringComparer.Ordinal);
        _forgotten = _store.Forgotten;
    }

    /// <summary>
    /// Reads the scenes the game has asked for again, after their files changed, so the open scene can follow them.
    /// Gives what's wrong with them, in which case every scene stays as it was, or null when nothing is.
    /// </summary>
    public string? ReadAgain()
    {
        var before = _trees;
        int forgotten = _forgotten;
        Forget();
        try
        {
            Read([.. _asked.Where(name => SceneNames.Problem(Files, name) is null)]);
            Wrong = false;
            return null;
        }
        catch (Exception problem)
        {
            // The scenes from before are still the ones from before a name was let go, so that's still to be seen to.
            _trees = before;
            _forgotten = forgotten;
            if (problem is ContentException mistake)
            {
                Wrong = true;
                return mistake.Message;
            }

            throw;
        }
    }

    /// <summary>Reads every scene and prefab there is, whether or not the game has asked for it, so all their mistakes are found.</summary>
    public void ReadAll()
    {
        string[] names = Names();
        foreach (var kind in names.GroupBy(SceneNames.IsPrefab))
        {
            Content.Mistakes.Folders.Add(kind.Key ? SceneNames.PrefabFolder : SceneNames.Folder);
        }

        if (names.Length > 0)
        {
            Read(names);
        }
    }

    /// <summary>Writes the schema for scene files, which prefabs share, into a content folder, when the game has any or a place for them.</summary>
    public void WriteSchema(string root, IReadOnlyCollection<ICatalog> catalogs)
    {
        bool isCatalog = IsRecord(SceneNames.PathOf(string.Empty));
        if (!isCatalog && (Names().Length > 0 || Directory.Exists(Path.Combine(root, SceneNames.Folder)) || HasPrefabFolder(root)))
        {
            SchemaFile.Write(root, SceneNames.Folder, SceneSchema.Text(Components, catalogs));
        }
    }

    /// <summary>Whether a file is a record of a catalog that was loaded.</summary>
    private bool IsRecord(string path) => Content.Catalogs.Any(catalog => path.StartsWith(catalog.Folder + "/", StringComparison.Ordinal));

    /// <summary>Whether a content folder has a place for prefabs. A game may keep a catalog's records in a folder called that.</summary>
    private bool HasPrefabFolder(string root) =>
        Directory.Exists(Path.Combine(root, SceneNames.PrefabFolder)) && !IsRecord($"{SceneNames.PrefabFolder}/{SceneNames.PrefabExtension}");

    /// <summary>
    /// The scenes, and after them the prefabs, there are files for. A game's catalog may have a folder in there, whose files
    /// are its records.
    /// </summary>
    private string[] Names() =>
    [
        .. FilesIn(SceneNames.Folder, SceneNames.Extension).Select(path => path[(SceneNames.Folder.Length + 1)..^SceneNames.Extension.Length]),
        .. FilesIn(SceneNames.PrefabFolder, SceneNames.PrefabExtension).Select(path => path[(SceneNames.PrefabFolder.Length + 1)..]),
    ];

    private IEnumerable<string> FilesIn(string folder, string extension) =>
        (Files.List(folder) ?? []).Where(path => path.EndsWith(extension, StringComparison.Ordinal) && !IsRecord(path));

    private void Read(string[] names)
    {
        // A copy, as nothing read beside a mistake is kept in play.
        var trees = new Dictionary<string, SceneTree>(_trees, StringComparer.Ordinal);
        Content.Read((problems, references) =>
        {
            var load = new SceneLoad(this, trees, problems, references);
            foreach (string name in names)
            {
                load.Read(name);
            }
        });
        _trees = trees;
    }
}
