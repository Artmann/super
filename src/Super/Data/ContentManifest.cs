using System.Diagnostics.CodeAnalysis;
using System.Text.Json;

namespace Super;

/// <summary>What kind of content a cooked asset holds.</summary>
public enum ContentKind
{
    Data,
    Texture,
    Sound,
    Model,
}

/// <summary>One cooked asset: what it is, the SHA-256 of its bytes in lowercase hex, and how many bytes.</summary>
public sealed record ManifestEntry(ContentKind Kind, string Hash, long Size);

/// <summary>
/// The index of cooked content: every asset name and the object holding its bytes. Names are compared ordinally.
/// <see cref="Serialize"/> is deterministic, so the same assets always give the same bytes.
/// </summary>
public sealed class ContentManifest
{
    public const string FileName = "content.manifest";

    public static ContentManifest Empty { get; } = new("", new Dictionary<string, ManifestEntry>());

    public ContentManifest(string target, IReadOnlyDictionary<string, ManifestEntry> assets, IEnumerable<string>? objects = null, string formats = "")
    {
        Target = target;
        Assets = new Dictionary<string, ManifestEntry>(assets, StringComparer.Ordinal);
        Objects = new SortedSet<string>(objects ?? [], StringComparer.Ordinal);
        Formats = formats;
    }

    public string Target { get; }

    /// <summary>
    /// The versions of the formats the content was cooked in, such as <see cref="ContentFormats.Current"/>, or empty for content
    /// cooked before manifests said. Mounting refuses content whose formats aren't the game's own.
    /// </summary>
    public string Formats { get; }

    public IReadOnlyDictionary<string, ManifestEntry> Assets { get; }

    /// <summary>
    /// Objects that have no name of their own but that assets point to by hash, such as the textures
    /// models share. Listed so they're kept with the assets, in ordinal order.
    /// </summary>
    public IReadOnlySet<string> Objects { get; }

    /// <summary>Every object the manifest keeps: the assets' and <see cref="Objects"/>.</summary>
    public IEnumerable<string> AllObjects => Assets.Values.Select(entry => entry.Hash).Concat(Objects);

    /// <summary>Whether text is a hash as the manifest writes them: 64 lowercase hex digits. Anything else can't name an object file.</summary>
    public static bool IsHash(string text) => text.Length == 64 && text.All(c => char.IsAsciiDigit(c) || c is >= 'a' and <= 'f');

    /// <summary>Where an object lives under the content folder.</summary>
    public static string ObjectPath(string hash)
    {
        return $"objects/{hash[..2]}/{hash}";
    }

    /// <summary>Reads a manifest. <paramref name="where"/> names the file in the error when it can't be read.</summary>
    /// <exception cref="ContentException">The JSON is bad or isn't a version 1 manifest.</exception>
    public static ContentManifest Parse(byte[] json, string where)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            string target = ReadTarget(root, where);
            if (!root.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Object)
            {
                throw Fail(where, "the manifest needs an \"assets\" object.");
            }

            var entries = new Dictionary<string, ManifestEntry>(StringComparer.Ordinal);
            foreach (var asset in assets.EnumerateObject())
            {
                entries[asset.Name] = ReadEntry(asset, where);
            }

            return new ContentManifest(target, entries, ReadObjects(root, where), ReadFormats(root, where));
        }
        catch (JsonException exception)
        {
            throw Fail(where, exception.Message);
        }
    }

    /// <summary>Checks the manifest is a version 1 object and returns its target.</summary>
    private static string ReadTarget(JsonElement root, string where)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw Fail(where, "the manifest must be a JSON object.");
        }

        if (!root.TryGetProperty("version", out var version) || version.ValueKind != JsonValueKind.Number
            || !version.TryGetInt32(out int number) || number != 1)
        {
            throw Fail(where, "the manifest version must be 1.");
        }

        if (!root.TryGetProperty("target", out var target) || target.ValueKind != JsonValueKind.String)
        {
            throw Fail(where, "the manifest needs a \"target\" string.");
        }

        return target.GetString()!;
    }

    private static ManifestEntry ReadEntry(JsonProperty asset, string where)
    {
        if (asset.Value.ValueKind != JsonValueKind.Object
            || !TryGetString(asset.Value, "kind", out string? kind)
            || !TryGetString(asset.Value, "hash", out string? hash) || hash.Length < 2
            || !asset.Value.TryGetProperty("size", out var size) || size.ValueKind != JsonValueKind.Number || !size.TryGetInt64(out long bytes))
        {
            throw Fail(where, $"the asset \"{asset.Name}\" needs a kind, a hash and a size.");
        }

        if (!TryParseKind(kind, out var parsed))
        {
            throw Fail(where, $"the asset \"{asset.Name}\" has the unknown kind \"{kind}\".");
        }

        return new ManifestEntry(parsed, hash, bytes);
    }

    private static bool TryGetString(JsonElement element, string name, [NotNullWhen(true)] out string? text)
    {
        text = element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        return text is not null;
    }

    private static string ReadFormats(JsonElement root, string where)
    {
        if (!root.TryGetProperty("formats", out var formats))
        {
            return "";
        }

        if (formats.ValueKind != JsonValueKind.String)
        {
            throw Fail(where, "\"formats\" must be a string.");
        }

        return formats.GetString()!;
    }

    private static List<string> ReadObjects(JsonElement root, string where)
    {
        var objects = new List<string>();
        if (!root.TryGetProperty("objects", out var listed))
        {
            return objects;
        }

        if (listed.ValueKind != JsonValueKind.Array)
        {
            throw Fail(where, "\"objects\" must be a list of hashes.");
        }

        foreach (var item in listed.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String || !IsHash(item.GetString()!))
            {
                throw Fail(where, $"\"objects\" must hold only hashes, and {item.GetRawText()} isn't one.");
            }

            objects.Add(item.GetString()!);
        }

        return objects;
    }

    /// <summary>Writes the manifest as JSON with names sorted ordinally, <c>\n</c> newlines and no byte order mark.</summary>
    public byte[] Serialize()
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true, NewLine = "\n" }))
        {
            writer.WriteStartObject();
            writer.WriteNumber("version", 1);
            writer.WriteString("target", Target);
            if (Formats.Length > 0)
            {
                writer.WriteString("formats", Formats);
            }

            WriteAssets(writer);

            // Left out when empty, so content without shared objects writes what it always did.
            if (Objects.Count > 0)
            {
                writer.WriteStartArray("objects");
                foreach (string hash in Objects)
                {
                    writer.WriteStringValue(hash);
                }

                writer.WriteEndArray();
            }

            writer.WriteEndObject();
        }

        return stream.ToArray();
    }

    private void WriteAssets(Utf8JsonWriter writer)
    {
        writer.WriteStartObject("assets");
        foreach (var (name, entry) in Assets.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            writer.WriteStartObject(name);
            writer.WriteString("kind", KindName(entry.Kind));
            writer.WriteString("hash", entry.Hash);
            writer.WriteNumber("size", entry.Size);
            writer.WriteEndObject();
        }

        writer.WriteEndObject();
    }

    private static ContentException Fail(string where, string message)
    {
        return new ContentException([$"{where}: {message}"]);
    }

    private static string KindName(ContentKind kind)
    {
        string name = kind.ToString();
        return char.ToLowerInvariant(name[0]) + name[1..];
    }

    private static bool TryParseKind(string name, out ContentKind kind)
    {
        foreach (var candidate in Enum.GetValues<ContentKind>())
        {
            if (KindName(candidate) == name)
            {
                kind = candidate;
                return true;
            }
        }

        kind = default;
        return false;
    }
}
