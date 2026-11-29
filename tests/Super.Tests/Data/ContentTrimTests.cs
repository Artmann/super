using System.Reflection;
using System.Text.Json.Serialization;
using System.Xml.Linq;

namespace Super.Tests.Data;

public class ContentTrimTests
{
    // A browser build trims the engine, and content is read into records by reflection, so the engine's own types that
    // content holds are kept by the descriptor inside Super.dll. A type missing from it fails only in the browser.
    [Fact]
    public void The_trim_descriptor_keeps_every_engine_type_content_is_read_into()
    {
        var kept = KeptTypes();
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

    private static HashSet<string> KeptTypes()
    {
        using var stream = typeof(Catalog<>).Assembly.GetManifestResourceStream("ILLink.Descriptors.xml");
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
