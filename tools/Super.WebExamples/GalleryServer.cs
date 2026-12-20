using System.Net;
using System.Net.Sockets;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;

namespace Super.WebExamples;

/// <summary>Serves the gallery's folder over HTTP on this machine, as a browser won't run the games from a file.</summary>
internal static class GalleryServer
{
    /// <summary>
    /// Starts serving the folder on the first free port from 8000, with <c>.wasm</c> sent as
    /// <c>application/wasm</c> and every other file the publish makes sent too. With an <paramref name="inbox"/>, it
    /// also takes the reports pages post when checked. Stop it by disposing it.
    /// </summary>
    public static async Task<(WebApplication App, string Url)> Start(string gallery, CheckInbox? inbox = null)
    {
        var url = $"http://localhost:{FreePort(8000)}/";
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        builder.WebHost.UseUrls(url);
        var app = builder.Build();

        var files = new PhysicalFileProvider(Path.GetFullPath(gallery));
        var types = new FileExtensionContentTypeProvider();
        types.Mappings[".wasm"] = "application/wasm";
        types.Mappings[".mjs"] = "text/javascript";
        app.Use((context, next) =>
        {
            // A new publish has to show on a reload, not the one the browser kept. A content object and a pack of them
            // are named by the hash of their bytes, so they never change, and a browser may keep them as long as it likes.
            string path = context.Request.Path.Value ?? "";
            context.Response.Headers.CacheControl = path.Contains("/content/objects/", StringComparison.Ordinal) || path.Contains("/content/packs/", StringComparison.Ordinal)
                ? "public, max-age=31536000, immutable"
                : "no-cache";
            return next(context);
        });
        if (inbox is not null)
        {
            app.Use(inbox.Take);
        }

        app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = files });
        app.UseStaticFiles(new StaticFileOptions
        {
            FileProvider = files,
            ContentTypeProvider = types,
            ServeUnknownFileTypes = true,
            DefaultContentType = "application/octet-stream",
        });

        await app.StartAsync();
        return (app, url);
    }

    private static int FreePort(int from)
    {
        for (int port = from; port < from + 100; port++)
        {
            try
            {
                using var listener = new TcpListener(IPAddress.Loopback, port);
                listener.Start();
                return port;
            }
            catch (SocketException)
            {
                // Taken; try the next one.
            }
        }

        throw new InvalidOperationException($"No free port between {from} and {from + 99}.");
    }
}
