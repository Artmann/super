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

    // How close the browser's picture must come to the desktop's, as the peak signal-to-noise ratio of their colors in
    // decibels. Identical pictures are infinite, and a black canvas against Shapes is about 8.
    [Fact]
    public Task Shapes_in_the_browser_looks_like_the_desktop() => Compare("Shapes", leastPsnr: 40);

    [Fact]
    public Task Hamlet_in_the_browser_looks_like_the_desktop() => Compare("Hamlet", leastPsnr: 35);

    [Fact]
    public Task Courtyard_in_the_browser_looks_like_the_desktop() => Compare("Courtyard", leastPsnr: 36);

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
            web, Path.Combine(work, "chrome"), $"seed={Seed}&size={Width}x{Height}&seconds={Seconds}&listen=/listen", "/listen",
            ["--autoplay-policy=no-user-gesture-required"]);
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

    private Task Publish(string project, string web) =>
        Run("dotnet", ["publish", project, "-c", "Release", "-r", "browser-wasm", "-p:RunAOTCompilation=false", "-o", web]);

    private async Task Compare(string example, double leastPsnr, int ticks = Ticks)
    {
        (string work, string project) = Fresh(example);
        string web = Path.Combine(work, "web");
        string desktopShot = Path.Combine(work, "desktop.png");
        string browserShot = Path.Combine(work, "browser.png");

        await Publish(project, web);
        await Run("dotnet", [
            "run", "--project", project, "-c", "Release", "--",
            "--screenshot", desktopShot, "--seed", $"{Seed}", "--ticks", $"{ticks}", "--size", $"{Width}x{Height}", "--no-trace",
        ]);

        (string type, byte[] png) = await BrowserPost(
            web, Path.Combine(work, "chrome"), $"seed={Seed}&ticks={ticks}&size={Width}x{Height}&shot=/shot", "/shot", []);
        Assert.True(type == "image/png", $"The page failed: {Encoding.UTF8.GetString(png)}");
        await File.WriteAllBytesAsync(browserShot, png);
        output.WriteLine($"Desktop: {desktopShot}");
        output.WriteLine($"Browser: {browserShot}");

        var desktop = ImageResult.FromMemory(await File.ReadAllBytesAsync(desktopShot), ColorComponents.RedGreenBlueAlpha);
        var browser = ImageResult.FromMemory(png, ColorComponents.RedGreenBlueAlpha);
        Assert.Equal((Width, Height), (desktop.Width, desktop.Height));
        Assert.Equal((Width, Height), (browser.Width, browser.Height));

        double psnr = ColorPsnr(desktop.Data, browser.Data);
        output.WriteLine($"PSNR: {psnr:F2} dB");
        Assert.True(psnr >= leastPsnr, $"The browser's picture is {psnr:F2} dB from the desktop's, below {leastPsnr}. See {work}.");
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
    /// Serves the published folder, opens it in a headless Chrome with <paramref name="query"/>, and returns what the page
    /// posts to <paramref name="path"/>, with its content type. A page that fails posts its error as text instead.
    /// </summary>
    private async Task<(string Type, byte[] Body)> BrowserPost(string folder, string profile, string query, string path, string[] flags)
    {
        int port = FreePort();
        using var listener = new HttpListener();
        listener.Prefixes.Add($"http://localhost:{port}/");
        listener.Start();

        string page = $"http://localhost:{port}/index.html?{query}";
        var chrome = Process.Start(new ProcessStartInfo(Chrome(), [
            "--headless=new", "--no-first-run", "--no-default-browser-check", $"--user-data-dir={profile}",
            // The canvas holds the size the page is given; the window only has to have room for it.
            $"--window-size={Width + 200},{Height + 300}", "--force-device-scale-factor=1", "--enable-unsafe-webgpu", .. flags, page,
        ]) { RedirectStandardError = true, RedirectStandardOutput = true })!;
        var log = new StringBuilder();
        chrome.ErrorDataReceived += (_, line) => log.AppendLine(line.Data);
        chrome.BeginErrorReadLine();
        chrome.BeginOutputReadLine();

        try
        {
            using var timeout = new CancellationTokenSource(ShotTimeout);
            while (true)
            {
                var context = await listener.GetContextAsync().WaitAsync(timeout.Token);
                if (context.Request.HttpMethod == "POST" && context.Request.Url!.AbsolutePath == path)
                {
                    using var body = new MemoryStream();
                    await context.Request.InputStream.CopyToAsync(body);
                    context.Response.Close();
                    return (context.Request.ContentType ?? "", body.ToArray());
                }

                await Serve(context, folder);
            }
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
        var process = Process.Start(new ProcessStartInfo(program, arguments)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = RepositoryRoot(),
        })!;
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
