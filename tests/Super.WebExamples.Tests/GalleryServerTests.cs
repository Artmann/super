namespace Super.WebExamples.Tests;

public class GalleryServerTests
{
    [Fact]
    [Trait("Speed", "Slow")]
    public async Task Serves_the_gallery_page_and_a_games_files_with_types_the_browser_runs()
    {
        using var gallery = new TempFolder();
        gallery.Write("index.html", "the gallery");
        gallery.Write("Cove/index.html", "the game");
        gallery.Write("Cove/_framework/dotnet.native.wasm", "wasm");
        gallery.Write("Cove/_framework/content.dat", "data");

        var (app, url) = await GalleryServer.Start(gallery.Path);
        await using (app)
        {
            using var http = new HttpClient { BaseAddress = new Uri(url) };

            Assert.Equal("the gallery", await http.GetStringAsync(""));
            Assert.Equal("the game", await http.GetStringAsync("Cove/"));
            using var wasm = await http.GetAsync("Cove/_framework/dotnet.native.wasm");
            Assert.Equal("application/wasm", wasm.Content.Headers.ContentType?.MediaType);
            using var data = await http.GetAsync("Cove/_framework/content.dat");
            Assert.Equal("data", await data.Content.ReadAsStringAsync());
            Assert.Equal("no-cache", wasm.Headers.CacheControl?.ToString());
        }
    }
}
