namespace Super;

/// <summary>What the files of scenes and prefabs are called, and what a <see cref="SceneLibrary"/> calls what's in them.</summary>
/// <remarks>
/// A prefab is read and built as a scene is, so in a library it's one with <c>.prefab</c> after its name, such as
/// <c>props/torch.prefab</c>. That keeps it apart from a scene that's called the same.
/// </remarks>
internal static class SceneNames
{
    /// <summary>The folder of the content folder that scenes are in.</summary>
    public const string Folder = "scenes";

    /// <summary>The folder of the content folder that prefabs are in.</summary>
    public const string PrefabFolder = "prefabs";

    public const string Extension = ".scene";
    public const string PrefabExtension = ".prefab";

    /// <summary>What scene files ended in up to Super 4.5, for telling someone who still has one what to do.</summary>
    private const string OldExtension = ".json";

    /// <summary>Whether a name in a library is a prefab's.</summary>
    public static bool IsPrefab(string name) => name.EndsWith(PrefabExtension, StringComparison.Ordinal);

    /// <summary>What the prefab that a file or a game calls this is called in a library.</summary>
    public static string PrefabNamed(string name) => name + PrefabExtension;

    /// <summary>The name a game asks for a scene by. One of a prefab is refused, as that's placed and never gone to.</summary>
    public static string SceneNamed(string name)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        return IsPrefab(name)
            ? throw new ArgumentException($"{name} is a prefab and not a scene. Place it with SpawnPrefab(\"{name[..^PrefabExtension.Length]}\").", nameof(name))
            : name;
    }

    public static string PathOf(string name) => IsPrefab(name) ? $"{PrefabFolder}/{name}" : $"{Folder}/{name}{Extension}";

    /// <summary>The name in a library of the scene or prefab in a file, or null for a file that's neither.</summary>
    public static string? NameOf(string path)
    {
        string? name = path.StartsWith(PrefabFolder + "/", StringComparison.Ordinal) ? path[(PrefabFolder.Length + 1)..]
            : path.StartsWith(Folder + "/", StringComparison.Ordinal) && path.EndsWith(Extension, StringComparison.Ordinal) ? path[(Folder.Length + 1)..^Extension.Length]
            : null;
        return name is not (null or "" or PrefabExtension) && PathOf(name) == path ? name : null;
    }

    /// <summary>What's wrong with asking for a scene by this name, or null when nothing is.</summary>
    public static string? Problem(IContentFiles files, string name)
    {
        string path = PathOf(name);
        if (files.KindOf(path) is not null)
        {
            return ContentNames.Problem(files, path, ContentKind.Data);
        }

        bool isPrefab = IsPrefab(name);
        string plain = isPrefab ? name[..^PrefabExtension.Length] : name;
        string old = $"{Folder}/{name}{OldExtension}";
        if (!isPrefab && files.KindOf(old) == ContentKind.Data)
        {
            return $"{old} has to be called {path}, as scene files end in {Extension}.";
        }

        string other = PathOf(isPrefab ? plain : PrefabNamed(name));
        return files.KindOf(other) == ContentKind.Data
            ? $"{plain} is a {(isPrefab ? "scene" : "prefab")}, {other}, and not a {(isPrefab ? "prefab" : "scene")}."
            : ContentNames.Problem(files, path, ContentKind.Data);
    }
}
