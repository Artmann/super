using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace Super.WebExamples.Tests;

/// <summary>
/// Makes Anvil's page from Cove's, both laid out in a temp folder the way a browser publish and a build lay them out.
/// </summary>
public sealed class SharedPageTests : IDisposable
{
    private const string Boot = """
        export const config = /*json-start*/{
          "mainAssemblyName": "Cove.dll",
          "resources": {
            "hash": "sha256-old",
            "jsModuleNative": [{ "name": "dotnet.native.js" }],
            "wasmNative": [{ "name": "dotnet.native.wasm", "hash": "sha256-native" }],
            "coreAssembly": [{ "virtualPath": "System.Private.CoreLib.wasm", "name": "System.Private.CoreLib.wasm", "hash": "sha256-core" }],
            "assembly": [
              { "virtualPath": "Cove.wasm", "name": "Cove.wasm", "hash": "sha256-cove" },
              { "virtualPath": "Super.wasm", "name": "Super.wasm", "hash": "sha256-super" }
            ],
            "vfs": [{ "virtualPath": "content/shell", "name": "supportFiles/0_shell", "hash": "sha256-shell" }]
          }
        }/*json-end*/;
        """;

    private readonly TempFolder folder = new();
    private readonly string page;

    public SharedPageTests()
    {
        page = Path.Combine(folder.Path, "page");
        folder.Write("lead/.stamp", "");
        folder.Write("lead/index.html", "<p>game</p>");
        folder.Write("lead/Cove.runtimeconfig.json", """{ "mainAssembly": "Cove.dll", "heap": 64 }""");
        folder.Write("lead/_framework/dotnet.boot.js", Boot);
        folder.Write("lead/_framework/dotnet.native.wasm", "native");
        folder.Write("lead/_framework/Cove.wasm", "cove code");
        folder.Write("lead/_framework/Super.wasm", "engine");
        folder.Write("lead/_framework/supportFiles/0_shell", "shell");
        folder.Write("lead/content/objects/ab/abcd", "the lead's served object");
        folder.Write("served/objects/cd/cdef", "anvil's served object");
        folder.Write("published/anvil/iron", "iron");
        folder.Write("published/tongs/iron", "bent iron");
        folder.Write("built/shaders/web/glow.wgsl", "glow");
        folder.Write("built/Anvil.pdb", "not part of the page");
        folder.Write("linked/Anvil.dll", "anvil code");
    }

    public void Dispose() => folder.Dispose();

    [Fact]
    public void The_page_has_the_leads_runtime_and_the_examples_own_assembly_content_served_objects_and_shaders()
    {
        Compose();

        Assert.Equal(
            [
                "Anvil.runtimeconfig.json",
                "_framework/Anvil.dll",
                "_framework/Super.wasm",
                "_framework/dotnet.boot.js",
                "_framework/dotnet.native.wasm",
                "_framework/supportFiles/0_iron",
                "_framework/supportFiles/1_iron",
                "_framework/supportFiles/2_glow.wgsl",
                "content/objects/cd/cdef",
                "index.html",
            ],
            Files());
        Assert.Equal("anvil code", Read("_framework/Anvil.dll"));
        Assert.Equal("engine", Read("_framework/Super.wasm"));
        Assert.Equal("iron", Read("_framework/supportFiles/0_iron"));
        Assert.Equal("bent iron", Read("_framework/supportFiles/1_iron"));
        Assert.Equal("anvil's served object", Read("content/objects/cd/cdef"));
        Assert.Equal("""{ "mainAssembly": "Anvil.dll", "heap": 64 }""", Read("Anvil.runtimeconfig.json"));
    }

    [Fact]
    public void The_page_has_the_examples_bundles_and_not_the_leads()
    {
        folder.Write("lead/bundles/reef/content.manifest", "the lead's bundle");
        folder.Write("bundles/forge/content.manifest", "anvil's bundle");
        folder.Write("bundles/forge/objects/ef/ef01", "anvil's bundled object");

        Compose();

        Assert.Equal(["bundles/forge/content.manifest", "bundles/forge/objects/ef/ef01"], Files().Where(file => file.StartsWith("bundles/", StringComparison.Ordinal)));
        Assert.Equal("anvil's bundle", Read("bundles/forge/content.manifest"));
    }

    [Fact]
    public void The_boot_config_names_the_examples_assembly_and_files_with_their_hashes()
    {
        Compose();

        var text = Read("_framework/dotnet.boot.js");
        Assert.StartsWith("export const config = /*json-start*/{", text);
        Assert.EndsWith("}/*json-end*/;", text);
        var config = Config(text);
        var resources = config["resources"]!;
        Assert.Equal("Anvil.dll", (string?)config["mainAssemblyName"]);
        Assert.Equal(
            ["Super.wasm|Super.wasm|sha256-super", $"Anvil.dll|Anvil.dll|{Sha("anvil code")}"],
            Entries(resources["assembly"]!));
        Assert.Equal(
            [
                $"content/anvil/iron|supportFiles/0_iron|{Sha("iron")}",
                $"content/tongs/iron|supportFiles/1_iron|{Sha("bent iron")}",
                $"shaders/web/glow.wgsl|supportFiles/2_glow.wgsl|{Sha("glow")}",
            ],
            Entries(resources["vfs"]!));
        // What the lead's runtime is made of is left as it was.
        Assert.Equal(["System.Private.CoreLib.wasm|System.Private.CoreLib.wasm|sha256-core"], Entries(resources["coreAssembly"]!));
    }

    /// <summary>The browser keeps a page's files by this hash, so it has to change when anything in the page does.</summary>
    [Fact]
    public void The_boot_configs_own_hash_changes_with_the_examples_content_and_not_otherwise()
    {
        Compose();
        var first = (string?)Config(Read("_framework/dotnet.boot.js"))["resources"]!["hash"];
        Compose();
        var again = (string?)Config(Read("_framework/dotnet.boot.js"))["resources"]!["hash"];
        folder.Write("published/anvil/iron", "rust");
        Compose();
        var changed = (string?)Config(Read("_framework/dotnet.boot.js"))["resources"]!["hash"];

        Assert.NotEqual("sha256-old", first);
        Assert.Equal(first, again);
        Assert.NotEqual(first, changed);
    }

    [Fact]
    public void A_page_that_was_published_in_full_before_loses_what_was_its_own_then()
    {
        // As PageMirror left it: every file a second name for the one in the example's own build.
        folder.Write("own/Anvil.runtimeconfig.json", "own config");
        folder.Write("own/_framework/dotnet.boot.js", "own boot");
        folder.Write("own/_framework/Anvil.wasm", "own wasm");
        folder.Write("own/_framework/supportFiles/7_old", "old");
        PageMirror.Mirror(Path.Combine(folder.Path, "own"), page);

        Compose();

        Assert.DoesNotContain("_framework/Anvil.wasm", Files());
        Assert.DoesNotContain("_framework/supportFiles/7_old", Files());
        Assert.Contains("Anvil.dll", Read("_framework/dotnet.boot.js"));
        // The build's files weren't written through the page's names for them.
        Assert.Equal("own boot", File.ReadAllText(Path.Combine(folder.Path, "own", "_framework", "dotnet.boot.js")));
        Assert.Equal("own config", File.ReadAllText(Path.Combine(folder.Path, "own", "Anvil.runtimeconfig.json")));
    }

    [Fact]
    public void A_boot_config_without_its_markers_says_to_publish_each_example_in_full()
    {
        var boot = Path.GetFullPath(folder.Write("lead/_framework/dotnet.boot.js", "export const config = {};"));

        var problem = Assert.Throws<InvalidOperationException>(Compose);

        Assert.Equal(
            $"{boot} has no config between /*json-start*/ and /*json-end*/, so Anvil's page can't be made from Cove's. Publish with --own-trim, which publishes each example in full.",
            problem.Message);
    }

    [Fact]
    public void A_boot_config_without_the_leads_assembly_says_to_publish_each_example_in_full()
    {
        var boot = Path.GetFullPath(folder.Write("lead/_framework/dotnet.boot.js", Boot.Replace("Cove.wasm", "Other.wasm")));

        var problem = Assert.Throws<InvalidOperationException>(Compose);

        Assert.Equal(
            $"{boot} doesn't list Cove's assembly, so Anvil's page can't be made from Cove's. Publish with --own-trim, which publishes each example in full.",
            problem.Message);
    }

    private void Compose()
    {
        SharedPage.Compose(
            new SharedPage.Source(
                Path.Combine(folder.Path, "lead"),
                "Cove",
                "Anvil",
                Path.Combine(folder.Path, "published"),
                Path.Combine(folder.Path, "served"),
                Path.Combine(folder.Path, "bundles"),
                Path.Combine(folder.Path, "built", "shaders", "web"),
                Path.Combine(folder.Path, "linked", "Anvil.dll")),
            page);
    }

    private List<string> Files() =>
        [.. Directory.GetFiles(page, "*", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(page, file).Replace('\\', '/'))
            .Order(StringComparer.Ordinal)];

    private string Read(string relative) => File.ReadAllText(Path.Combine(page, relative));

    private static JsonNode Config(string boot)
    {
        var start = boot.IndexOf("/*json-start*/", StringComparison.Ordinal) + "/*json-start*/".Length;
        return JsonNode.Parse(boot[start..boot.IndexOf("/*json-end*/", StringComparison.Ordinal)])!;
    }

    private static IEnumerable<string> Entries(JsonNode list) =>
        list.AsArray().Select(entry => $"{entry!["virtualPath"]}|{entry["name"]}|{entry["hash"]}");

    private static string Sha(string text) => "sha256-" + Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
}
