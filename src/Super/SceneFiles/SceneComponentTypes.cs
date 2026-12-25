using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Text.Json;

namespace Super;

/// <summary>A component a scene file can write.</summary>
/// <param name="Name">What a file calls it: the struct's name in camelCase.</param>
/// <param name="Type">The component itself.</param>
/// <param name="Written">The type a file's fields are read into: the component's own, or an <see cref="IWrittenComponent"/>.</param>
internal sealed record SceneComponentType(string Name, Type Type, Type Written);

/// <summary>
/// The components scene files can write, by the name files give them: the structs marked with
/// <see cref="SceneComponentAttribute"/>, and Super's own that a file writes in another form.
/// </summary>
internal sealed class SceneComponentTypes
{
    private readonly SortedDictionary<string, SceneComponentType> _byName = new(StringComparer.Ordinal);
    private readonly Assembly? _game;

    /// <param name="marked">Each struct with the type its fields are read into.</param>
    /// <param name="game">The game's own assembly, whose structs with no mark a message can point out.</param>
    public SceneComponentTypes(IEnumerable<(Type Type, Type Written)> marked, Assembly? game = null)
    {
        _game = game;
        foreach (var (type, written) in marked)
        {
            Add(type, written);
        }
    }

    /// <summary>Every component there is, in order of its name.</summary>
    public IReadOnlyCollection<SceneComponentType> All => _byName.Values;

    /// <summary>
    /// The components of a game: Super's, those in the game's own assembly, and those in the libraries it uses that use
    /// Super too, such as its physics. Without a game there are only Super's.
    /// </summary>
    public static SceneComponentTypes Of(Assembly? game) => new(Assemblies(game).SelectMany(TypesIn).SelectMany(Marked), game);

    public bool TryGet(string name, [MaybeNullWhen(false)] out SceneComponentType type) => _byName.TryGetValue(name, out type);

    /// <summary>What to say about a name that isn't one of these: that it's nearly one, or that the game's struct has no mark.</summary>
    public string Unknown(string name)
    {
        string plain = Plain(name);
        if (_byName.Keys.FirstOrDefault(known => Plain(known) == plain) is { } meant)
        {
            return $"is not a component. The name is {meant}";
        }

        return _game is not null && TypesIn(_game).FirstOrDefault(type => NameOf(type) == name) is { } unmarked
            ? $"is not a component scene files can write. Mark the struct {unmarked.Name} with [SceneComponent] first"
            : "is not a component scene files can write";
    }

    private static IEnumerable<(Type Type, Type Written)> Marked(Type type)
    {
        if (type.IsDefined(typeof(SceneComponentAttribute)))
        {
            yield return (type, type);
        }

        if (type.GetCustomAttribute<WritesComponentAttribute>() is { } form)
        {
            yield return (form.Component, type);
        }
    }

    /// <summary>A name without what people write differently: its case and the marks between its words.</summary>
    private static string Plain(string name) => name.Replace("-", "").Replace("_", "").ToLowerInvariant();

    private static string NameOf(Type type) => JsonNamingPolicy.CamelCase.ConvertName(type.Name);

    /// <summary>Adds a marked struct. One no file could write is a mistake in code, not data.</summary>
    private void Add(Type type, Type written)
    {
        string name = NameOf(type);
        if (type.IsGenericType)
        {
            throw new InvalidOperationException($"{type.Name.Split('`')[0]} can't be a scene component, because it's generic, so a file couldn't say which type it's of.");
        }

        if (name is SceneFile.SceneKey or SceneFile.ChildrenKey)
        {
            throw new InvalidOperationException($"{type.Name} can't be a scene component, because {name} means something else in a scene file. Give the struct another name.");
        }

        if (!_byName.TryAdd(name, new SceneComponentType(name, type, written)))
        {
            throw new InvalidOperationException($"{type.FullName} and {_byName[name].Type.FullName} would both be {name} in a scene file. Give one of the structs another name.");
        }
    }

    /// <summary>Super's own assembly, the game's, and every one the game refers to that refers to Super.</summary>
    [UnconditionalSuppressMessage("Trimming", "IL2026",
        Justification = "Only the names of the assemblies a game refers to are read, and a browser build keeps the game's own assembly whole.")]
    private static List<Assembly> Assemblies(Assembly? game)
    {
        var super = typeof(SceneComponentTypes).Assembly;
        var found = new List<Assembly> { super };
        var waiting = new Queue<Assembly>(game is null ? [] : [game]);
        while (waiting.TryDequeue(out var next))
        {
            var references = next.GetReferencedAssemblies();
            if (found.Contains(next) || !references.Any(reference => reference.Name == super.GetName().Name))
            {
                continue;
            }

            found.Add(next);
            foreach (var reference in references)
            {
                if (Load(reference) is { } used)
                {
                    waiting.Enqueue(used);
                }
            }
        }

        return found;
    }

    /// <summary>An assembly the game refers to, or null for one that isn't there, which its code never got to need.</summary>
    private static Assembly? Load(AssemblyName name)
    {
        try
        {
            return Assembly.Load(name);
        }
        catch (Exception problem) when (problem is IOException or BadImageFormatException)
        {
            return null;
        }
    }

    [UnconditionalSuppressMessage("Trimming", "IL2026",
        Justification = "Super.targets keeps the game's assembly whole for the web, and ILLink.Descriptors.xml the engine's components.")]
    private static IEnumerable<Type> TypesIn(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes().Where(type => type.IsValueType);
        }
        catch (ReflectionTypeLoadException problem)
        {
            // Types built on an assembly that isn't there. The rest still count.
            return problem.Types.OfType<Type>().Where(type => type.IsValueType);
        }
    }
}
