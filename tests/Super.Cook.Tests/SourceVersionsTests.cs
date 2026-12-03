using Super.Cook.Models;

namespace Super.Cook.Tests;

/// <summary>The hashes of source files that the model cooker's build writes into it, which name masks and unwraps in the step cache.</summary>
public sealed class SourceVersionsTests
{
    [Theory]
    [InlineData(SourceVersions.MaskBake)]
    [InlineData(SourceVersions.LightmapUvs)]
    public void The_build_wrote_a_hash_under_each_name(string name)
    {
        string version = SourceVersions.Of(name);

        // SHA-256 in hex, as MSBuild's Hash task writes it.
        Assert.Matches("^[0-9a-f]{64}$", version);
    }

    [Fact]
    public void The_masks_and_the_unwraps_are_named_by_different_source()
    {
        Assert.NotEqual(SourceVersions.Of(SourceVersions.MaskBake), SourceVersions.Of(SourceVersions.LightmapUvs));
    }

    [Fact]
    public void A_name_the_build_didnt_write_is_refused()
    {
        var error = Assert.Throws<InvalidOperationException>(() => SourceVersions.Of("NoSuchVersion"));

        Assert.Equal(
            "The build wrote no 'NoSuchVersion' into Super.Cook.Models. Its project file's StepSourceVersions target writes them.",
            error.Message);
    }
}
