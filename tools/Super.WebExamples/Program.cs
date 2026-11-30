using System.Diagnostics;
using Microsoft.Extensions.Hosting;
using Super.WebExamples;

WebExamplesOptions options;
try
{
    options = WebExamplesOptions.Parse(args);
}
catch (ArgumentException e)
{
    Console.Error.WriteLine(e.Message);
    return 1;
}

if (options.Help)
{
    Console.WriteLine(WebExamplesOptions.Usage);
    return 0;
}

var root = RepositoryRoot(Directory.GetCurrentDirectory()) ?? RepositoryRoot(AppContext.BaseDirectory);
if (root is null)
{
    Console.Error.WriteLine("Run this from inside the Super repository: no folder above here holds Super.slnx.");
    return 1;
}

var gallery = Path.Combine(root, "publish", "examples");
var examples = ExampleList.Find(root);
var failed = new List<string>();
if (options.Publish)
{
    var unknown = options.Only.Where(name => examples.All(example => example.Name != name)).ToList();
    if (unknown.Count > 0)
    {
        Console.Error.WriteLine($"No example called {string.Join(", ", unknown)}. They are: {string.Join(", ", examples.Select(e => e.Name))}.");
        return 1;
    }

    var chosen = options.Only.Count == 0 ? examples : examples.Where(example => options.Only.Contains(example.Name)).ToList();
    var publisher = new Publisher(root, gallery, options);
    for (int i = 0; i < chosen.Count; i++)
    {
        var timer = Stopwatch.StartNew();
        Console.WriteLine($"[{i + 1}/{chosen.Count}] {chosen[i].Name}");
        if (!await publisher.Publish(chosen[i]))
        {
            failed.Add(chosen[i].Name);
        }

        Console.WriteLine($"  {timer.Elapsed.TotalSeconds:0} s");
    }
}

var listed = Gallery.Write(gallery, examples);
Console.WriteLine($"The gallery lists {listed.Count} examples: {Path.Combine(gallery, "index.html")}");
if (failed.Count > 0)
{
    Console.WriteLine($"These didn't publish: {string.Join(", ", failed)}. Their logs are in {Path.Combine(gallery, "logs")}");
}

if (options.Serve)
{
    var (app, url) = await GalleryServer.Start(gallery);
    Console.WriteLine($"Serving the gallery at {url}. Press Ctrl+C to stop.");
    Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
    await app.WaitForShutdownAsync();
}

return failed.Count == 0 ? 0 : 1;

static string? RepositoryRoot(string from)
{
    for (var folder = new DirectoryInfo(from); folder is not null; folder = folder.Parent)
    {
        if (File.Exists(Path.Combine(folder.FullName, "Super.slnx")))
        {
            return folder.FullName;
        }
    }

    return null;
}
