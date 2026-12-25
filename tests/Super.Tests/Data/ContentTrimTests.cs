using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using System.Xml.Linq;
using Super.Testing;

namespace Super.Tests.Data;

public class ContentTrimTests
{
    // A browser build trims the engine, and content is read into records by reflection, so the engine's own types that
    // content holds are kept by the descriptor inside Super.dll. A type missing from it fails only in the browser.
    [Fact]
    public void The_trim_descriptor_keeps_every_engine_type_content_is_read_into()
    {
        var kept = KeptTypes(typeof(Catalog<>).Assembly);
        var super = typeof(Catalog<>).Assembly;
        var roots = super.GetTypes()
            .Where(type => type.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                .Any(constructor => constructor.IsDefined(typeof(JsonConstructorAttribute))))
            .Append(typeof(TileLevel));

        var needed = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var root in roots)
        {
            Collect(root, super, needed);
        }

        Assert.Contains("Super.TileLevelCell", needed);
        Assert.Contains("Super.SplineKnot", needed);
        Assert.Empty(needed.Except(kept));
    }

    // Scene files name components by text, so the trimmer can't see that a game uses one, nor what its fields are read into.
    // An assembly's descriptor only counts for its own types.
    [Fact]
    public void The_trim_descriptors_keep_every_component_a_scene_file_can_write()
    {
        var needed = new HashSet<Type>();
        var scenes = new Content(new MemoryContent()).Data.Scenes.Components;
        foreach (var component in scenes.Types.All)
        {
            CollectRead(component.Written, scenes.Options, needed);
            needed.Add(component.Type);
        }

        Assert.Contains(typeof(Transform), needed);
        Assert.Contains(typeof(TransformInFile), needed);
        Assert.Contains(typeof(Rendition.FogSettings), needed);
        Assert.All(needed.GroupBy(type => type.Assembly), types =>
            Assert.Empty(types.Select(type => type.FullName!).Except(KeptTypes(types.Key)).Order(StringComparer.Ordinal)));
    }

    // The type and every one of ours its fields are read into. .NET's own are kept by .NET, and enums with their names.
    private static void CollectRead(Type type, JsonSerializerOptions options, HashSet<Type> needed)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        var info = options.GetTypeInfo(type);
        if (info.ElementType is { } element)
        {
            CollectRead(element, options, needed);
        }
        else if (info.Kind == JsonTypeInfoKind.Object && needed.Add(type))
        {
            foreach (var property in info.Properties)
            {
                CollectRead(property.PropertyType, options, needed);
            }
        }
    }

    private static HashSet<string> KeptTypes(Assembly assembly)
    {
        using var stream = assembly.GetManifestResourceStream("ILLink.Descriptors.xml");
        Assert.NotNull(stream);
        return XDocument.Load(stream).Descendants("type")
            .Select(type => (string)type.Attribute("fullname")!)
            .ToHashSet(StringComparer.Ordinal);
    }

    // The type and, through its constructors' parameters, every engine type it is built from, but enums, which the
    // trimmer keeps with their names.
    private static void Collect(Type type, Assembly super, SortedSet<string> needed)
    {
        if (type.IsArray)
        {
            Collect(type.GetElementType()!, super, needed);
            return;
        }

        foreach (var argument in type.IsGenericType ? type.GetGenericArguments() : [])
        {
            Collect(argument, super, needed);
        }

        if (type.Assembly != super || type.IsEnum || type.IsGenericType || !needed.Add(type.FullName!))
        {
            return;
        }

        var constructors = type.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        foreach (var parameter in constructors.SelectMany(constructor => constructor.GetParameters()))
        {
            Collect(parameter.ParameterType, super, needed);
        }
    }
}
