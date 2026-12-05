using System.Security.Cryptography;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Super.WebExamples;

/// <summary>
/// Makes an example's page from the page of another, its lead, that was published in full. Two examples that use the
/// same assemblies get the same runtime, framework and engine, byte for byte, so only the lead is published the long
/// way, and each of the others takes the lead's files and swaps in what is its own: its assembly, its cooked content
/// and shaders, and the list of them the runtime reads when it starts.
/// </summary>
internal static class SharedPage
{
    private const string JsonStart = "/*json-start*/";
    private const string JsonEnd = "/*json-end*/";

    private static readonly JsonSerializerOptions Indented = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>What a page is made from.</summary>
    /// <param name="LeadBundle">The lead's page, as the runtime made it.</param>
    /// <param name="Lead">The lead's name.</param>
    /// <param name="Name">The name of the example the page is for.</param>
    /// <param name="Content">The example's content that goes in the page: the manifest, the data, the sounds and its page content.</param>
    /// <param name="Served">The example's other objects, which are files beside the page that the game fetches.</param>
    /// <param name="Bundles">The bundles the example mounts, each in a folder of its name, which go beside the page in <c>bundles</c>.</param>
    /// <param name="Shaders">The example's web shaders.</param>
    /// <param name="Assembly">The example's assembly, trimmed.</param>
    internal sealed record Source(string LeadBundle, string Lead, string Name, string Content, string Served, string Bundles, string Shaders, string Assembly);

    /// <summary>
    /// Makes <paramref name="to"/> the example's page. Files are linked the way <see cref="PageMirror"/> links them, so
    /// a page that is already right is left alone. Throws <see cref="InvalidOperationException"/> when the lead's
    /// page isn't laid out the way this expects, which a new version of the runtime could change.
    /// </summary>
    internal static void Compose(Source source, string to)
    {
        var bootPath = Path.Combine("_framework", "dotnet.boot.js");
        var configPath = source.Name + ".runtimeconfig.json";
        var leadConfig = Path.Combine(source.LeadBundle, source.Lead + ".runtimeconfig.json");

        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(source.LeadBundle, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(source.LeadBundle, file);
            if (!IsTheLeadsOwn(relative, source.Lead))
            {
                files[relative] = file;
            }
        }

        var assembly = source.Name + ".dll";
        files[Path.Combine("_framework", assembly)] = source.Assembly;
        var support = SupportFiles(source);
        foreach (var file in support)
        {
            files[Path.Combine("_framework", file.Name.Replace('/', Path.DirectorySeparatorChar))] = file.Path;
        }

        AddServed(files, "content", source.Served);
        AddServed(files, "bundles", source.Bundles);
        var boot = BootConfig(Path.Combine(source.LeadBundle, bootPath), source, support);
        PageMirror.Place(files, to, [bootPath, configPath]);
        Write(Path.Combine(to, bootPath), boot);
        if (File.Exists(leadConfig))
        {
            Write(Path.Combine(to, configPath),
                File.ReadAllText(leadConfig).Replace($"\"{source.Lead}.dll\"", $"\"{assembly}\"", StringComparison.Ordinal));
        }
        else
        {
            File.Delete(Path.Combine(to, configPath));
        }
    }

    /// <summary>
    /// The lead's boot config with the example's own main assembly and files. The assembly goes in as it is, a
    /// <c>.dll</c>, where the lead's is wrapped as <c>.wasm</c>; the runtime loads either.
    /// </summary>
    private static string BootConfig(string leadBoot, Source source, IReadOnlyList<SupportFile> support)
    {
        var text = File.ReadAllText(leadBoot);
        var start = text.IndexOf(JsonStart, StringComparison.Ordinal);
        var end = text.IndexOf(JsonEnd, StringComparison.Ordinal);
        if (start < 0 || end < start)
        {
            throw new InvalidOperationException($"{leadBoot} has no config between {JsonStart} and {JsonEnd}, so {source.Name}'s page can't be made from {source.Lead}'s. Publish with --own-trim, which publishes each example in full.");
        }

        start += JsonStart.Length;
        var config = JsonNode.Parse(text[start..end])!.AsObject();
        var resources = config["resources"]?.AsObject();
        var assemblies = resources?["assembly"]?.AsArray();
        var leads = assemblies?.FirstOrDefault(entry => (string?)entry?["name"] is { } name
            && (name == source.Lead + ".wasm" || name == source.Lead + ".dll"));
        if (resources is null || assemblies is null || leads is null)
        {
            throw new InvalidOperationException($"{leadBoot} doesn't list {source.Lead}'s assembly, so {source.Name}'s page can't be made from {source.Lead}'s. Publish with --own-trim, which publishes each example in full.");
        }

        var assembly = source.Name + ".dll";
        config["mainAssemblyName"] = assembly;
        assemblies.Remove(leads);
        assemblies.Add(new JsonObject { ["virtualPath"] = assembly, ["name"] = assembly, ["hash"] = Hash(source.Assembly) });
        var hashes = support.AsParallel().AsOrdered().Select(file => Hash(file.Path)).ToList();
        resources["vfs"] = new JsonArray([.. support.Select((file, i) =>
            new JsonObject { ["virtualPath"] = file.VirtualPath, ["name"] = file.Name, ["hash"] = hashes[i] })]);
        resources["hash"] = Hash(System.Text.Encoding.UTF8.GetBytes(
            string.Join('\n', Hashes(resources).Order(StringComparer.Ordinal))));
        return text[..start] + config.ToJsonString(Indented) + text[end..];
    }

    /// <summary>
    /// The example's published content and web shaders, each with the path the game reads it at and the name it has in
    /// the page, numbered as the runtime numbers them so two files of the same name in different folders stay apart.
    /// </summary>
    private static List<SupportFile> SupportFiles(Source source)
    {
        var support = new List<SupportFile>();
        foreach (var (folder, from) in new[] { ("content", source.Content), ("shaders/web", source.Shaders) })
        {
            if (!Directory.Exists(from))
            {
                continue;
            }

            foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
            {
                var virtualPath = Path.Combine(folder, Path.GetRelativePath(from, file)).Replace('\\', '/');
                support.Add(new SupportFile(virtualPath, $"supportFiles/{support.Count}_{Path.GetFileName(file)}", file));
            }
        }

        return support;
    }

    /// <summary>Puts the files the game fetches, from <paramref name="served"/>, in <paramref name="folder"/> beside the page.</summary>
    private static void AddServed(Dictionary<string, string> files, string folder, string served)
    {
        if (!Directory.Exists(served))
        {
            return;
        }

        foreach (var file in Directory.EnumerateFiles(served, "*", SearchOption.AllDirectories))
        {
            files[Path.Combine(folder, Path.GetRelativePath(served, file))] = file;
        }
    }

    /// <summary>
    /// Whether a file of the lead's page is the lead's alone: its assembly, its content in the page and served beside it, its bundles,
    /// and what lists them.
    /// </summary>
    private static bool IsTheLeadsOwn(string relative, string lead)
    {
        var framework = "_framework" + Path.DirectorySeparatorChar;
        return relative == ".stamp"
            || relative.StartsWith("content" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            || relative.StartsWith("bundles" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            || relative == lead + ".runtimeconfig.json"
            || relative == framework + "dotnet.boot.js"
            || relative == framework + lead + ".wasm"
            || relative == framework + lead + ".dll"
            || relative.StartsWith(framework + "supportFiles" + Path.DirectorySeparatorChar, StringComparison.Ordinal);
    }

    /// <summary>Every hash in the boot config's resources, which together say whether anything in the page changed.</summary>
    private static IEnumerable<string> Hashes(JsonNode? node) => node switch
    {
        JsonObject o => o.SelectMany(pair => pair.Key == "hash" && pair.Value is JsonValue ? [(string)pair.Value!] : Hashes(pair.Value)),
        JsonArray a => a.SelectMany(Hashes),
        _ => [],
    };

    private static string Hash(string file)
    {
        using var stream = File.OpenRead(file);
        return "sha256-" + Convert.ToBase64String(SHA256.HashData(stream));
    }

    private static string Hash(byte[] bytes) => "sha256-" + Convert.ToBase64String(SHA256.HashData(bytes));

    /// <summary>
    /// Writes a file of the page's own. The file there may be a second name for one in a build, from when the example
    /// was published in full, so it is deleted rather than written into.
    /// </summary>
    private static void Write(string file, string text)
    {
        if (File.Exists(file) && File.ReadAllText(file) == text)
        {
            return;
        }

        File.Delete(file);
        File.WriteAllText(file, text);
    }

    private sealed record SupportFile(string VirtualPath, string Name, string Path);
}
