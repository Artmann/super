using System.Text;
using Rendition.Gpu.D3D12;

namespace Rendition.Gpu.Tests;

// Every engine shader made into a pipeline on Direct3D 12, on WARP: each compute shader alone, and each fragment
// shader with a vertex shader whose outputs it reads, so root signatures, input layouts and linkage are all checked.
[Collection(Direct3D12DebugLayerCollection.Name)]
[Trait("Needs", "GPU")]
public sealed class D3D12PipelineGpuTests
{
    private const int Size = 64;

    // Fragment shaders no vertex shader of the engine's feeds by itself: none yet.
    private static readonly string[] Unpaired = [];

    // Shaders that can't make a pipeline yet, each still checked to fail so the list stays true. test_steps.comp reads
    // gl_NumWorkGroups, which spirv-cross turns into a constant buffer the dispatch has to fill, and dispatch is to come.
    private static readonly string[] NotYet = ["test_steps.comp"];

    [WindowsFact]
    [Trait("Speed", "Slow")]
    public void Every_engine_shader_makes_a_pipeline_on_direct3d12()
    {
        var shaders = Directory.GetFiles(D3D12Shaders.GameFolder, "*.dxil")
            .Select(path => (Name: Path.GetFileNameWithoutExtension(path), Code: File.ReadAllBytes(path)))
            .OrderBy(shader => shader.Name, StringComparer.Ordinal)
            .ToArray();
        var vertices = shaders.Where(shader => shader.Name.EndsWith(".vert", StringComparison.Ordinal)).ToArray();
        var fragments = shaders.Where(shader => shader.Name.EndsWith(".frag", StringComparison.Ordinal)).ToArray();
        var computes = shaders.Where(shader => shader.Name.EndsWith(".comp", StringComparison.Ordinal)).ToArray();
        Assert.Contains(computes, shader => shader.Name == "grass_scatter.comp");
        Assert.Contains(fragments, shader => shader.Name == "tonemap.frag");
        Assert.Contains(fragments, shader => shader.Name == "gbuffer.frag");

        using var window = new GlfwSurface(Size);
        var options = new RendererOptions { Surface = window.Surface, Width = Size, Height = Size, UseWarp = true, EnableValidation = true };
        var start = D3D12Start.Make(options, window.Surface.Win32Window);
        using var device = start.Device;

        // Declared after the device, so it goes first, as it uses the device.
        using var surface = start.Unclaimed;

        var failures = new List<(string Name, string Message)>();
        foreach (var (name, _) in computes.Where(compute => !NotYet.Contains(compute.Name)))
        {
            Make(failures, device, name, () => device.CreateComputePipeline(new ComputePipelineDescription { Shader = device.CreateShader(name) }));
        }

        var unpaired = new List<string>();
        var fed = new HashSet<string>();
        foreach (var (name, code) in fragments)
        {
            var reads = Signature.Of(code, "ISG1");
            var vertex = Candidates(name, vertices).FirstOrDefault(candidate => Signature.Of(candidate.Code, "OSG1").Feeds(reads));
            if (vertex.Name is null)
            {
                unpaired.Add(name);
                continue;
            }

            fed.Add(vertex.Name);
            var targets = Signature.Of(code, "OSG1").Targets();
            Make(failures, device, $"{vertex.Name} + {name}", () => Render(device, vertex, name, targets));
        }

        // Vertex shaders no fragment shader took, such as the ones shadows draw depth with, make depth-only pipelines.
        foreach (var vertex in vertices.Where(vertex => !fed.Contains(vertex.Name)))
        {
            Make(failures, device, vertex.Name, () => Render(device, vertex, null, []));
        }

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures.Select(failure => $"{failure.Name}: {failure.Message}")));
        Assert.Equal(Unpaired, unpaired);
        Assert.Equal(0, device.Health.ValidationErrors);

        var later = new List<(string Name, string Message)>();
        foreach (string name in NotYet)
        {
            Make(later, device, name, () => device.CreateComputePipeline(new ComputePipelineDescription { Shader = device.CreateShader(name) }));
        }

        Assert.Equal(NotYet, later.Select(failure => failure.Name));
    }

    // Pipelines are built on other threads, so asking for the state object is what finds a refused one.
    private static void Make(List<(string Name, string Message)> failures, GpuDevice device, string name, Func<PipelineId> make)
    {
        try
        {
            _ = ((D3D12Gpu)device).Native.Resources.Pipelines.Table[make().Value].State;
        }
        catch (Exception error) when (error is InvalidOperationException or NotSupportedException or ArgumentException)
        {
            failures.Add((name, error.Message));
        }
    }

    // A vertex shader with the fragment shader's name first, then the fullscreen triangle, then any other.
    private static IEnumerable<(string Name, byte[] Code)> Candidates(string fragment, (string Name, byte[] Code)[] vertices)
    {
        string stem = fragment[..^".frag".Length];
        return vertices
            .OrderBy(vertex => vertex.Name == stem + ".vert" ? 0 : vertex.Name.StartsWith(stem, StringComparison.Ordinal) ? 1
                : vertex.Name == "fullscreen.vert" ? 2 : 3)
            .ThenBy(vertex => vertex.Name, StringComparer.Ordinal);
    }

    // A pipeline of the vertex shader and fragment, with a vertex buffer slot holding each input the vertex shader reads.
    private static PipelineId Render(GpuDevice device, (string Name, byte[] Code) vertex, string? fragment, ColorTargetState[] targets)
    {
        var attributes = Signature.Of(vertex.Code, "ISG1").Attributes();
        VertexLayout[] layouts = attributes.Length == 0 ? [] : [new VertexLayout(attributes.Length * 16, false, attributes)];
        return device.CreateRenderPipeline(new RenderPipelineDescription
        {
            VertexShader = device.CreateShader(vertex.Name),
            FragmentShader = fragment is null ? default : device.CreateShader(fragment),
            Targets = targets,
            Vertices = layouts,
            Depth = new DepthState(GpuFormat.Depth32Float, CompareFunction.GreaterEqual, Write: true),
        });
    }

    // An input or output signature of a DXIL container: each element's semantic name and index, system value, component
    // type, register and the components it holds.
    private sealed record Signature((string Name, int Index, int SystemValue, int Type, int Mask)[] Elements)
    {
        private const int Target = 64;

        public static Signature Of(byte[] code, string part)
        {
            uint fourcc = BitConverter.ToUInt32(Encoding.ASCII.GetBytes(part));
            int parts = BitConverter.ToInt32(code, 28);
            for (int i = 0; i < parts; i++)
            {
                int at = BitConverter.ToInt32(code, 32 + i * 4);
                if (BitConverter.ToUInt32(code, at) == fourcc)
                {
                    return Read(code.AsSpan(at + 8, BitConverter.ToInt32(code, at + 4)));
                }
            }

            return new Signature([]);
        }

        // Whether every input the reading shader has from the one before it is among these outputs.
        public bool Feeds(Signature reads) => reads.Elements
            .Where(read => read.SystemValue == 0)
            .All(read => Elements.Any(write => write.Name == read.Name && write.Index == read.Index && (write.Mask & read.Mask) == read.Mask));

        // A target for each output, in a format with as many channels as it writes, so none is left undefined.
        public ColorTargetState[] Targets()
        {
            var outputs = Elements.Where(element => element.SystemValue == Target).ToArray();
            var targets = new ColorTargetState[outputs.Select(output => output.Index + 1).DefaultIfEmpty(0).Max()];
            Array.Fill(targets, new ColorTargetState(GpuFormat.Rgba16Float));
            foreach (var output in outputs)
            {
                targets[output.Index] = new ColorTargetState((32 - int.LeadingZeroCount(output.Mask)) switch
                {
                    1 => GpuFormat.R32Float,
                    2 => GpuFormat.Rg16Float,
                    3 => GpuFormat.Rg11b10Ufloat,
                    _ => GpuFormat.Rgba16Float,
                });
            }

            return targets;
        }

        public VertexAttribute[] Attributes() => Elements
            .Where(element => element.SystemValue == 0)
            .Select((element, i) => new VertexAttribute(element.Index, FormatOf(element), i * 16))
            .ToArray();

        private static VertexFormat FormatOf((string Name, int Index, int SystemValue, int Type, int Mask) element)
        {
            int components = 32 - int.LeadingZeroCount(element.Mask);
            return (element.Type, components) switch
            {
                (1, 1) => VertexFormat.Uint32,
                (1, 4) => VertexFormat.Uint8x4,
                (2, 3) => VertexFormat.Sint32x3,
                (_, 1) => VertexFormat.Float32,
                (_, 2) => VertexFormat.Float32x2,
                (_, 3) => VertexFormat.Float32x3,
                _ => VertexFormat.Float32x4,
            };
        }

        private static Signature Read(ReadOnlySpan<byte> part)
        {
            int count = BitConverter.ToInt32(part);
            int first = BitConverter.ToInt32(part[4..]);
            var elements = new (string, int, int, int, int)[count];
            for (int i = 0; i < count; i++)
            {
                var element = part.Slice(first + i * 32, 32);
                int name = BitConverter.ToInt32(element[4..]);
                int end = part[name..].IndexOf((byte)0);
                elements[i] = (Encoding.ASCII.GetString(part.Slice(name, end)), BitConverter.ToInt32(element[8..]),
                    BitConverter.ToInt32(element[12..]), BitConverter.ToInt32(element[16..]), element[24]);
            }

            return new Signature(elements);
        }
    }
}
