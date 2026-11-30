namespace Super;

/// <summary>
/// The page's lasting storage, such as <c>localStorage</c>: text under keys, kept for the page's site after the tab
/// closes. <see cref="WebStorage"/> is the browser's.
/// </summary>
internal interface IPageStorage
{
    /// <summary>Every key starting with <paramref name="prefix"/> and its text, as name, text, name, text, with the prefix left off the names.</summary>
    string[] Kept(string prefix);

    void Keep(string key, string text);

    void Forget(string key);
}

/// <summary>
/// <see cref="UserData"/> for a browser, whose folder is in the page's memory and gone on reload. Its files are copied
/// into the page's storage whenever one changes, and back into the folder before the game starts, so they last as a
/// desktop's do. Each game's keys start with its id, as sites such as itch.io serve many games from one address.
/// </summary>
internal static class KeptUserData
{
    /// <summary>Puts the files the page kept for <paramref name="gameId"/> in <paramref name="folder"/>, and returns user data that keeps its changes.</summary>
    public static UserData Open(string folder, string gameId, IPageStorage storage, TextWriter? warnings = null)
    {
        string prefix = Prefix(gameId);
        string[] kept = storage.Kept(prefix);
        Directory.CreateDirectory(folder);
        for (int i = 0; i + 1 < kept.Length; i += 2)
        {
            // A name is a file in the folder, never a path out of it.
            string name = kept[i];
            if (name.Length > 0 && name == Path.GetFileName(name) && name is not ("." or ".."))
            {
                File.WriteAllText(Path.Combine(folder, name), kept[i + 1]);
            }
        }

        return new UserData(folder, warnings)
        {
            Changed = name =>
            {
                string path = Path.Combine(folder, name);
                if (File.Exists(path))
                {
                    storage.Keep(prefix + name, File.ReadAllText(path));
                }
                else
                {
                    storage.Forget(prefix + name);
                }
            },
        };
    }

    /// <summary>What a game's keys start with, such as <c>super/skylark/</c>.</summary>
    public static string Prefix(string gameId) => $"super/{gameId}/";
}
