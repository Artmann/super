namespace Super.WebExamples.Tests;

public class PictureStampTests
{
    [Fact]
    public void A_picture_of_the_page_as_it_is_is_current()
    {
        using var gallery = Published();
        var picture = gallery.Write("pictures/Cove.png", "png");
        PictureStamp.Write(picture, Page(gallery));

        Assert.True(PictureStamp.IsCurrent(picture, Page(gallery)));
    }

    [Fact]
    public void A_changed_file_in_the_page_makes_the_picture_stale()
    {
        using var gallery = Published();
        var picture = gallery.Write("pictures/Cove.png", "png");
        PictureStamp.Write(picture, Page(gallery));

        gallery.Write("Cove/_framework/Cove.wasm", "built again");

        Assert.False(PictureStamp.IsCurrent(picture, Page(gallery)));
    }

    [Fact]
    public void A_renamed_file_makes_the_picture_stale()
    {
        using var gallery = Published();
        var picture = gallery.Write("pictures/Cove.png", "png");
        PictureStamp.Write(picture, Page(gallery));

        File.Move(Path.Combine(Page(gallery), "index.html"), Path.Combine(Page(gallery), "start.html"));

        Assert.False(PictureStamp.IsCurrent(picture, Page(gallery)));
    }

    [Fact]
    public void Cooked_content_counts_by_its_name_which_is_the_hash_of_what_is_in_it()
    {
        const string Cooked = "Cove/_framework/supportFiles/105_717c6d4b8b3b4947b2d6818ea47499d4842828422708ac84dcfdfd6f2b22f155";
        using var gallery = Published();
        gallery.Write(Cooked, "mesh");
        var picture = gallery.Write("pictures/Cove.png", "png");
        PictureStamp.Write(picture, Page(gallery));

        gallery.Write(Cooked, "not read, since the name says what is in it");
        Assert.True(PictureStamp.IsCurrent(picture, Page(gallery)));

        File.Move(Path.Combine(gallery.Path, Cooked), Path.Combine(gallery.Path, Cooked[..^1] + "6"));
        Assert.False(PictureStamp.IsCurrent(picture, Page(gallery)));
    }

    [Fact]
    public void A_picture_that_was_never_stamped_is_stale()
    {
        using var gallery = Published();
        var picture = gallery.Write("pictures/Cove.png", "png");

        Assert.False(PictureStamp.IsCurrent(picture, Page(gallery)));
    }

    [Fact]
    public void A_stamp_without_its_picture_is_stale()
    {
        using var gallery = Published();
        var picture = gallery.Write("pictures/Cove.png", "png");
        PictureStamp.Write(picture, Page(gallery));

        File.Delete(picture);

        Assert.False(PictureStamp.IsCurrent(picture, Page(gallery)));
    }

    private static TempFolder Published()
    {
        var gallery = new TempFolder();
        gallery.Write("Cove/index.html", "<html>");
        gallery.Write("Cove/_framework/Cove.wasm", "built");
        return gallery;
    }

    private static string Page(TempFolder gallery) => Path.Combine(gallery.Path, "Cove");
}
