using System.Security.Cryptography;
using System.Text;

namespace Super.Tests.Reloading;

public class SourceFilesTests : TempFolders
{
    private const string Built = "class Player { int Speed => 1; }";
    private const string Edited = "class Player { int Speed => 2; }";

    private readonly SourceSaves _saves = new();
    private readonly string _root;

    public SourceFilesTests()
    {
        _root = Temp();
        Write("game/Game.csproj", "");
        Write("game/Player.cs", Built);
    }

    [Fact]
    public void Files_as_they_were_built_wait_for_nothing()
    {
        Open("game/Player.cs");

        Assert.Null(_saves.Pending);
    }

    [Fact]
    public void A_file_changed_since_the_build_waits_from_the_start()
    {
        var built = Document("game/Player.cs");
        Write("game/Player.cs", Edited);

        new SourceFiles(_saves, [built]).ReadAll(at: 5);

        Assert.Equal(new PendingSaves("Player.cs", 1, 5), _saves.Pending);
    }

    [Fact]
    public void Putting_back_what_was_built_ends_the_wait()
    {
        var built = Document("game/Player.cs");
        Write("game/Player.cs", Edited);
        var files = new SourceFiles(_saves, [built]);
        files.ReadAll(at: 5);

        Write("game/Player.cs", Built);
        files.Read(At("game/Player.cs"), at: 6);

        Assert.Null(_saves.Pending);
    }

    [Fact]
    public void Putting_back_what_was_built_waits_once_an_update_replaced_it()
    {
        var files = Open("game/Player.cs");
        Write("game/Player.cs", Edited);
        files.Read(At("game/Player.cs"), at: 5);
        _saves.Applied(6);

        Write("game/Player.cs", Built);
        files.Read(At("game/Player.cs"), at: 7);

        Assert.Equal(new PendingSaves("Player.cs", 1, 7), _saves.Pending);
    }

    [Fact]
    public void A_saved_file_waits()
    {
        var files = Open("game/Player.cs");
        Write("game/Player.cs", Edited);

        Assert.True(files.Read(At("game/Player.cs"), at: 5));

        Assert.Equal(new PendingSaves("Player.cs", 1, 5), _saves.Pending);
    }

    [Fact]
    public void A_deleted_file_waits()
    {
        var files = Open("game/Player.cs");
        File.Delete(At("game/Player.cs"));

        Assert.True(files.Read(At("game/Player.cs"), at: 5));

        Assert.Equal("Player.cs", _saves.Pending?.Newest);
    }

    [Theory]
    [InlineData("game/Boss.cs", true)]
    [InlineData("game/Enemies/Boss.cs", true)]
    [InlineData("game/obj/Boss.cs", false)]
    [InlineData("game/bin/Boss.cs", false)]
    [InlineData("game/.backup/Boss.cs", false)]
    [InlineData("game/Water.material.cs", false)]
    [InlineData("game/tests/BossTests.cs", false)]
    [InlineData("Boss.cs", false)]
    public void A_new_file_waits_when_it_is_part_of_the_game(string path, bool waits)
    {
        Write("game/tests/Tests.csproj", "");
        var files = Open("game/Player.cs");
        Write(path, "class Boss { }");

        files.Read(At(path), at: 5);

        Assert.Equal(waits ? Path.GetFileName(path) : null, _saves.Pending?.Newest);
    }

    [Fact]
    public void A_file_the_game_was_built_without_never_waits()
    {
        Write("game/Old/Unused.cs", "class Unused { }");
        var files = Open("game/Player.cs");
        Write("game/Old/Unused.cs", "class Unused { int A; }");

        files.Read(At("game/Old/Unused.cs"), at: 5);

        Assert.Null(_saves.Pending);
    }

    [Theory]
    [InlineData("game/obj/Made.cs")]
    [InlineData("game/Water.material.cs")]
    public void What_a_build_writes_never_waits(string path)
    {
        Write(path, "class Made { }");
        var files = Open("game/Player.cs", path);
        Write(path, "class Made { int A; }");

        files.Read(At(path), at: 5);

        Assert.Null(_saves.Pending);
    }

    [Fact]
    public void A_file_someone_is_writing_is_read_later()
    {
        var files = Open("game/Player.cs");
        Write("game/Player.cs", Edited);

        // Only Windows keeps others from a file that's open.
        if (OperatingSystem.IsWindows())
        {
            using var writing = new FileStream(At("game/Player.cs"), FileMode.Open, FileAccess.Write, FileShare.None);
            Assert.False(files.Read(At("game/Player.cs"), at: 5));
            Assert.Null(_saves.Pending);
        }

        Assert.True(files.Read(At("game/Player.cs"), at: 5));
        Assert.Equal("Player.cs", _saves.Pending?.Newest);
    }

    [Fact]
    public void Sources_that_are_not_on_this_machine_are_left_out()
    {
        var gone = new SourceDocument(At("elsewhere/Engine.cs"), HashAlgorithmName.SHA256, []);
        var files = new SourceFiles(_saves, [gone]);
        files.ReadAll(at: 5);

        Assert.Empty(files.Folders);
        Assert.Null(_saves.Pending);
    }

    [Fact]
    public void Watches_each_project_once_and_a_file_with_no_project_by_its_own_folder()
    {
        Write("game/levels/Levels.csproj", "");
        Write("game/levels/deep/One.cs", "class One { }");
        Write("engine/Engine.csproj", "");
        Write("engine/Loop.cs", "class Loop { }");
        Write("shared/Shared.cs", "class Shared { }");

        var files = Open("game/Player.cs", "game/levels/deep/One.cs", "engine/Loop.cs", "shared/Shared.cs");

        Assert.Equal(
            [new SourceFolder(At("engine"), true), new SourceFolder(At("game"), true), new SourceFolder(At("shared"), false)],
            files.Folders.OrderBy(folder => folder.Path, StringComparer.Ordinal));
    }

    private SourceFiles Open(params string[] built)
    {
        var files = new SourceFiles(_saves, [.. built.Select(Document)]);
        files.ReadAll(at: 1);
        return files;
    }

    private SourceDocument Document(string path) =>
        new(At(path), HashAlgorithmName.SHA256, SHA256.HashData(File.ReadAllBytes(At(path))));

    private string At(string path) => Path.GetFullPath(Path.Combine(_root, path));

    private void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(At(path))!);
        File.WriteAllText(At(path), text, Encoding.UTF8);
    }
}
