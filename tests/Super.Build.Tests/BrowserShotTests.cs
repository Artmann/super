using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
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

    private async Task Compare(string example, double leastPsnr)
    {
        string work = Path.Combine(Path.GetTempPath(), "super-browser-shot", example);
        if (Directory.Exists(work))
        {
            Directory.Delete(work, recursive: true);
        }

        Directory.CreateDirectory(work);
        string project = Path.Combine(RepositoryRoot(), "examples", example, $"{example}.csproj");
        string web = Path.Combine(work, "web");
        string desktopShot = Path.Combine(work, "desktop.png");
        string browserShot = Path.Combine(work, "browser.png");

        await Run("dotnet", ["publish", project, "-c", "Release", "-r", "browser-wasm", "-p:RunAOTCompilation=false", "-o", web]);
        await Run("dotnet", [
            "run", "--project", project, "-c", "Release", "--",
            "--screenshot", desktopShot, "--seed", $"{Seed}", "--ticks", $"{Ticks}", "--size", $"{Width}x{Height}", "--no-trace",
        ]);

        byte[] png = await BrowserShot(web, Path.Combine(work, "chrome"));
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
    /// Serves the published folder, opens it in a headless Chrome with <c>?shot=</c>, and returns the PNG the page posts.
    /// A page that fails posts its error instead, which fails the test with it.
    /// </summary>
    private async Task<byte[]> BrowserShot(string folder, string profile)
    {
        int port = FreePort();
        using var listener = new HttpListener();
        listener.Prefixes.Add($"http://localhost:{port}/");
        listener.Start();

        string page = $"http://localhost:{port}/index.html?seed={Seed}&ticks={Ticks}&size={Width}x{Height}&shot=/shot";
        var chrome = Process.Start(new ProcessStartInfo(Chrome(), [
            "--headless=new", "--no-first-run", "--no-default-browser-check", $"--user-data-dir={profile}",
            // The canvas holds the size the page is given; the window only has to have room for it.
            $"--window-size={Width + 200},{Height + 300}", "--force-device-scale-factor=1", "--enable-unsafe-webgpu", page,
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
                if (context.Request.HttpMethod == "POST" && context.Request.Url!.AbsolutePath == "/shot")
                {
                    using var body = new MemoryStream();
                    await context.Request.InputStream.CopyToAsync(body);
                    context.Response.Close();
                    if (context.Request.ContentType != "image/png")
                    {
                        Assert.Fail($"The page failed: {Encoding.UTF8.GetString(body.ToArray())}");
                    }

                    return body.ToArray();
                }

                await Serve(context, folder);
            }
        }
        catch (OperationCanceledException)
        {
            Assert.Fail($"The page posted no shot in {ShotTimeout.TotalMinutes} minutes. Chrome said:\n{log}");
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
