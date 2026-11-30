namespace Super.Tests.Web;

public sealed class KeptUserDataTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "kept-user-data-tests-" + Guid.NewGuid().ToString("N"));
    private readonly Storage _storage = new();

    // Inside a folder of the test's own, so a name that escapes it can be looked for next to it.
    private string Folder => Path.Combine(_root, "user-data");

    public class Records
    {
        public float BestSeconds { get; set; }
    }

    /// <summary>A page's storage as a dictionary, as <c>localStorage</c> is.</summary>
    private sealed class Storage : IPageStorage
    {
        public Dictionary<string, string> Keys { get; } = [];

        public string[] Kept(string prefix) => Keys
            .Where(pair => pair.Key.StartsWith(prefix, StringComparison.Ordinal))
            .SelectMany(pair => new[] { pair.Key[prefix.Length..], pair.Value })
            .ToArray();

        public void Keep(string key, string text) => Keys[key] = text;

        public void Forget(string key) => Keys.Remove(key);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public void A_saved_class_is_kept_under_the_games_id()
    {
        var data = KeptUserData.Open(Folder, "skylark", _storage);
        data.Get<Records>().BestSeconds = 42.5f;

        data.Save<Records>();

        Assert.Equal(["super/skylark/Records.json"], _storage.Keys.Keys);
        Assert.Contains("\"BestSeconds\": 42.5", _storage.Keys["super/skylark/Records.json"]);
    }

    [Fact]
    public void What_was_kept_reads_back_after_the_folder_is_gone()
    {
        var first = KeptUserData.Open(Folder, "skylark", _storage);
        first.Get<Records>().BestSeconds = 42.5f;
        first.Save<Records>();
        Directory.Delete(Folder, recursive: true);

        var read = KeptUserData.Open(Folder, "skylark", _storage).Get<Records>();

        Assert.Equal(42.5f, read.BestSeconds);
    }

    [Fact]
    public void Another_games_keys_stay_out_of_the_folder()
    {
        _storage.Keep("super/reef/Records.json", "{ \"BestSeconds\": 9 }");

        var read = KeptUserData.Open(Folder, "skylark", _storage).Get<Records>();

        Assert.Equal(0f, read.BestSeconds);
        Assert.Empty(Directory.GetFiles(Folder));
    }

    [Fact]
    public void A_broken_file_is_kept_aside_in_storage_too()
    {
        _storage.Keep("super/skylark/Records.json", "{");

        KeptUserData.Open(Folder, "skylark", _storage, new StringWriter()).Get<Records>();

        Assert.Equal(["super/skylark/Records.json.broken"], _storage.Keys.Keys);
        Assert.Equal("{", _storage.Keys["super/skylark/Records.json.broken"]);
    }

    [Theory]
    [InlineData("../Escaped.json")]
    [InlineData("inner/Escaped.json")]
    [InlineData("..")]
    [InlineData("")]
    public void A_kept_name_that_isnt_a_plain_file_name_is_left_out(string name)
    {
        _storage.Keep("super/skylark/" + name, "{}");
        string escaped = Path.Combine(_root, "Escaped.json");

        KeptUserData.Open(Folder, "skylark", _storage);

        Assert.Empty(Directory.GetFileSystemEntries(Folder));
        Assert.False(File.Exists(escaped));
    }
}
