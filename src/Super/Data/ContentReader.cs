using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace Super;

/// <summary>A file that passed its checks, waiting to become a record.</summary>
internal sealed record CheckedFile(string Path, ReadOnlyMemory<byte> Bytes, string Id)
{
    public ReadOnlySpan<byte> Json => Bytes.Span;
}

/// <summary>
/// Reads JSON content: the catalogs, all or nothing, the references between them, and their schemas, and reads them
/// again when the files change. It belongs to one <see cref="Content"/>, so nothing is shared between games.
/// </summary>
internal sealed class ContentReader
{
    private readonly IContentFiles _files;
    private readonly ContentItems _store;
    private readonly Dictionary<(Type Type, string Folder), ICatalog> _catalogs = [];
    private readonly List<ContentReference> _waiting = [];

    /// <param name="source">The cooked folder and its development settings when the game runs from source; see <see cref="ContentLive"/>.</param>
    [UnconditionalSuppressMessage("Trimming", "IL2026",
        Justification = "Catalogs are the game's own record types, read by reflection. Super.targets roots the game's assembly for the web, so the trimmer keeps them.")]
    public ContentReader(Content content, ContentItems store, Func<(string Folder, DevSettings Dev)?> source)
    {
        _files = store.Files;
        _store = store;
        Live = new ContentLive(source, WriteSchemas);
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
            RespectNullableAnnotations = true,
            RespectRequiredConstructorParameters = true,
            TypeInfoResolver = new DefaultJsonTypeInfoResolver(),
        };
        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false));
        options.Converters.Add(new ModelRefConverter(content));
        options.Converters.Add(new RigConverter(content));
        options.Converters.Add(new RefConverterFactory());
        options.Converters.Add(new Vector3Converter());
        options.MakeReadOnly();
        Options = options;
    }

    public JsonSerializerOptions Options { get; }

    /// <summary>Watches the files of a game run from source, and says when they changed.</summary>
    public ContentLive Live { get; }

    /// <summary>How many times the files have been read again by <see cref="Reload"/>, so what was read from them before can be forgotten.</summary>
    public int Reloads { get; private set; }

    /// <summary>
    /// Reads every JSON file under a folder of the content folder, one record per file. Anything wrong stops here with
    /// a <see cref="ContentException"/> listing every problem. Loading the same folder again hands back the same catalog.
    /// </summary>
    public Catalog<T> LoadAll<T>(string folder)
        where T : notnull
    {
        if (_catalogs.TryGetValue((typeof(T), folder), out var known))
        {
            return (Catalog<T>)known;
        }

        RequireId(typeof(T));
        FieldHints.RequireValid(typeof(T), Options);
        var catalog = new Catalog<T>(folder);
        LoadCatalogs([catalog], [.. _catalogs.Values, catalog]);
        _catalogs.Add((typeof(T), folder), catalog);
        return catalog;
    }

    /// <summary>
    /// Fails if a reference still has no catalog to point at. Files can load in any order
    /// within one Load or one tick, so this runs when those end.
    /// </summary>
    public void RequireReferences()
    {
        if (_waiting.Count == 0)
        {
            return;
        }

        var problems = _waiting.ConvertAll(reference =>
            $"{reference.Place}: {reference.Field} points at {reference.Id}, but no {reference.Target.Name} was loaded");
        _waiting.Clear();
        throw new ContentException(problems);
    }

    /// <summary>The schema for a type of record, as text.</summary>
    public string SchemaText(Type type) => ContentSchema.Text(type, Options, _catalogs.Values);

    /// <summary>Writes a schema for every catalog into a content folder.</summary>
    public void WriteSchemas(string root)
    {
        foreach (var catalog in _catalogs.Values)
        {
            ContentSchema.Write(root, catalog.Folder, catalog.RecordType, Options, _catalogs.Values);
        }
    }

    /// <summary>
    /// Reads every catalog again, all or nothing. A mistake is written to the log and the old
    /// catalog data stays, because a typo shouldn't end a play session. The cooked folder has
    /// already swapped to the new manifest by then, so what's read by name afterwards sees the
    /// new content. A file that can't be read yet is likely still being saved, so it's tried
    /// again on the next tick.
    /// </summary>
    public bool Reload(TextWriter log)
    {
        Live.ReloadWanted = false;
        ICatalog[] all = [.. _catalogs.Values];
        try
        {
            _files.Refresh();
            Reloads++;
            _store.Identities.ForgetHashes(); // A cooked file named again may hash differently now.
            LoadCatalogs(all, all);
        }
        catch (ContentException mistake)
        {
            log.WriteLine($"Content not reloaded:{Environment.NewLine}{mistake.Message}");
            return false;
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
        {
            foreach (var catalog in all)
            {
                catalog.Drop();
            }

            Live.ReloadWanted = true;
            return false;
        }

        foreach (var catalog in all)
        {
            catalog.Announce();
        }

        log.WriteLine("Content reloaded.");
        return true;
    }

    /// <summary>
    /// Reads every catalog again once content was mounted, so each holds the mounted records too. A mistake throws a
    /// <see cref="ContentException"/> and leaves every catalog as it was.
    /// </summary>
    public void ReadMounted()
    {
        ICatalog[] all = [.. _catalogs.Values];
        LoadCatalogs(all, all);
        foreach (var catalog in all)
        {
            catalog.Announce();
        }
    }

    /// <summary>
    /// Reads catalogs all or nothing, so a mistake in one leaves every one of them as it
    /// was. References are checked against everything known, including what's being read.
    /// </summary>
    private void LoadCatalogs(ICatalog[] catalogs, ICatalog[] known)
    {
        var problems = new List<string>();
        var references = new List<ContentReference>();
        foreach (var catalog in catalogs)
        {
            catalog.Check(this, problems, references);
        }

        var waiting = new List<ContentReference>(_waiting);
        waiting.AddRange(references);
        var stillWaiting = Resolve(waiting, known, problems);

        if (problems.Count == 0)
        {
            foreach (var catalog in catalogs)
            {
                catalog.Build(this, problems);
            }
        }

        foreach (var catalog in catalogs)
        {
            if (problems.Count > 0)
            {
                catalog.Drop();
            }
            else
            {
                catalog.Commit();
            }
        }

        if (problems.Count > 0)
        {
            throw new ContentException(problems);
        }

        _waiting.Clear();
        _waiting.AddRange(stillWaiting);
    }

    /// <summary>Reports references that point at nothing, and hands back those with no catalog yet.</summary>
    private static List<ContentReference> Resolve(List<ContentReference> references, ICatalog[] known, List<string> problems)
    {
        var stillWaiting = new List<ContentReference>();
        foreach (var reference in references)
        {
            var targets = known.Where(catalog => catalog.RecordType == reference.Target).ToArray();
            if (targets.Length == 0)
            {
                stillWaiting.Add(reference);
            }
            else if (!targets.Any(catalog => catalog.Has(reference.Id)))
            {
                problems.Add($"{reference.Place}: {reference.Field} points at {reference.Id}, but there is no {reference.Target.Name} called that");
            }
        }

        return stillWaiting;
    }

    /// <summary>Stops a type that can't be loaded before any file is read. This is a mistake in code, not data.</summary>
    public void RequireId(Type type)
    {
        if (!Options.GetTypeInfo(type).Properties.Any(property => property.Name == "id" && property.PropertyType == typeof(string)))
        {
            throw new InvalidOperationException($"{type.Name} can't be loaded with LoadAll, because it has no string Id.");
        }
    }

    /// <summary>
    /// Reads a folder and writes down what's wrong with it. Only files that passed come back. The ids of
    /// files that failed go in <paramref name="broken"/>, so a reference to one isn't reported a second time.
    /// </summary>
    public IReadOnlyList<CheckedFile> Check(string folder, Type type, List<string> problems, List<ContentReference> references, HashSet<string> broken)
    {
        if (_files.List(folder) is not { } paths)
        {
            problems.Add($"content/{folder}: there is no such folder");
            return [];
        }

        var found = new List<CheckedFile>(paths.Count);
        var ids = new Dictionary<string, string>();
        foreach (string path in paths)
        {
            var json = WithoutByteOrderMark(_files.Read(path));
            var log = new JsonProblemLog(path, json.Span, problems);
            var validator = new ContentValidator(log, json, Options, _files, references);
            validator.Check(type);
            if (log.Passed)
            {
                CheckId(validator, log, path, ids);
            }

            if (log.Passed)
            {
                found.Add(new CheckedFile(path, json, validator.Id!));
            }
            else if (validator.Id is { Length: > 0 } id)
            {
                broken.Add(id);
            }
        }

        return found;
    }

    private static void CheckId(ContentValidator validator, JsonProblemLog log, string path, Dictionary<string, string> ids)
    {
        if (validator.Id is null)
        {
            log.Report(validator.IdLine, "id is missing");
        }
        else if (validator.Id.Length == 0)
        {
            log.Report(validator.IdLine, "id must not be empty");
        }
        else if (!ids.TryAdd(validator.Id, path))
        {
            log.Report(validator.IdLine, $"id {validator.Id} is already used by {ids[validator.Id]}");
        }
    }

    private static ReadOnlyMemory<byte> WithoutByteOrderMark(byte[] bytes)
    {
        bool marked = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
        return marked ? bytes.AsMemory(3) : bytes;
    }

    private sealed class RefConverterFactory : JsonConverterFactory
    {
        public override bool CanConvert(Type typeToConvert) =>
            typeToConvert.IsGenericType && typeToConvert.GetGenericTypeDefinition() == typeof(Ref<>);

        public override JsonConverter? CreateConverter(Type typeToConvert, JsonSerializerOptions options) =>
            (JsonConverter?)Activator.CreateInstance(typeof(RefConverter<>).MakeGenericType(typeToConvert.GetGenericArguments()[0]));
    }

    private sealed class RefConverter<T> : JsonConverter<Ref<T>>
        where T : notnull
    {
        public override Ref<T> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            new(reader.GetString()!);

        public override void Write(Utf8JsonWriter writer, Ref<T> value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value.Id);
    }

    /// <summary>Reads a <see cref="Vector3"/> as a list of three numbers, such as <c>[1, 0, 2.5]</c>.</summary>
    private sealed class Vector3Converter : JsonConverter<Vector3>
    {
        public override Vector3 Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType != JsonTokenType.StartArray)
            {
                throw new JsonException("A vector must be a list of three numbers.");
            }

            Span<float> parts = stackalloc float[3];
            int count = 0;
            while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
            {
                if (reader.TokenType != JsonTokenType.Number || count == 3)
                {
                    throw new JsonException("A vector must be a list of three numbers.");
                }

                parts[count++] = reader.GetSingle();
            }

            if (count != 3)
            {
                throw new JsonException("A vector must be a list of three numbers.");
            }

            return new Vector3(parts[0], parts[1], parts[2]);
        }

        public override void Write(Utf8JsonWriter writer, Vector3 value, JsonSerializerOptions options)
        {
            writer.WriteStartArray();
            writer.WriteNumberValue(value.X);
            writer.WriteNumberValue(value.Y);
            writer.WriteNumberValue(value.Z);
            writer.WriteEndArray();
        }
    }

    private sealed class ModelRefConverter(Content content) : JsonConverter<ModelRef>
    {
        public override ModelRef Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            content.Model(reader.GetString()!);

        public override void Write(Utf8JsonWriter writer, ModelRef value, JsonSerializerOptions options) =>
            throw new NotSupportedException("Content is only read.");
    }

    /// <summary>Reads a <see cref="Rig"/> as the name of its model, through <see cref="Content.Rig"/>, so it's the same rig every time.</summary>
    private sealed class RigConverter(Content content) : JsonConverter<Rig>
    {
        public override Rig Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            content.Rig(reader.GetString()!);

        public override void Write(Utf8JsonWriter writer, Rig value, JsonSerializerOptions options) =>
            throw new NotSupportedException("Content is only read.");
    }
}
