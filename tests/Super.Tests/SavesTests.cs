using Microsoft.Extensions.DependencyInjection;
using Super.Testing;

namespace Super.Tests;

public sealed class SavesTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "saves-tests-" + Guid.NewGuid().ToString("N"));

    public class Hero
    {
        public string Name { get; set; } = "";
        public int Level { get; set; }
        public int[] Items = [];
    }

    public class Exploding
    {
        public int Before { get; set; } = 1;
        public bool Boom { get; set; }

        public int After => Boom ? throw new InvalidOperationException("boom") : 2;
    }

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    [Fact]
    public void A_written_slot_reads_back()
    {
        new Saves(_folder).Write("characters/abc", new Hero { Name = "Ada", Level = 3, Items = [1, 2] });

        var read = new Saves(_folder).Read<Hero>("characters/abc");

        Assert.NotNull(read);
        Assert.Equal("Ada", read.Name);
        Assert.Equal(3, read.Level);
        Assert.Equal([1, 2], read.Items);
        Assert.True(File.Exists(Path.Combine(_folder, "characters", "abc.json")));
    }

    [Fact]
    public void A_slot_with_no_save_reads_as_null()
    {
        Assert.Null(new Saves(_folder).Read<Hero>("nothing/here"));
        Assert.False(Directory.Exists(_folder));
    }

    [Fact]
    public void Writing_again_replaces_the_old_save()
    {
        var saves = new Saves(_folder);
        saves.Write("a", new Hero { Level = 1 });
        saves.Write("a", new Hero { Level = 2 });

        Assert.Equal(2, saves.Read<Hero>("a")!.Level);
    }

    [Fact]
    public void A_broken_file_is_kept_aside_and_reads_as_null()
    {
        Directory.CreateDirectory(_folder);
        string path = Path.Combine(_folder, "a.json");
        File.WriteAllText(path, "{ not json");
        var warnings = new StringWriter();

        var read = new Saves(_folder, warnings).Read<Hero>("a");

        Assert.Null(read);
        Assert.False(File.Exists(path));
        Assert.Equal("{ not json", File.ReadAllText(path + ".broken"));
        Assert.Contains(path, warnings.ToString());
        Assert.Contains(path + ".broken", warnings.ToString());
    }

    [Fact]
    public void A_failed_write_leaves_the_old_save()
    {
        var saves = new Saves(_folder);
        saves.Write("a", new Exploding());
        string path = Path.Combine(_folder, "a.json");
        string saved = File.ReadAllText(path);

        Assert.Throws<InvalidOperationException>(() => saves.Write("a", new Exploding { Boom = true }));

        Assert.Equal(saved, File.ReadAllText(path));
        Assert.Equal(["a.json"], Directory.GetFiles(_folder).Select(Path.GetFileName));
    }

    [Fact]
    public void List_names_the_slots_in_a_folder()
    {
        var saves = new Saves(_folder);
        saves.Write("characters/b", new Hero());
        saves.Write("characters/a", new Hero());
        saves.Write("other/x", new Hero());

        Assert.Equal(["characters/a", "characters/b"], saves.List("characters"));
        Assert.Equal(["characters/a", "characters/b", "other/x"], saves.List());
        Assert.Empty(saves.List("missing"));
    }

    [Fact]
    public void List_skips_tmp_and_broken_files()
    {
        var saves = new Saves(_folder);
        saves.Write("characters/a", new Hero());
        File.WriteAllText(Path.Combine(_folder, "characters", "b.json.tmp"), "{");
        File.WriteAllText(Path.Combine(_folder, "characters", "c.json.broken"), "{");

        Assert.Equal(["characters/a"], saves.List("characters"));
    }

    [Fact]
    public void Delete_removes_a_save_and_Exists_says_so()
    {
        var saves = new Saves(_folder);
        saves.Write("a", new Hero());
        Assert.True(saves.Exists("a"));

        saves.Delete("a");

        Assert.False(saves.Exists("a"));
        saves.Delete("a");
    }

    [Theory]
    [InlineData("")]
    [InlineData("a//b")]
    [InlineData("../up")]
    [InlineData("a/./b")]
    [InlineData("a:b")]
    [InlineData("/lead")]
    [InlineData("trail/")]
    public void A_bad_slot_name_is_refused(string slot)
    {
        var saves = new Saves(_folder);

        var error = Assert.Throws<ArgumentException>(() => saves.Write(slot, new Hero()));
        Assert.Contains($"'{slot}'", error.Message);
        Assert.Throws<ArgumentException>(() => saves.Read<Hero>(slot));
        Assert.Throws<ArgumentException>(() => saves.Exists(slot));
        Assert.Throws<ArgumentException>(() => saves.Delete(slot));
    }

    public sealed class SavingGame(Saves saves) : IGame
    {
        public string Folder => saves.Folder;

        public void Load() => saves.Write("characters/ada", new Hero { Name = "Ada" });

        public void Update(GameTime time)
        {
        }
    }

    [Fact]
    public void A_headless_run_keeps_saves_in_a_throwaway_folder()
    {
        string folder;
        using (var run = HeadlessGame.Create<SavingGame>(1))
        {
            folder = run.Game.Folder;
            Assert.True(File.Exists(Path.Combine(folder, "characters", "ada.json")));
            Assert.False(folder.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), StringComparison.OrdinalIgnoreCase));
        }

        Assert.False(Directory.Exists(folder));
    }

    [Fact]
    public void A_headless_test_can_choose_the_saves_folder_by_replacing_the_service()
    {
        using (var run = HeadlessGame.Create<SavingGame>(1, services => services.AddSingleton(new Saves(_folder))))
        {
            Assert.Equal(Path.GetFullPath(_folder), run.Game.Folder);
        }

        Assert.True(File.Exists(Path.Combine(_folder, "characters", "ada.json")));
    }
}
