using System.Diagnostics;

namespace Super.WebExamples;

/// <summary>
/// Publishes examples into the gallery's folder: each one's page in a folder of its name, its card's picture in
/// <c>pictures</c>, and what dotnet printed in <c>logs</c>.
/// </summary>
internal sealed class Publisher(string root, string gallery, WebExamplesOptions options)
{
    /// <summary>The size of a card's picture, which the page shows at half that or less.</summary>
    public const string PictureSize = "640x360";

    /// <summary>Publishes the example and takes its picture. Returns false, having said why, when the publish fails.</summary>
    public async Task<bool> Publish(Example example)
    {
        var folder = Path.Combine(gallery, example.Name);
        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, recursive: true);
        }

        var log = Path.Combine(gallery, "logs", example.Name + ".log");
        Directory.CreateDirectory(Path.GetDirectoryName(log)!);
        File.Delete(log);

        var aot = options.Aot ? "true" : "false";
        if (!await Run(log, "publish", example.Project, "-c", "Release", "-r", "browser-wasm",
            $"-p:RunAOTCompilation={aot}", "-o", folder))
        {
            Console.WriteLine($"  {example.Name} didn't publish. What dotnet said is in {log}");
            return false;
        }

        if (options.Pictures)
        {
            var picture = Path.Combine(gallery, "pictures", example.Name + ".png");
            Directory.CreateDirectory(Path.GetDirectoryName(picture)!);
            if (!await Run(log, "run", "-c", "Release", "--project", example.Project, "--",
                "--screenshot", picture, "--size", PictureSize, "--seed", "1", "--ticks", "120"))
            {
                Console.WriteLine($"  {example.Name} published, but its picture failed. What dotnet said is in {log}");
            }
        }

        return true;
    }

    /// <summary>Runs dotnet from the repository's root, adding what it prints to the log. True when it exits with 0.</summary>
    private async Task<bool> Run(string log, params string[] arguments)
    {
        var start = new ProcessStartInfo("dotnet", arguments)
        {
            WorkingDirectory = root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };

        await File.AppendAllTextAsync(log, $"> dotnet {string.Join(' ', arguments)}{Environment.NewLine}");
        using var process = Process.Start(start) ?? throw new InvalidOperationException("dotnet didn't start.");
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        await File.AppendAllTextAsync(log, await output + await errors);
        return process.ExitCode == 0;
    }
}
