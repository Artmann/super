using System.Reflection.PortableExecutable;

namespace Super.Build.Tests;

/// <summary>
/// dotnet publish -r win-arm64 makes a game that runs natively on Windows on ARM: every native library in the folder
/// is an ARM64 image, the ones the game needs are there, and AMD's FidelityFX library, which is built for x64 alone,
/// isn't. Skylark has physics and no content to cook, so it brings Jolt, GLFW and OpenAL Soft, and publishes quickly.
/// </summary>
[Collection(PublishExamplesCollection.Name)]
[Trait("Speed", "Slow")]
public sealed class Arm64PublishTests(Arm64Skylark skylark)
{
    [WindowsFact]
    public void A_win_arm64_publish_has_only_arm64_natives()
    {
        var natives = skylark.Images.Where(image => !image.Managed).ToList();
        var wrong = natives.Where(image => image.Machine != Machine.Arm64).Select(image => $"{image.Path} is {image.Machine}").ToList();

        Assert.True(wrong.Count == 0, $"Not ARM64:{Environment.NewLine}{string.Join(Environment.NewLine, wrong)}");
    }

    [WindowsFact]
    public void A_win_arm64_publish_has_the_natives_the_game_needs()
    {
        var natives = skylark.Images.Where(image => !image.Managed).Select(image => image.Path).ToList();

        Assert.Contains("Skylark.exe", natives);
        Assert.Contains("glfw3.dll", natives);
        Assert.Contains("soft_oal.dll", natives);
        Assert.Contains("joltc.dll", natives);
    }

    [WindowsFact]
    public void A_win_arm64_publish_leaves_out_the_x64_upscaler()
    {
        Assert.True(File.Exists(Path.Combine(skylark.Folder, "Skylark.dll")));
        Assert.False(File.Exists(Path.Combine(skylark.Folder, "amd_fidelityfx_vk.dll")), "The x64 FidelityFX library was published for ARM.");
    }

    [WindowsFact]
    public void A_win_arm64_publish_compiles_the_engine_ahead_of_time_for_arm64()
    {
        var engine = skylark.Images.Single(image => image.Path == "Super.dll");

        // ReadyToRun code for Windows keeps the machine it was compiled for in the managed image's header.
        Assert.True(engine.Managed);
        Assert.Equal(Machine.Arm64, engine.Machine);
    }
}

/// <summary>Skylark published once for win-arm64 in a temp folder, and every .dll and .exe in it.</summary>
public sealed class Arm64Skylark : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("super-arm64-");

    public Arm64Skylark()
    {
        Folder = Path.Combine(root.FullName, "publish");
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var project = Path.Combine(ProjectGraphTests.RepositoryRoot(), "examples", "Skylark", "Skylark.csproj");
        // On a busy CI machine the restore has failed on its worker nodes without logging an error, and the nodes outlived
        // dotnet and held its output open, so it builds on one node. It also writes a detailed log, which says more.
        var log = Path.Combine(root.FullName, "publish.log");
        var (exitCode, printed) = CookSkipTests.Dotnet(root.FullName, "publish", project, "-c", "Release", "-r", "win-arm64", "-o", Folder, "-nologo", "-v:n", "-m:1", $"-flp:verbosity=detailed;logfile={log}");
        if (exitCode != 0)
        {
            throw new InvalidOperationException($"Publishing Skylark for win-arm64 failed:{Environment.NewLine}{printed}{Environment.NewLine}Its log said:{Environment.NewLine}{Telling(log)}");
        }

        Images = Read(Folder);
    }

    public string Folder { get; }

    /// <summary>Each image's path in the folder, with forward slashes, the machine its PE header names, and whether it has a CLR header.</summary>
    public IReadOnlyList<(string Path, Machine Machine, bool Managed)> Images { get; } = [];

    public void Dispose()
    {
        root.Delete(recursive: true);
    }

    /// <summary>The log's lines that tell why a build failed, and its last lines, since the reason can be anywhere in it.</summary>
    private static string Telling(string log)
    {
        if (!File.Exists(log))
        {
            return "(There is no log.)";
        }

        var lines = File.ReadAllLines(log);
        string[] words = ["error", "fail", "cancel", "exception", "warning"];
        var telling = lines.Where(line => words.Any(word => line.Contains(word, StringComparison.OrdinalIgnoreCase))).Take(100);
        return string.Join(Environment.NewLine, [.. telling, "...", .. lines.TakeLast(60)]);
    }

    private static List<(string Path, Machine Machine, bool Managed)> Read(string folder)
    {
        var images = new List<(string, Machine, bool)>();
        foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
        {
            var extension = Path.GetExtension(file);
            if (extension != ".dll" && extension != ".exe")
            {
                continue;
            }

            using var stream = File.OpenRead(file);
            using var reader = new PEReader(stream);
            var headers = reader.PEHeaders;
            images.Add((Path.GetRelativePath(folder, file).Replace('\\', '/'), headers.CoffHeader.Machine, headers.CorHeader is not null));
        }

        return images;
    }
}

/// <summary>Publishing an example builds the engine in the repository, so it runs alone, and Skylark is published once.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class PublishExamplesCollection : ICollectionFixture<Arm64Skylark>
{
    public const string Name = "Publishing the examples";
}

/// <summary>A fact that runs only on Windows, where builds make the Direct3D 12 shaders.</summary>
internal sealed class WindowsFactAttribute : FactAttribute
{
    public WindowsFactAttribute()
    {
        if (!OperatingSystem.IsWindows())
        {
            Skip = "Checked on Windows, where builds make the Direct3D 12 shaders.";
        }
    }
}
