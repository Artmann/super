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
Func<Task>? takePictures = null;
var unknown = options.Only.Where(name => examples.All(example => example.Name != name)).ToList();
if (unknown.Count > 0)
{
    Console.Error.WriteLine($"No example called {string.Join(", ", unknown)}. They are: {string.Join(", ", examples.Select(e => e.Name))}.");
    return 1;
}

var chosen = options.Only.Count == 0 ? examples : examples.Where(example => options.Only.Contains(example.Name)).ToList();
var toCheck = chosen.Where(example => File.Exists(Path.Combine(gallery, example.Name, "index.html"))).ToList();
if (options.Publish)
{
    var publisher = new Publisher(root, gallery, options);
    var timer = Stopwatch.StartNew();
    Console.WriteLine($"Publishing {chosen.Count} examples for the browser");
    var published = await publisher.Publish(chosen);
    failed.AddRange(chosen.Except(published).Select(example => example.Name));
    toCheck = [.. published];
    Console.WriteLine($"Published {published.Count} in {timer.Elapsed.TotalSeconds:0} s");

    if (options.Pictures && published.Count > 0)
    {
        takePictures = async () =>
        {
            var pictureTimer = Stopwatch.StartNew();
            if (await publisher.TakePictures(published))
            {
                Gallery.Write(gallery, examples);
                var reload = options.Serve ? "; reload the gallery to see them" : "";
                Console.WriteLine($"Pictures done in {pictureTimer.Elapsed.TotalSeconds:0} s{reload}");
            }
        };
    }
}

var listed = Gallery.Write(gallery, examples);
Console.WriteLine($"The gallery lists {listed.Count} examples: {Path.Combine(gallery, "index.html")}");
if (failed.Count > 0)
{
    Console.WriteLine($"These didn't publish: {string.Join(", ", failed)}. Their logs are in {Path.Combine(gallery, "logs")}");
}

if (options.Check)
{
    // Checked before the pictures are taken, as those run games on the GPU too and would slow the frames down.
    var inbox = new CheckInbox();
    var (checking, checkUrl) = await GalleryServer.Start(gallery, inbox);
    var results = await new Checker(gallery, checkUrl, inbox).Check(toCheck);
    failed.AddRange(results.Where(result => !result.Passed).Select(result => result.Name));
    await checking.StopAsync();
    await checking.DisposeAsync();
}

if (options.Serve)
{
    var (app, url) = await GalleryServer.Start(gallery);
    Console.WriteLine($"Serving the gallery at {url}. Press Ctrl+C to stop.");
    Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
    // The games can be played while the cards' pictures are taken, which takes a minute or more after an engine
    // change. A card keeps its old picture until the new one is done; a reload shows the new ones.
    if (takePictures is not null)
    {
        await takePictures();
    }

    await app.WaitForShutdownAsync();
}
else if (takePictures is not null)
{
    await takePictures();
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
