using System.Runtime.CompilerServices;

namespace Super.Tests.Reloading;

public class ProgramSourcesTests : TempFolders
{
    private static readonly IReadOnlyList<SourceDocument> OfTheseTests =
        ProgramSources.Read(Path.Combine(AppContext.BaseDirectory, "Super.Tests.dll"));

    [Fact]
    public void Lists_the_files_the_program_was_built_from() =>
        Assert.Contains(OfTheseTests, document => Same(document.Path, ThisFile()));

    [Fact]
    public void Lists_the_files_of_the_libraries_it_was_built_with() =>
        Assert.Contains(OfTheseTests, document => Same(document.Path, InRepo("src/Super/GameLoop.cs")));

    [Fact]
    public void Lists_a_file_with_nothing_in_it_to_run() =>
        Assert.Contains(OfTheseTests, document => Same(document.Path, InRepo($"tests/Super.Tests/Reloading/{nameof(OnlyAnEnum)}.cs")));

    [Fact]
    public void Knows_a_file_that_is_as_it_was_built()
    {
        byte[] bytes = File.ReadAllBytes(ThisFile());
        var document = OfTheseTests.Single(document => Same(document.Path, ThisFile()));

        Assert.True(document.WasBuiltFrom(bytes));
        bytes[^1]++;
        Assert.False(document.WasBuiltFrom(bytes));
    }

    [Fact]
    public void A_program_with_no_debug_information_lists_nothing()
    {
        string alone = Path.Combine(Temp(), "Super.Random.dll");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Super.Random.dll"), alone);

        Assert.Empty(ProgramSources.Read(alone));
    }

    [Fact]
    public void A_file_that_is_no_program_lists_nothing()
    {
        string path = Path.Combine(Temp(), "native.dll");
        File.WriteAllText(path, "not a program");

        Assert.Empty(ProgramSources.Read(path));
        Assert.Empty(ProgramSources.Read(path + ".missing"));
    }

    private static bool Same(string one, string other) => string.Equals(Path.GetFullPath(one), Path.GetFullPath(other), StringComparison.OrdinalIgnoreCase);

    private static string ThisFile([CallerFilePath] string path = "") => path;

    private static string InRepo(string path) => Path.Combine(Path.GetDirectoryName(ThisFile())!, "../../..", path);
}
