using System.Diagnostics;
using System.Text.RegularExpressions;
using StbImageSharp;
using Xunit.Abstractions;

namespace Rendition.Gpu.Tests;

/// <summary>
/// Whole examples drawn on Direct3D 12 and on Vulkan look the same. Each backend draws in its own child process: the
/// Direct3D 12 debug layer, once turned on, is the process's, and a game run like a player runs it is the thing to test.
/// It draws nothing in this process, so it needs no shared renderer and runs beside the lanes that have one.
/// </summary>
[Trait("Needs", "GPU")]
[Trait("Speed", "Slow")]
[Trait("Needs", "Vulkan")]
public sealed partial class BackendPictureGpuTests(ITestOutputHelper output)
{
    // Measured on an NVIDIA GeForce RTX 4060 Ti at 640x360, seed 1, 120 ticks, without ray tracing on either backend:
    // Shapes 0.007, Forest 0.008, Reef 0.36 without its panel, Showroom 0.93 and Bricks 1.05, whose brick edges, fine
    // detail at a slant, sample a little differently. With the probe wait capped at ProbeFrames they are 0.006, 0.007,
    // 0.36, 0.14 and 1.04. Forest was 11 before textures written by compute rested as
    // Vulkan's do, as a pass that reads the wrong thing changes a whole region of the picture.
    private const double MostDifference = 2.0;

    // How long each shot waits for the light probes. Both backends draw the nearest probes first, so they match as
    // closely here as after the full wait of 2,048 frames, which made the ten shots take 260 s instead of 70 s.
    private const int ProbeFrames = 128;

    [WindowsFact]
    public Task Shapes_on_direct3d_12_looks_like_vulkan() => Compare("Shapes");

    [WindowsFact]
    public Task Bricks_on_direct3d_12_looks_like_vulkan() => Compare("Bricks");

    [WindowsFact]
    public Task Showroom_on_direct3d_12_looks_like_vulkan() => Compare("Showroom");

    [WindowsFact]
    public Task Forest_on_direct3d_12_looks_like_vulkan() => Compare("Forest");

    // A compute shader writes the whole board each frame, so without it the board is black.
    [WindowsFact]
    public Task ComputeGrid_on_direct3d_12_looks_like_vulkan() => Compare("ComputeGrid");

    // The smile is all morph targets, so without them the face is at rest, which differs by 0.83.
    [WindowsFact]
    public Task Faces_on_direct3d_12_looks_like_vulkan() => Compare("Faces", script: "smile", most: 0.4);

    // Reef's panel in the top left shows the frame rate, the frame time and the bytes allocated a frame, which differ
    // between any two runs, and widen the panel when a number has more digits, so the corner is left out.
    [WindowsFact]
    public Task Reef_on_direct3d_12_looks_like_vulkan() => Compare("Reef", corner: (320, 180));

    private async Task Compare(string example, (int Width, int Height) corner = default, string? script = null, double most = MostDifference)
    {
        string root = RepositoryRoot();
        string folder = Path.Combine(root, "captures", "backends");
        Directory.CreateDirectory(folder);
        string project = Path.Combine(root, "examples", example);

        string direct3D = Path.Combine(folder, $"{example}-d3d12.png");
        string vulkan = Path.Combine(folder, $"{example}-vulkan.png");
        // Built once, before both shots are taken at the same time.
        await Run(["build", project, "-c", "Release"]);
        await Task.WhenAll(Shoot(project, "d3d12", direct3D, script), Shoot(project, "vulkan", vulkan, script));

        var (width, height) = corner;
        double difference = BackendPicture.Difference(
            BackendPicture.Image.Load(direct3D).WithoutCorner(width, height), BackendPicture.Image.Load(vulkan).WithoutCorner(width, height));
        output.WriteLine($"{example}: {difference:F3}");
        Assert.True(difference < most, $"{example} on Direct3D 12 differs from Vulkan by {difference:F3}, more than {most}.");
    }

    /// <summary>
    /// Shoots the example on one backend, with its validation on, and checks it reported no message. Ray tracing is off
    /// on both, as Direct3D 12 can't trace yet.
    /// </summary>
    private async Task Shoot(string project, string gpu, string shot, string? script)
    {
        string[] arguments =
        [
            "run", "--project", project, "-c", "Release", "--no-build", "--",
            "--gpu", gpu, "--no-trace", "--seed", "1", "--ticks", "120", "--size", "640x360", "--probe-frames", $"{ProbeFrames}",
            "--screenshot", shot, .. script is null ? Array.Empty<string>() : ["--script", script],
        ];
        string said = await Run(arguments);
        Match counted = ValidationLine().Match(said);
        Assert.True(counted.Success, $"The {gpu} run didn't say how many validation messages it had:\n{said}");
        Assert.True(counted.Groups[1].Value == "0", $"The {gpu} run had {counted.Groups[1].Value} validation messages:\n{said}");
    }

    private async Task<string> Run(string[] arguments)
    {
        var start = new ProcessStartInfo("dotnet", arguments)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = RepositoryRoot(),
        };
        // MSBuild nodes started by the build would hold the output open for the minutes they wait to be reused.
        start.Environment["MSBUILDDISABLENODEREUSE"] = "1";
        using var process = Process.Start(start)!;
        // Both read at once, so neither pipe fills and stalls the game.
        var printed = process.StandardOutput.ReadToEndAsync();
        var complained = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        string said = await printed + await complained;
        output.WriteLine($"dotnet {string.Join(' ', arguments)}");
        Assert.True(process.ExitCode == 0, $"dotnet {string.Join(' ', arguments)} exited with {process.ExitCode}:\n{said}");
        return said;
    }

    // The folder that holds Super.slnx, above the test's own.
    private static string RepositoryRoot()
    {
        string folder = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(folder, "Super.slnx")))
        {
            folder = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(folder))
                ?? throw new DirectoryNotFoundException("No folder above the tests holds Super.slnx.");
        }

        return folder;
    }

    [GeneratedRegex(@"\.png: (\d+) validation messages")]
    private static partial Regex ValidationLine();
}

/// <summary>How far apart two pictures are.</summary>
public static class BackendPicture
{
    /// <summary>A picture's pixels, four bytes each, red, green, blue and alpha, row after row.</summary>
    public sealed record Image(int Width, int Height, byte[] Rgba)
    {
        public static Image Load(string file)
        {
            var loaded = ImageResult.FromMemory(File.ReadAllBytes(file), ColorComponents.RedGreenBlueAlpha);
            return new Image(loaded.Width, loaded.Height, loaded.Data);
        }

        /// <summary>A copy with the top left <paramref name="width"/> by <paramref name="height"/> pixels black.</summary>
        public Image WithoutCorner(int width, int height)
        {
            byte[] rgba = (byte[])Rgba.Clone();
            for (int y = 0; y < Math.Min(height, Height); y++)
            {
                Array.Clear(rgba, y * Width * 4, Math.Min(width, Width) * 4);
            }

            return this with { Rgba = rgba };
        }
    }

    /// <summary>
    /// The mean of how far apart each pixel's red, green and blue are, from 0 for the same picture to 255 for black
    /// against white. Alpha is left out, as a shot's is always opaque.
    /// </summary>
    public static double Difference(Image a, Image b)
    {
        if (a.Width != b.Width || a.Height != b.Height)
        {
            throw new ArgumentException($"The pictures are {a.Width}x{a.Height} and {b.Width}x{b.Height}, not the same size.");
        }

        long total = 0;
        for (int pixel = 0; pixel < a.Rgba.Length; pixel += 4)
        {
            for (int channel = 0; channel < 3; channel++)
            {
                total += Math.Abs(a.Rgba[pixel + channel] - b.Rgba[pixel + channel]);
            }
        }

        return total / (a.Width * a.Height * 3.0);
    }
}
