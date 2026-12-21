using System.Text.RegularExpressions;
using Rendition;

namespace Super.Tests;

public class ShaderPartsTests
{
    // Every *_cuts.glsl and the parts enum its constant ids follow. A new cuts file must be added here, which the
    // Every_cuts_file_has_its_parts test checks.
    private static readonly Dictionary<string, Type> Cuts = new()
    {
        ["ao_cuts.glsl"] = typeof(OcclusionParts),
        ["finish_cuts.glsl"] = typeof(FinishParts),
        ["lighting_cuts.glsl"] = typeof(LightingParts),
        ["surface_cuts.glsl"] = typeof(SurfaceParts),
        ["tonemap_cuts.glsl"] = typeof(TonemapParts),
    };

    public static TheoryData<string> CutsFiles() => [.. Cuts.Keys];

    [Fact]
    public void Constants_are_1_for_a_bit_set_and_0_for_one_clear_up_to_the_count()
    {
        Assert.Equal([1u, 0u, 1u, 1u, 0u], ShaderParts.Constants(0b1101u, 5));
    }

    [Fact]
    public void Constants_leave_out_the_bits_past_the_count()
    {
        Assert.Equal([1u, 0u], ShaderParts.Constants(0b1101u, 2));
    }

    [Fact]
    public void Cut_clears_the_part_only_when_asked_to()
    {
        var kept = LightingParts.Fog | LightingParts.Haze;

        ShaderParts.Cut(ref kept, LightingParts.Fog, cut: false);
        Assert.Equal(LightingParts.Fog | LightingParts.Haze, kept);

        ShaderParts.Cut(ref kept, LightingParts.Fog, cut: true);
        Assert.Equal(LightingParts.Haze, kept);
    }

    [Fact]
    public void Cut_refuses_an_enum_that_is_not_a_uint()
    {
        var kept = Wide.Part;

        var error = Assert.Throws<ArgumentException>(() => ShaderParts.Cut(ref kept, Wide.Part, cut: true));

        Assert.StartsWith("Wide must be a uint enum to hold shader parts.", error.Message);
    }

    [Fact]
    public void Pipelines_are_made_once_for_each_mix_and_all_destroyed_on_dispose()
    {
        var made = new List<LightingParts>();
        var destroyed = new List<string>();
        var pipelines = new PartPipelines<LightingParts, string>(kept =>
        {
            made.Add(kept);
            return kept.ToString();
        }, destroyed.Add);

        Assert.Equal("Fog", pipelines.For(LightingParts.Fog));
        Assert.Equal("Fog", pipelines.For(LightingParts.Fog));
        Assert.Equal("Haze", pipelines.For(LightingParts.Haze));
        Assert.Equal([LightingParts.Fog, LightingParts.Haze], made);
        Assert.Equal(2, pipelines.Count);

        pipelines.Dispose();

        Assert.Equal(["Fog", "Haze"], destroyed.Order());
        Assert.Equal(0, pipelines.Count);
    }

    [Fact]
    public void Every_cuts_file_has_its_parts()
    {
        var files = Directory.GetFiles(ShaderFolder(), "*_cuts.glsl").Select(Path.GetFileName).Order().ToArray();

        Assert.Equal(Cuts.Keys.Order(), files);
    }

    // A cuts file's constant ids follow the bits of its parts enum: constant_id i is the part at bit i, named the same
    // in upper snake case.
    [Theory]
    [MemberData(nameof(CutsFiles))]
    public void A_cuts_files_constant_ids_match_its_parts_bits(string file)
    {
        var declared = Regex.Matches(Shader(file), @"layout\(constant_id = (\d+)\) const bool (\w+) = true;")
            .ToDictionary(m => int.Parse(m.Groups[1].Value), m => m.Groups[2].Value);
        var parts = Cuts[file];
        var bits = Enum.GetValues(parts).Cast<object>().Select(Convert.ToUInt32).Where(b => b != 0 && (b & (b - 1)) == 0).ToArray();

        Assert.NotEmpty(declared);
        Assert.Equal(bits.Length, declared.Count);
        for (int i = 0; i < bits.Length; i++)
        {
            Assert.True(declared.TryGetValue(i, out string? name), $"{file} has no constant_id {i}.");
            Assert.Equal(SnakeCase(Enum.GetName(parts, 1u << i)!), name);
        }
    }

    // !CONSTANT becomes an OpSpecConstantOp, which naga can't turn into WGSL, so the web build would fail. Each part
    // must be ANDed with the check it guards instead.
    [Fact]
    public void No_shader_negates_a_part_on_its_own()
    {
        var names = Cuts.Keys
            .SelectMany(file => Regex.Matches(Shader(file), @"const bool (\w+) = true;").Select(m => m.Groups[1].Value))
            .ToArray();
        Assert.NotEmpty(names);
        var negation = new Regex($@"!\s*\(?\s*({string.Join("|", names)})\b");

        var negated = Directory.GetFiles(ShaderFolder())
            .SelectMany(path => negation.Matches(File.ReadAllText(path)).Select(m => $"{Path.GetFileName(path)}: {m.Value}"))
            .ToArray();

        Assert.Empty(negated);
    }

    private enum Wide : ulong
    {
        Part = 1,
    }

    private static string SnakeCase(string name) => Regex.Replace(name, "(?<=[a-z])([A-Z])", "_$1").ToUpperInvariant();

    private static string Shader(string name) => File.ReadAllText(Path.Combine(ShaderFolder(), name));

    private static string ShaderFolder()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            string path = Path.Combine(folder.FullName, "src", "Rendition", "Shaders");
            if (Directory.Exists(path))
            {
                return path;
            }
        }

        throw new DirectoryNotFoundException($"No src/Rendition/Shaders above {AppContext.BaseDirectory}.");
    }
}
