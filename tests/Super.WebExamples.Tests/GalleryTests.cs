namespace Super.WebExamples.Tests;

public class GalleryTests
{
    [Fact]
    public void DescriptionHtml_escapes_the_text_keeps_a_link_as_its_text_and_marks_code()
    {
        var html = Gallery.DescriptionHtml("Built in [the guide](docs/guides/x.md) with `Spawn` & <b>");

        Assert.Equal("Built in the guide with <code>Spawn</code> &amp; &lt;b&gt;", html);
    }

    [Fact]
    public void Write_lists_only_the_examples_that_were_published_with_their_pictures()
    {
        using var gallery = new TempFolder();
        gallery.Write("Cove/index.html", "");
        gallery.Write("pictures/Cove.png", "");
        gallery.Write("Anvil/index.html", "");
        Example[] examples =
        [
            new("Cove", "Cove.csproj", "Waves"),
            new("Anvil", "Anvil.csproj", "A forge"),
            new("Bell", "Bell.csproj", "Never published"),
        ];

        var listed = Gallery.Write(gallery.Path, examples);

        Assert.Equal(["Cove", "Anvil"], listed);
        var page = File.ReadAllText(Path.Combine(gallery.Path, "index.html"));
        Assert.Contains("""{"name":"Cove","description":"Waves","picture":"pictures/Cove.png"}""", page);
        Assert.Contains("""{"name":"Anvil","description":"A forge","picture":null}""", page);
        Assert.DoesNotContain("Bell", page);
    }

    [Fact]
    public void Write_keeps_a_description_from_closing_the_pages_script()
    {
        using var gallery = new TempFolder();
        gallery.Write("Cove/index.html", "");

        Gallery.Write(gallery.Path, [new("Cove", "Cove.csproj", "</script><script>alert(1)</script>")]);

        var page = File.ReadAllText(Path.Combine(gallery.Path, "index.html"));
        Assert.Equal(1, page.Split("</script>").Length - 1);
    }
}
