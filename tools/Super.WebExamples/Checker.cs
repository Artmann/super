using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http;
using StbImageSharp;

namespace Super.WebExamples;

/// <summary>
/// What one example's page posted after playing for a while in Chrome with <c>?check</c>: what it logged, its frames and
/// a picture of its canvas. See "Checking every example" in docs/web.md.
/// </summary>
internal sealed record CheckReport
{
    public bool Failed { get; init; }

    public IReadOnlyList<string> Errors { get; init; } = [];

    public IReadOnlyList<string> Warnings { get; init; } = [];

    public IReadOnlyList<string> GpuErrors { get; init; } = [];

    public int Frames { get; init; }

    public double? FirstFrameMs { get; init; }

    /// <summary>The time from each frame to the next, in milliseconds.</summary>
    public IReadOnlyList<double> Gaps { get; init; } = [];

    /// <summary>The time .NET spent in each frame, in milliseconds.</summary>
    public IReadOnlyList<double> Spent { get; init; } = [];

    /// <summary>The canvas after the last frame as a base64 PNG, or null when the page failed before it drew.</summary>
    public string? Picture { get; init; }
}

/// <summary>How one example did in the check, as the table and <c>check.json</c> show it.</summary>
internal sealed record CheckResult(string Name, IReadOnlyList<string> Problems, IReadOnlyList<string> Warnings, int Frames,
    double Fps, double SlowFrameMs, double DotnetMs, double FirstFrameSeconds)
{
    public bool Passed => Problems.Count == 0;
}

/// <summary>
/// Plays each published example in a headless Chrome on this machine's GPU with <c>?check</c>, and says which logged
/// an error, failed to start, drew fewer frames than it should or left its canvas one color. Their frame times are
/// written down too, though they don't fail the check yet. One at a time, so they don't share the GPU.
/// </summary>
internal sealed class Checker(string gallery, string url, CheckInbox inbox)
{
    /// <summary>
    /// How long each example plays after its first frame before it is measured: the browser compiles each pipeline as it
    /// is first drawn with, and a fresh profile has none cached, so the first seconds stall.
    /// </summary>
    public const int Warmup = 8;

    /// <summary>How long each example is measured for, after <see cref="Warmup"/>.</summary>
    public const int Seconds = 8;

    /// <summary>The fewest frames an example must play in <see cref="Seconds"/>; a few a second means it barely runs.</summary>
    private const int LeastFrames = 16;

    private const int Width = 1280;
    private const int Height = 720;

    /// <summary>How long an example may take to load and play before it counts as stuck.</summary>
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(2);

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private string Folder => Path.Combine(gallery, "check");

    /// <summary>Checks the examples in turn, prints a line for each and a table at the end, and writes <c>check.json</c>.</summary>
    public async Task<IReadOnlyList<CheckResult>> Check(IReadOnlyList<Example> examples)
    {
        Directory.CreateDirectory(Folder);
        Console.WriteLine($"Checking {examples.Count} examples in Chrome, {Warmup + Seconds} s each");
        var results = new List<CheckResult>();
        foreach (var example in examples)
        {
            var result = await CheckOne(example);
            results.Add(result);
            var verdict = result.Passed ? "ok" : $"FAILED: {result.Problems[0]}";
            Console.WriteLine($"  {example.Name}: {verdict}");
        }

        await File.WriteAllTextAsync(Path.Combine(Folder, "check.json"), JsonSerializer.Serialize(results, Json));
        Console.WriteLine(Table(results));
        Console.WriteLine($"Pictures and check.json are in {Folder}");
        return results;
    }

    /// <summary>The results as a table, one row an example.</summary>
    public static string Table(IReadOnlyList<CheckResult> results)
    {
        var lines = new List<string> { $"{"Example",-14} {"Result",-7} {"Frames",7} {"fps",6} {"Slow ms",8} {".NET ms",8} {"First s",8}" };
        foreach (var r in results)
        {
            lines.Add($"{r.Name,-14} {(r.Passed ? "ok" : "FAILED"),-7} {r.Frames,7} {r.Fps,6:0.0} {r.SlowFrameMs,8:0.0} {r.DotnetMs,8:0.0} {r.FirstFrameSeconds,8:0.0}");
        }

        foreach (var r in results.Where(r => !r.Passed))
        {
            lines.Add($"{r.Name}:");
            lines.AddRange(r.Problems.Select(problem => $"  {problem}"));
        }

        return string.Join(Environment.NewLine, lines);
    }

    /// <summary>Judges a report: what in it is a problem, in the order a reader should see them.</summary>
    public static CheckResult Judge(string name, CheckReport? report, byte[]? png)
    {
        if (report is null)
        {
            return new CheckResult(name, [$"The page posted nothing in {Timeout.TotalMinutes:0} minutes."], [], 0, 0, 0, 0, 0);
        }

        var gaps = report.Gaps.Order().ToList();
        double median = Percentile(gaps, 0.5);
        return new CheckResult(name, Problems(report, png), report.Warnings, report.Frames,
            median > 0 ? 1000 / median : 0, Percentile(gaps, 0.95), Percentile([.. report.Spent.Order()], 0.5),
            (report.FirstFrameMs ?? 0) / 1000);
    }

    // The errors it logged, then whether it played enough frames and drew a picture, unless it failed.
    private static List<string> Problems(CheckReport report, byte[]? png)
    {
        var problems = new List<string>();
        problems.AddRange(report.Errors);
        problems.AddRange(report.GpuErrors.Where(error => !report.Errors.Any(logged => logged.Contains(error, StringComparison.Ordinal))));
        if (report.Failed)
        {
            if (problems.Count == 0)
            {
                problems.Add("The page failed without saying why.");
            }

            return problems;
        }

        if (report.Frames < LeastFrames)
        {
            problems.Add($"It played {report.Frames} frames in {Seconds} s after warming up, fewer than {LeastFrames}.");
        }

        if (png is null)
        {
            problems.Add("It posted no picture of its canvas.");
        }
        else if (IsOneColor(png))
        {
            problems.Add("Its canvas is one color everywhere: it drew nothing.");
        }

        return problems;
    }

    /// <summary>Whether every pixel of the picture is within a step or two of the first one.</summary>
    public static bool IsOneColor(byte[] png)
    {
        var picture = ImageResult.FromMemory(png, ColorComponents.RedGreenBlue);
        var data = picture.Data;
        for (int i = 3; i < data.Length; i++)
        {
            if (Math.Abs(data[i] - data[i % 3]) > 2)
            {
                return false;
            }
        }

        return true;
    }

    private static double Percentile(IReadOnlyList<double> sorted, double fraction) =>
        sorted.Count == 0 ? 0 : sorted[Math.Min(sorted.Count - 1, (int)(fraction * sorted.Count))];

    private async Task<CheckResult> CheckOne(Example example)
    {
        var posted = inbox.Expect(example.Name);
        var profile = Path.Combine(Path.GetTempPath(), "super-check", example.Name);
        if (Directory.Exists(profile))
        {
            Directory.Delete(profile, recursive: true);
        }

        var page = $"{url}{example.Name}/index.html?check=/check/{example.Name}&warmup={Warmup}&seconds={Seconds}";
        using var chrome = StartChrome(profile, page);
        string? body = null;
        try
        {
            body = await posted.WaitAsync(Timeout);
        }
        catch (TimeoutException)
        {
            // Judged as posting nothing.
        }
        finally
        {
            chrome.Kill(entireProcessTree: true);
            await chrome.WaitForExitAsync();
            inbox.Forget(example.Name);
        }

        var report = body is null ? null : JsonSerializer.Deserialize<CheckReport>(body, Json);
        var png = report?.Picture is { } base64 ? Convert.FromBase64String(base64) : null;
        if (png is not null)
        {
            await File.WriteAllBytesAsync(Path.Combine(Folder, example.Name + ".png"), png);
        }

        return Judge(example.Name, report, png);
    }

    /// <summary>Opens the page in a headless Chrome with its own profile, throwing away what it prints.</summary>
    private static Process StartChrome(string profile, string page)
    {
        var chrome = Process.Start(new ProcessStartInfo(Chrome(), [
            "--headless=new", "--no-first-run", "--no-default-browser-check", $"--user-data-dir={profile}",
            $"--window-size={Width},{Height}", "--force-device-scale-factor=1", "--enable-unsafe-webgpu",
            "--autoplay-policy=no-user-gesture-required", page,
        ]) { RedirectStandardError = true, RedirectStandardOutput = true })!;
        chrome.ErrorDataReceived += (_, _) => { };
        chrome.OutputDataReceived += (_, _) => { };
        chrome.BeginErrorReadLine();
        chrome.BeginOutputReadLine();
        return chrome;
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
            ?? throw new InvalidOperationException("No Chrome found. Set SUPER_CHROME to its program to check the examples.");
    }
}

/// <summary>Takes the reports the pages post to <c>/check/Name</c> and hands each to whoever expects it.</summary>
internal sealed class CheckInbox
{
    private readonly ConcurrentDictionary<string, TaskCompletionSource<string>> _expected = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The report the named example will post.</summary>
    public Task<string> Expect(string name) =>
        _expected.GetOrAdd(name, _ => new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously)).Task;

    public void Forget(string name) => _expected.TryRemove(name, out _);

    /// <summary>Takes a POST to <c>/check/Name</c>, and passes anything else on.</summary>
    public async Task Take(HttpContext context, RequestDelegate next)
    {
        var path = context.Request.Path.Value ?? "";
        if (!HttpMethods.IsPost(context.Request.Method) || !path.StartsWith("/check/", StringComparison.Ordinal))
        {
            await next(context);
            return;
        }

        using var reader = new StreamReader(context.Request.Body);
        var body = await reader.ReadToEndAsync();
        if (_expected.TryGetValue(path["/check/".Length..], out var waiting))
        {
            waiting.TrySetResult(body);
        }

        context.Response.StatusCode = 204;
    }
}
