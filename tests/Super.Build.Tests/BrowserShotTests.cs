using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using StbImageSharp;
using Xunit.Abstractions;

namespace Super.Build.Tests;

/// <summary>
/// Publishes a game for the browser, plays it in a headless Chrome and compares its picture with the desktop's. The
/// browser draws through WebGPU and the desktop through Vulkan, from the same shaders, so the two should differ only by
/// rounding and by the effects the browser doesn't have yet.
/// </summary>
[Trait("Needs", "Browser")]
[Trait("Needs", "GPU")]
[Trait("Speed", "Slow")]
public sealed class BrowserShotTests(ITestOutputHelper output)
{
    private const int Width = 640;
    private const int Height = 360;
    private const int Seed = 7;
    private const int Ticks = 60;

    private static readonly TimeSpan ShotTimeout = TimeSpan.FromMinutes(5);

    // How many times Chrome is opened when its network service keeps crashing.
    private const int ChromeTries = 3;

    // How long Chrome's processes may hold its profile after it was stopped. They take well under a second.
    private static readonly TimeSpan ProfileTimeout = TimeSpan.FromSeconds(30);

    // Chrome gives WebGPU through SwiftShader with this, in software. A runner with no GPU has no other adapter, so the
    // smoke test always uses it and fails the same on a desktop as in CI.
    private static readonly string[] SoftwareWebGpu = ["--use-webgpu-adapter=swiftshader"];

    // How close the browser's picture must come to the desktop's, as the peak signal-to-noise ratio of their colors in
    // decibels. Identical pictures are infinite, and a black canvas against Shapes is about 8.
    [Fact]
    public Task Shapes_in_the_browser_looks_like_the_desktop() => Compare("Shapes", leastPsnr: 40);

    [Fact]
    public Task Hamlet_in_the_browser_looks_like_the_desktop() => Compare("Hamlet", leastPsnr: 35);

    [Fact]
    public Task Courtyard_in_the_browser_looks_like_the_desktop() => Compare("Courtyard", leastPsnr: 36);

    // Without rg11b10ufloat-renderable the bounce light is drawn into rgba16float, which keeps more of it, so the picture
    // is as close to the desktop's, and no WebGPU call is refused for the format.
    [Fact]
    public Task Courtyard_without_rg11b10ufloat_renderable_looks_like_the_desktop() =>
        Compare("Courtyard", leastPsnr: 36, query: "&gpu-without=rg11b10ufloat-renderable");

    // Cannonball's shot is mid-crash, after 200 ticks of Jolt, which links into the page's WebAssembly, so a body that
    // falls or flies elsewhere in the browser shows here. The stuntman is from Mixamo, which the repository doesn't hold.
    [Fact]
    [Trait("Needs", "Assets")]
    public Task Cannonball_in_the_browser_looks_like_the_desktop() => Compare("Cannonball", leastPsnr: 30, ticks: 200);

    /// <summary>
    /// Forest's ambience plays from the start. Chrome is told to let a page play sound without a click, and plays it into
    /// a stand-in when there's no sound card. Once loaded, the frames must keep the speakers fed: the second half of the
    /// listen may break up only once or twice.
    /// </summary>
    [Fact]
    public async Task Forest_in_the_browser_plays_sound()
    {
        const int Seconds = 12;
        (string work, string project) = Fresh("Forest");
        string web = Path.Combine(work, "web");
        await Publish(project, web);

        (string type, byte[] body) = await BrowserPost(
            web, Path.Combine(work, "chrome"), $"index.html?seed={Seed}&size={Width}x{Height}&seconds={Seconds}&listen=/listen",
            "/listen", ["--autoplay-policy=no-user-gesture-required"]);
        string json = Encoding.UTF8.GetString(body);
        Assert.True(type == "application/json", $"The page failed: {json}");
        output.WriteLine(json);

        using var heard = JsonDocument.Parse(json);
        JsonElement halfway = heard.RootElement.GetProperty("halfway");
        JsonElement end = heard.RootElement.GetProperty("end");
        Assert.Equal("running", end.GetProperty("state").GetString());

        // Played and sent are in frames at 48 kHz; the second half is six seconds, so most of 288000 frames.
        long played = end.GetProperty("played").GetInt64() - halfway.GetProperty("played").GetInt64();
        Assert.True(played > 48000 * Seconds / 2 * 9 / 10, $"Only {played} frames played in the second half.");
        Assert.True(end.GetProperty("peak").GetDouble() > 0.001, $"Everything played was silent: {json}");
        // This build isn't compiled ahead of time and headless Chrome gives it few frames, so the odd stall, such as a
        // collection, outlasts even the longest lead. Breaking up with every few frames, as a fixed 100 ms lead did here
        // over 40 times, fails.
        int breaks = end.GetProperty("underruns").GetInt32() - halfway.GetProperty("underruns").GetInt32();
        Assert.True(breaks <= 2, $"The sound broke up {breaks} times in the second half: {json}");
    }

    /// <summary>
    /// Shapes publishes and its page starts on a runner with no GPU, through SwiftShader, Chrome's WebGPU in software,
    /// and says what the renderer lacks there rather than drawing a broken frame. SwiftShader has no
    /// texture-formats-tier1 or tier2, which the renderer doesn't need, but reads only 16 textures a shader, and the
    /// lighting pass reads more.
    /// </summary>
    [Fact]
    [Trait("Web", "Smoke")]
    public async Task Software_WebGPU_is_told_it_reads_too_few_textures_a_shader()
    {
        string said = await SaidOnSoftwareWebGpu("");

        Assert.Equal("This GPU's WebGPU reads only 16 textures a shader, and the game needs 32.", said);
    }

    /// <summary>
    /// A GPU without a feature the renderer can't do without is told which, before anything else it lacks.
    /// SwiftShader has texture-compression-bc, so the page is told to treat it as missing.
    /// </summary>
    [Fact]
    [Trait("Web", "Smoke")]
    public async Task A_browser_without_the_features_the_renderer_needs_is_told_which()
    {
        string said = await SaidOnSoftwareWebGpu("&gpu-without=texture-compression-bc");

        Assert.Equal("This GPU's WebGPU lacks texture-compression-bc, which the game needs.", said);
    }

    // Publishes Shapes, opens it with the page options in query added on SwiftShader, and returns what the page said in
    // place of the shot.
    private async Task<string> SaidOnSoftwareWebGpu(string query)
    {
        (string work, string project) = Fresh("Shapes");
        string web = Path.Combine(work, "web");
        await Publish(project, web);

        (string type, byte[] body) = await BrowserPost(
            web, Path.Combine(work, "chrome"), $"index.html?{ShotQuery(Ticks)}{query}", "/shot", SoftwareWebGpu);

        string said = Encoding.UTF8.GetString(body);
        Assert.True(type == "text/plain", $"The page posted {type}, not a sentence: {said[..Math.Min(said.Length, 200)]}");
        return said;
    }

    /// <summary>
    /// Shapes publishes, loads and draws in the browser without a desktop to compare with. A canvas that stayed black,
    /// or a page that failed, has only a colour or two.
    /// </summary>
    [Fact]
    public async Task Shapes_draws_in_the_browser()
    {
        (string work, string project) = Fresh("Shapes");
        string web = Path.Combine(work, "web");
        await Publish(project, web);

        var picture = await BrowserShot(web, work, $"index.html?{ShotQuery(Ticks)}", Path.Combine(work, "browser.png"));
        int colors = picture.Data.Chunk(4).Select(pixel => (pixel[0] << 16) | (pixel[1] << 8) | pixel[2]).Distinct().Count();
        output.WriteLine($"Colors: {colors}");
        Assert.True(colors > 100, $"The browser's picture has only {colors} colours. See {work}.");
    }

    /// <summary>
    /// In another page's frame, as on itch.io, the game asks for a click before it takes the keys, and the click gives
    /// them to the canvas. The game plays behind the cover all the same.
    /// </summary>
    [Fact]
    public async Task A_game_in_a_frame_asks_for_a_click_first()
    {
        (string work, string project) = Fresh("Shapes");
        string web = Path.Combine(work, "web");
        await Publish(project, web);

        // Waits for frames, looks at the cover, clicks it, and posts what it saw before and after.
        const string Report = """
            const watch = setInterval(() => {
              const game = document.querySelector('iframe').contentWindow;
              if (!(game.superStats?.frames > 0)) { return; }
              clearInterval(watch);
              const play = game.document.getElementById('play');
              const before = { shown: !play.hidden, text: play.textContent };
              play.click();
              const after = { shown: !play.hidden, focused: game.document.activeElement?.id ?? null };
              fetch('/cover', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ before, after }) });
            }, 100);
            """;
        (string type, byte[] body) = await BrowserPost(
            web, Path.Combine(work, "chrome"), "framed.html", "/cover", [],
            new Dictionary<string, string>
            {
                ["/framed.html"] = $"""
                    <!doctype html>
                    <body style="margin:0">
                    <iframe src="index.html?seed={Seed}&size={Width}x{Height}&frames=timer" width="{Width}" height="{Height}"></iframe>
                    <script>{Report}</script>
                    """,
            });
        string json = Encoding.UTF8.GetString(body);
        Assert.True(type == "application/json", $"The page failed: {json}");
        output.WriteLine(json);

        using var cover = JsonDocument.Parse(json);
        JsonElement before = cover.RootElement.GetProperty("before");
        JsonElement after = cover.RootElement.GetProperty("after");
        Assert.True(before.GetProperty("shown").GetBoolean(), $"No cover before the click: {json}");
        Assert.Equal("Click to play", before.GetProperty("text").GetString());
        Assert.False(after.GetProperty("shown").GetBoolean(), $"The cover stayed after the click: {json}");
        Assert.Equal("game", after.GetProperty("focused").GetString());
    }

    private static (string Work, string Project) Fresh(string example)
    {
        string work = Path.Combine(Path.GetTempPath(), "super-browser-shot", example);
        if (Directory.Exists(work))
        {
            Directory.Delete(work, recursive: true);
        }

        Directory.CreateDirectory(work);
        return (work, Path.Combine(RepositoryRoot(), "examples", example, $"{example}.csproj"));
    }

    private async Task Publish(string project, string web)
    {
        await Run("dotnet", ["publish", project, "-c", "Release", "-r", "browser-wasm", "-p:RunAOTCompilation=false", "-o", web]);

        // The page gives its static draws the ids of a desktop bake from these, and without them every bake is stale.
        string files = Path.Combine(web, "_framework", "supportFiles");
        Assert.True(
            Directory.EnumerateFiles(files, "*_lighting.frag.spv.sha256").Any(),
            $"The web build has no desktop hash of the lighting shader in {files}.");
    }

    // Compares the browser's shot of an example, with the page options in query added, with the desktop's.
    private async Task Compare(string example, double leastPsnr, int ticks = Ticks, string query = "")
    {
        (string work, string project) = Fresh(example);
        string web = Path.Combine(work, "web");
        string browserShot = Path.Combine(work, "browser.png");

        await Publish(project, web);
        string desktopShot = await DesktopShot(project, work, "desktop.png", [], ticks);
        var browser = await BrowserShot(web, work, $"index.html?{ShotQuery(ticks)}{query}", browserShot);
        output.WriteLine($"Desktop: {desktopShot}");
        output.WriteLine($"Browser: {browserShot}");

        double psnr = ColorPsnr(Picture(desktopShot).Data, browser.Data);
        output.WriteLine($"PSNR: {psnr:F2} dB");
        Assert.True(psnr >= leastPsnr, $"The browser's picture is {psnr:F2} dB from the desktop's, below {leastPsnr}. See {work}.");
    }

    /// <summary>
    /// Skylark's title shows the best time once there is one. The page's storage is given a record before the game
    /// loads, and the title in the browser must look like the desktop's with that record, not like the one without.
    /// </summary>
    [Fact]
    public async Task A_record_kept_in_the_pages_storage_shows_on_Skylarks_title()
    {
        (string work, string project) = Fresh("Skylark");
        string web = Path.Combine(work, "web");
        string withRecord = Path.Combine(work, "with-record");
        Directory.CreateDirectory(withRecord);
        await File.WriteAllTextAsync(Path.Combine(withRecord, "Records.json"), Record);

        await Publish(project, web);
        string recordShot = await DesktopShot(project, work, "desktop-record.png", ["--user-data", withRecord]);
        string emptyShot = await DesktopShot(project, work, "desktop-empty.png", ["--user-data", Path.Combine(work, "empty")]);

        var browser = await BrowserShot(
            web, work, "saves.html", Path.Combine(work, "browser.png"), Harness(Record, $"src=\"index.html?{ShotQuery(Ticks)}\""));

        double toRecord = ColorPsnr(Picture(recordShot).Data, browser.Data);
        double toEmpty = ColorPsnr(Picture(emptyShot).Data, browser.Data);
        output.WriteLine($"PSNR to the desktop with the record: {toRecord:F2} dB, without: {toEmpty:F2} dB");
        Assert.True(toRecord > toEmpty, $"The browser's title looks more like the one without a record. See {work}.");
        Assert.True(toRecord >= 35, $"The browser's title is {toRecord:F2} dB from the desktop's with the record. See {work}.");
    }

    /// <summary>
    /// A kept file the game can't read is set aside as <c>.broken</c> in the page's storage too, as it is in a desktop's
    /// folder, so the player's next run starts clean and the broken text is still there to look at.
    /// </summary>
    [Fact]
    public async Task A_broken_kept_file_is_set_aside_in_the_pages_storage()
    {
        (string work, string project) = Fresh("Skylark");
        string web = Path.Combine(work, "web");
        await Publish(project, web);

        // Waits for the game to read the record, then posts every key it keeps.
        const string Report = """
            const watch = setInterval(() => {
              if (localStorage.getItem('super/skylark/Records.json.broken') === null) { return; }
              clearInterval(watch);
              const kept = {};
              for (let i = 0; i < localStorage.length; i++) { kept[localStorage.key(i)] = localStorage.getItem(localStorage.key(i)); }
              fetch('/kept', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(kept) });
            }, 100);
            """;
        (string type, byte[] body) = await BrowserPost(
            web, Path.Combine(work, "chrome"), "saves.html", "/kept", [],
            Harness("{", $"src=\"index.html?seed={Seed}&size={Width}x{Height}\"", Report));
        string json = Encoding.UTF8.GetString(body);
        Assert.True(type == "application/json", $"The page failed: {json}");
        output.WriteLine(json);

        var kept = JsonSerializer.Deserialize<Dictionary<string, string>>(json)!;
        Assert.Equal(["super/skylark/Records.json.broken"], kept.Keys);
        Assert.Equal("{", kept["super/skylark/Records.json.broken"]);
    }

    private const string Record = """{ "BestSeconds": 83.5 }""";

    /// <summary>A page that gives the storage Skylark's record, then opens the game in a frame the size of a shot.</summary>
    private static Dictionary<string, string> Harness(string record, string frame, string script = "") => new()
    {
        ["/saves.html"] = $$"""
            <!doctype html>
            <body style="margin:0">
            <script>
              localStorage.clear();
              localStorage.setItem('super/skylark/Records.json', {{JsonSerializer.Serialize(record)}});
              {{script}}
            </script>
            <iframe {{frame}} width="{{Width}}" height="{{Height}}" style="border:0;display:block"></iframe>
            """,
    };

    private static string ShotQuery(int ticks) => $"seed={Seed}&ticks={ticks}&size={Width}x{Height}&shot=/shot";

    private async Task<string> DesktopShot(string project, string work, string name, string[] extra, int ticks = Ticks)
    {
        string shot = Path.Combine(work, name);
        await Run("dotnet", [
            "run", "--project", project, "-c", "Release", "--",
            "--screenshot", shot, "--seed", $"{Seed}", "--ticks", $"{ticks}", "--size", $"{Width}x{Height}", "--no-trace", .. extra,
        ]);
        return shot;
    }

    private async Task<ImageResult> BrowserShot(
        string web, string work, string page, string file, IReadOnlyDictionary<string, string>? pages = null)
    {
        (string type, byte[] png) = await BrowserPost(web, Path.Combine(work, "chrome"), page, "/shot", [], pages);
        Assert.True(type == "image/png", $"The page failed: {Encoding.UTF8.GetString(png)}");
        await File.WriteAllBytesAsync(file, png);
        var picture = ImageResult.FromMemory(png, ColorComponents.RedGreenBlueAlpha);
        Assert.Equal((Width, Height), (picture.Width, picture.Height));
        return picture;
    }

    private static ImageResult Picture(string file)
    {
        var picture = ImageResult.FromMemory(File.ReadAllBytes(file), ColorComponents.RedGreenBlueAlpha);
        Assert.Equal((Width, Height), (picture.Width, picture.Height));
        return picture;
    }

    /// <summary>The peak signal-to-noise ratio of two RGBA pictures' red, green and blue, in decibels.</summary>
    private static double ColorPsnr(byte[] expected, byte[] actual)
    {
        double squares = 0;
        long values = 0;
        for (int pixel = 0; pixel < expected.Length; pixel += 4)
        {
            for (int channel = 0; channel < 3; channel++)
            {
                double difference = expected[pixel + channel] - actual[pixel + channel];
                squares += difference * difference;
                values++;
            }
        }

        return squares == 0 ? double.PositiveInfinity : 10 * Math.Log10(255.0 * 255.0 * values / squares);
    }

    /// <summary>
    /// Serves the published folder and <paramref name="pages"/>, opens <paramref name="start"/> in a headless Chrome, and
    /// returns what the page posts to <paramref name="path"/>, with its content type. A page that fails posts its error as
    /// text instead. When Chrome's network service crashes, the page loses what it was loading and can't post its error
    /// either, so Chrome is opened again.
    /// </summary>
    private async Task<(string Type, byte[] Body)> BrowserPost(
        string folder, string profile, string start, string path, string[] flags, IReadOnlyDictionary<string, string>? pages = null)
    {
        for (int attempt = 1; attempt <= ChromeTries; attempt++)
        {
            if (await TryBrowserPost(folder, profile, start, path, flags, pages) is { } posted)
            {
                return posted;
            }

            output.WriteLine($"Chrome's network service crashed on try {attempt} of {ChromeTries}.");
        }

        throw new InvalidOperationException($"Chrome's network service crashed all {ChromeTries} times the page was opened.");
    }

    // What the page posts, or null when Chrome's network service crashed before it did.
    private async Task<(string Type, byte[] Body)?> TryBrowserPost(
        string folder, string profile, string start, string path, string[] flags, IReadOnlyDictionary<string, string>? pages)
    {
        int port = FreePort();
        using var listener = new HttpListener();
        listener.Prefixes.Add($"http://localhost:{port}/");
        listener.Start();

        string page = $"http://localhost:{port}/{start}";
        var chrome = Process.Start(new ProcessStartInfo(Chrome(), [
            "--headless=new", "--no-first-run", "--no-default-browser-check", $"--user-data-dir={profile}",
            // The canvas holds the size the page is given; the window only has to have room for it.
            $"--window-size={Width + 200},{Height + 300}", "--force-device-scale-factor=1", "--enable-unsafe-webgpu", .. flags, page,
        ]) { RedirectStandardError = true, RedirectStandardOutput = true })!;
        var log = new StringBuilder();
        using var crashed = new CancellationTokenSource();
        chrome.ErrorDataReceived += (_, line) =>
        {
            log.AppendLine(line.Data);
            if (line.Data?.Contains("Network service crashed", StringComparison.Ordinal) == true)
            {
                crashed.Cancel();
            }
        };
        chrome.BeginErrorReadLine();
        chrome.BeginOutputReadLine();

        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(crashed.Token);
            timeout.CancelAfter(ShotTimeout);
            while (true)
            {
                var context = await listener.GetContextAsync().WaitAsync(timeout.Token);
                try
                {
                    if (context.Request.HttpMethod == "POST" && context.Request.Url!.AbsolutePath == path)
                    {
                        using var body = new MemoryStream();
                        await context.Request.InputStream.CopyToAsync(body);
                        context.Response.Close();
                        string type = context.Request.ContentType ?? "";
                        // Text is why the page failed, which after a crash is only that its requests were lost.
                        bool lost = crashed.IsCancellationRequested && type.StartsWith("text/plain", StringComparison.Ordinal);
                        return lost ? null : (type, body.ToArray());
                    }

                    if (pages is not null && pages.TryGetValue(context.Request.Url!.AbsolutePath, out string? html))
                    {
                        using var response = context.Response;
                        response.ContentType = "text/html";
                        await response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes(html));
                        continue;
                    }

                    await Serve(context, folder);
                }
                catch (HttpListenerException error)
                {
                    // Chrome dropped the request. If its network service crashed, its log says so next.
                    output.WriteLine($"Chrome dropped {context.Request.Url}: {error.Message}");
                }
            }
        }
        catch (OperationCanceledException) when (crashed.IsCancellationRequested)
        {
            return null;
        }
        catch (OperationCanceledException)
        {
            Assert.Fail($"The page posted nothing to {path} in {ShotTimeout.TotalMinutes} minutes. Chrome said:\n{log}");
            throw;
        }
        finally
        {
            chrome.Kill(entireProcessTree: true);
            await chrome.WaitForExitAsync();
            await DeleteProfile(profile);
        }
    }

    // Chrome's other processes end a moment after the one that was waited for, and until then Windows refuses to delete
    // the files they hold. The next test starts by deleting the folder the profile is in.
    private async Task DeleteProfile(string profile)
    {
        var waited = Stopwatch.StartNew();
        while (Directory.Exists(profile))
        {
            try
            {
                Directory.Delete(profile, recursive: true);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                if (waited.Elapsed > ProfileTimeout)
                {
                    // Not thrown, which would hide why the test itself failed.
                    output.WriteLine($"Chrome's profile is still in use after {ProfileTimeout.TotalSeconds} seconds: {error.Message}");
                    return;
                }

                await Task.Delay(50);
            }
        }
    }

    private static async Task Serve(HttpListenerContext context, string folder)
    {
        using var response = context.Response;
        string relative = Uri.UnescapeDataString(context.Request.Url!.AbsolutePath.TrimStart('/'));
        string path = Path.GetFullPath(Path.Combine(folder, relative));
        if (!path.StartsWith(Path.GetFullPath(folder), StringComparison.OrdinalIgnoreCase) || !File.Exists(path))
        {
            response.StatusCode = 404;
            return;
        }

        response.ContentType = Path.GetExtension(path) switch
        {
            ".html" => "text/html",
            ".js" or ".mjs" => "text/javascript",
            ".css" => "text/css",
            ".wasm" => "application/wasm",
            ".json" => "application/json",
            _ => "application/octet-stream",
        };
        await using var file = File.OpenRead(path);
        await file.CopyToAsync(response.OutputStream);
    }

    private async Task Run(string program, string[] arguments)
    {
        var start = new ProcessStartInfo(program, arguments)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = RepositoryRoot(),
        };
        // WaitForExitAsync also waits for the output to end. MSBuild nodes started by this build would hold the output
        // open for the 15 minutes they wait to be reused, which a runner with no nodes running already always starts.
        start.Environment["MSBUILDDISABLENODEREUSE"] = "1";
        var process = Process.Start(start)!;
        var said = new StringBuilder();
        process.OutputDataReceived += (_, line) => said.AppendLine(line.Data);
        process.ErrorDataReceived += (_, line) => said.AppendLine(line.Data);
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        await process.WaitForExitAsync();
        output.WriteLine($"{program} {string.Join(' ', arguments)}");
        Assert.True(process.ExitCode == 0, $"{program} {string.Join(' ', arguments)} exited with {process.ExitCode}:\n{said}");
    }

    /// <summary>Chrome where <c>SUPER_CHROME</c> says, or where it installs itself.</summary>
    private static string Chrome()
    {
        string[] places =
        [
            Environment.GetEnvironmentVariable("SUPER_CHROME") ?? "",
            @"C:\Program Files\Google\Chrome\Application\chrome.exe",
            "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome",
            "/usr/bin/google-chrome",
        ];
        return places.FirstOrDefault(File.Exists)
            ?? throw new InvalidOperationException("No Chrome found. Set SUPER_CHROME to its program to run the browser tests.");
    }

    private static int FreePort()
    {
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        return ((IPEndPoint)probe.LocalEndpoint).Port;
    }

    private static string RepositoryRoot() => ProjectGraphTests.RepositoryRoot();
}
