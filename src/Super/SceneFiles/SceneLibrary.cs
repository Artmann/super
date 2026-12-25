namespace Super;

/// <summary>
/// The scenes a game has as files in <c>content/scenes</c>. Each is read and checked the first time it's asked for or
/// placed by another, and built from there any number of times. It belongs to one <see cref="ContentReader"/>.
/// </summary>
internal sealed class SceneLibrary
{
    /// <summary>The folder of the content folder that scenes are in.</summary>
    public const string Folder = "scenes";

    private const string Extension = ".json";

    private readonly ContentItems _store;
    private Dictionary<string, SceneTree> _trees = new(StringComparer.Ordinal);

    // How many names had been let go when the scenes were read, since scenes hold refs to models and textures.
    private int _forgotten;

    public SceneLibrary(ContentReader content, ContentItems store)
    {
        Content = content;
        _store = store;
        Components = new SceneComponents(content.Options);
    }

    public ContentReader Content { get; }

    public IContentFiles Files => _store.Files;

    /// <summary>The components scenes can use.</summary>
    public SceneComponents Components { get; }

    public static string PathOf(string name) => $"{Folder}/{name}{Extension}";

    /// <summary>What's wrong with asking for a scene by this name, or null when nothing is.</summary>
    public string? Problem(string name) => ContentNames.Problem(Files, PathOf(name), ContentKind.Data);

    /// <summary>
    /// The scene with this name, read now if it hasn't been. A name with no file, or any mistake in the file or in a
    /// scene it places, stops here with a <see cref="ContentException"/>.
    /// </summary>
    public SceneTree Get(string name)
    {
        if (_forgotten != _store.Forgotten)
        {
            // It may be a model of theirs, and reading its name again gives a new ref.
            Forget();
        }

        if (!_trees.ContainsKey(name))
        {
            ContentNames.Require(Files, PathOf(name), ContentKind.Data);
            Read([name]);
        }

        return _trees[name];
    }

    /// <summary>Forgets the scenes, so each is read again the next time it's asked for.</summary>
    private void Forget()
    {
        _trees = new(StringComparer.Ordinal);
        _forgotten = _store.Forgotten;
    }

    /// <summary>
    /// Reads the scenes that were read before again, after their files changed. The open scene stays as it is: what's new
    /// shows the next time a scene is built. Gives what's wrong with them, in which case every scene stays as it was, or
    /// null when nothing is.
    /// </summary>
    public string? ReadAgain()
    {
        var before = _trees;
        Forget();
        try
        {
            Read([.. before.Keys.Where(name => Problem(name) is null)]);
            return null;
        }
        catch (Exception problem)
        {
            _trees = before;
            if (problem is ContentException mistake)
            {
                return mistake.Message;
            }

            throw;
        }
    }

    /// <summary>Reads every scene there is, whether or not the game has asked for it, so all their mistakes are found.</summary>
    public void ReadAll()
    {
        string[] names = Names();
        if (names.Length > 0)
        {
            Content.Mistakes.Folders.Add(Folder);
            Read(names);
        }
    }

    /// <summary>Writes the schema for scene files into a content folder, when the game has any or a place for them.</summary>
    public void WriteSchema(string root, IReadOnlyCollection<ICatalog> catalogs)
    {
        bool isCatalog = Content.IsRecord(PathOf(string.Empty));
        if (!isCatalog && (Names().Length > 0 || Directory.Exists(Path.Combine(root, Folder))))
        {
            SchemaFile.Write(root, Folder, SceneSchema.Text(Components, catalogs));
        }
    }

    /// <summary>The scenes there are files for. A game's catalog may have a folder in there, whose files are its records.</summary>
    private string[] Names() =>
    [
        .. (Files.List(Folder) ?? [])
            .Where(path => path.EndsWith(Extension, StringComparison.Ordinal) && !Content.IsRecord(path))
            .Select(path => path[(Folder.Length + 1)..^Extension.Length]),
    ];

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
