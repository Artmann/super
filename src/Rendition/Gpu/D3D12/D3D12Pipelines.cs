using Silk.NET.Core.Native;
using Silk.NET.Direct3D12;
using Silk.NET.DXGI;
using D3D12Api = Silk.NET.Direct3D12.D3D12;

namespace Rendition.Gpu.D3D12;

/// <summary>
/// A pipeline: its state object, the root signature it was made with, and where in that signature each group's tables,
/// the arrays without a size, the constants and the draw's first vertex and instance go, as -1 where it has none.
/// </summary>
internal sealed class D3D12Pipeline
{
    /// <summary>The state object, still being built on another thread when the pipeline is made.</summary>
    public required BackgroundBuild<ComPtr<ID3D12PipelineState>> Build { get; init; }

    /// <summary>The state object, once it is built. Throws, naming the shaders, when it couldn't be.</summary>
    public ComPtr<ID3D12PipelineState> State => Build.Result;

    public required ComPtr<ID3D12RootSignature> Root { get; init; }

    public required D3D12Shader[] Shaders { get; init; }

    /// <summary>Each group's layout, laid out from the shaders where <see cref="Owned"/>, or lent.</summary>
    public required D3D12GroupLayout[] Groups { get; init; }

    public required bool[] Owned { get; init; }

    /// <summary>Each group's table of buffer and image views, and of samplers, by root parameter.</summary>
    public required (int Resources, int Samplers)[] Tables { get; init; }

    /// <summary>
    /// The root parameter of each array without a size the shaders read, whether it holds samplers, and whether it holds
    /// texture arrays, as the material's arrays at space 17 do, rather than textures.
    /// </summary>
    public (int Parameter, bool Samplers, bool Arrays)[] Unsized { get; init; } = [];

    public int ConstantsParameter { get; init; } = -1;

    /// <summary>How many 32-bit words of constants draws set.</summary>
    public int ConstantsWords { get; init; }

    /// <summary>The root parameter of the two words spirv-cross adds to the vertex and instance index, or -1.</summary>
    public int VertexInfoParameter { get; init; } = -1;

    /// <summary>The stride of each vertex buffer slot.</summary>
    public int[] Strides { get; init; } = [];

    /// <summary>The command signatures of plain and indexed indirect draws, made the first time each is played.</summary>
    public ComPtr<ID3D12CommandSignature>[] Indirect { get; } = new ComPtr<ID3D12CommandSignature>[2];

    public bool Compute => Shaders[0].Stage == ShaderStages.Compute;

    /// <summary>The shader errors name: the fragment shader when there is one.</summary>
    public string Name => Shaders[^1].Name;

    /// <summary>
    /// Whether one of the shaders writes <paramref name="binding"/> of <paramref name="group"/>, so it's bound to be written.
    /// Draws ask for every binding they bind, so each answer is worked out once and kept.
    /// </summary>
    public bool Writes(int group, int binding)
    {
        if (!_writes.TryGetValue((group, binding), out bool writes))
        {
            writes = AnyWrites(group, binding);
            _writes[(group, binding)] = writes;
        }

        return writes;
    }

    // Apart from Writes, whose every call would otherwise make the lambda's closure, found or not.
    private bool AnyWrites(int group, int binding) => Shaders.Any(shader => shader.Writes((uint)group, (uint)binding));

    private readonly Dictionary<(int Group, int Binding), bool> _writes = [];

    /// <summary>Whether one of the shaders reads <paramref name="binding"/> of <paramref name="group"/> as a 2D texture array.</summary>
    public bool ReadsArray(int group, int binding) => Shaders.Any(shader => shader.ReadsArray((uint)group, (uint)binding));

    public void Dispose()
    {
        foreach (var signature in Indirect)
        {
            signature.Dispose();
        }

        // First, as a build that is running reads the root signature.
        Build.Drop().Dispose();
        Root.Dispose();
    }
}

/// <summary>
/// Makes pipelines and their root signatures from what the shaders declare. Each group is two tables, one of buffer and
/// image views and one of samplers; the arrays without a size get two more each; then the constants, as root constants
/// at <c>register(b0, space15)</c>, and for draws the first vertex and instance spirv-cross reads at
/// <c>register(b1, space15)</c>. See "Direct3D 12" in docs/design/gpu-layer.md.
/// </summary>
internal sealed unsafe class D3D12Pipelines(D3D12Api api, ComPtr<ID3D12Device> device, D3D12Shaders shaders, D3D12GroupLayouts layouts) : IDisposable
{
    // Direct3D 12's limit on a root signature: a table costs one word, a root constant one.
    private const int RootWords = 64;
    private const uint ArraysSpace = 17;

    // PSVResourceType of a sampler.
    private const int SamplerKind = 1;

    /// <summary>Builds the state objects on other threads, on as many as Vulkan's pipelines get.</summary>
    private readonly BackgroundBuilds _builds = new(BackgroundBuilds.PipelineThreads);

    public IdTable<D3D12Pipeline> Table { get; } = new();

    /// <inheritdoc cref="GpuDevice.CreateRenderPipeline"/>
    public PipelineId CreateRender(in RenderPipelineDescription description)
    {
        if (description.Views > 1)
        {
            throw new NotSupportedException("Direct3D 12 here has no multiview; draw a layer a pass.");
        }

        var vertex = shaders[description.VertexShader];
        D3D12Shader[] used = description.FragmentShader.Value == 0 ? [vertex] : [vertex, shaders[description.FragmentShader]];
        var (pipeline, root) = Lay(used, description.Groups, description.ConstantsSize, graphics: true);

        int attributes = 0;
        var strides = new int[description.Vertices.Length];
        for (int slot = 0; slot < strides.Length; slot++)
        {
            attributes += description.Vertices[slot].Attributes.Length;
            strides[slot] = description.Vertices[slot].Stride;
        }

        // The build runs once the caller's spans are gone, so it takes what it reads with it.
        var desc = Describe(description, root);
        var vertices = description.Vertices.ToArray();
        return Start(() => Build(desc, used, vertices, attributes), build => pipeline(build, strides), used);
    }

    // The state object of desc with the shaders used and the vertex inputs of vertices, attributes of them in all.
    private ComPtr<ID3D12PipelineState> Build(GraphicsPipelineStateDesc desc, D3D12Shader[] used, VertexLayout[] vertices, int attributes)
    {
        var inputs = stackalloc InputElementDesc[Math.Max(attributes, 1)];

        // Every vertex input is TEXCOORD and its location, as spirv-cross names them.
        ReadOnlySpan<byte> semantic = "TEXCOORD\0"u8;
        fixed (byte* name = semantic)
        fixed (byte* vs = used[0].Code)
        fixed (byte* ps = used[^1].Code)
        {
            Inputs(vertices, inputs, name);
            desc.InputLayout = new InputLayoutDesc { PInputElementDescs = inputs, NumElements = (uint)attributes };
            desc.VS = new ShaderBytecode(vs, (nuint)used[0].Code.Length);
            if (used.Length > 1)
            {
                desc.PS = new ShaderBytecode(ps, (nuint)used[1].Code.Length);
            }

            Check(device.CreateGraphicsPipelineState(&desc, out ComPtr<ID3D12PipelineState> state), used[0].Name);
            return state;
        }
    }

    // Hands the build to the threads that build pipelines, and adds the pipeline it is for.
    private PipelineId Start(
        Func<ComPtr<ID3D12PipelineState>> make, Func<BackgroundBuild<ComPtr<ID3D12PipelineState>>, D3D12Pipeline> pipeline, D3D12Shader[] used)
    {
        var build = new BackgroundBuild<ComPtr<ID3D12PipelineState>>(
            $"the pipeline of {string.Join(" and ", used.Select(shader => shader.Name))}", make);
        var id = new PipelineId(Table.Add(pipeline(build)));
        _builds.Add(build.Run);
        return id;
    }

    // Everything of a draw pipeline's state but its shaders and vertex inputs.
    private static GraphicsPipelineStateDesc Describe(in RenderPipelineDescription description, ComPtr<ID3D12RootSignature> root)
    {
        var desc = new GraphicsPipelineStateDesc
        {
            PRootSignature = root.Handle,
            SampleMask = uint.MaxValue,
            RasterizerState = new RasterizerDesc
            {
                FillMode = description.Lines ? FillMode.Wireframe : FillMode.Solid,
                CullMode = D3D12States.Of(description.Cull),
                // The layer's front faces go counter-clockwise on the screen, and the vertex shaders' flipped y keeps them so.
                FrontCounterClockwise = true,
                DepthClipEnable = true,
            },
            PrimitiveTopologyType = PrimitiveTopologyType.Triangle,
            NumRenderTargets = (uint)description.Targets.Length,
            SampleDesc = new SampleDesc(1, 0),
        };
        desc.BlendState.IndependentBlendEnable = true;
        for (int i = 0; i < description.Targets.Length; i++)
        {
            desc.BlendState.RenderTarget[i] = D3D12States.Of(description.Targets[i]);
            desc.RTVFormats[i] = D3D12Formats.ToDxgi(description.Targets[i].Format);
        }

        if (description.Depth is { } depth)
        {
            desc.DSVFormat = Format.FormatD32Float;
            desc.DepthStencilState = new DepthStencilDesc
            {
                DepthEnable = true,
                DepthWriteMask = depth.Write ? DepthWriteMask.All : DepthWriteMask.Zero,
                DepthFunc = D3D12States.Of(depth.Compare),
            };
        }

        return desc;
    }

    // Each attribute of vertices as an input named name, into inputs.
    private static void Inputs(ReadOnlySpan<VertexLayout> vertices, InputElementDesc* inputs, byte* name)
    {
        int at = 0;
        for (int slot = 0; slot < vertices.Length; slot++)
        {
            var layout = vertices[slot];
            foreach (var attribute in layout.Attributes)
            {
                inputs[at++] = new InputElementDesc
                {
                    SemanticName = name,
                    SemanticIndex = (uint)attribute.Location,
                    Format = D3D12States.Of(attribute.Format),
                    InputSlot = (uint)slot,
                    AlignedByteOffset = (uint)attribute.Offset,
                    InputSlotClass = layout.PerInstance ? InputClassification.PerInstanceData : InputClassification.PerVertexData,
                    InstanceDataStepRate = layout.PerInstance ? 1u : 0u,
                };
            }
        }
    }

    /// <inheritdoc cref="GpuDevice.CreateComputePipeline"/>
    public PipelineId CreateCompute(in ComputePipelineDescription description)
    {
        var shader = shaders[description.Shader];
        if (shader.Stage != ShaderStages.Compute)
        {
            throw new ArgumentException($"'{shader.Name}' is not a compute shader.", nameof(description));
        }

        D3D12Shader[] used = [shader];
        var (pipeline, root) = Lay(used, description.Groups, 0, graphics: false);
        return Start(() => Build(root, shader), build => pipeline(build, []), used);
    }

    private ComPtr<ID3D12PipelineState> Build(ComPtr<ID3D12RootSignature> root, D3D12Shader shader)
    {
        fixed (byte* code = shader.Code)
        {
            var desc = new ComputePipelineStateDesc
            {
                PRootSignature = root.Handle,
                CS = new ShaderBytecode(code, (nuint)shader.Code.Length),
            };
            Check(device.CreateComputePipelineState(&desc, out ComPtr<ID3D12PipelineState> state), shader.Name);
            return state;
        }
    }

    /// <inheritdoc cref="GpuDevice.Destroy(PipelineId)"/>
    public void Destroy(PipelineId id)
    {
        var pipeline = Table[id.Value];
        Table.Remove(id.Value);
        pipeline.Dispose();
    }

    public void Dispose()
    {
        _builds.Dispose();
        foreach (var pipeline in Table.Items)
        {
            pipeline.Dispose();
        }
    }

    private static void Check(int made, string name) => D3D12Errors.Check(made, $"make a pipeline of '{name}'");

    /// <summary>
    /// The groups of <paramref name="used"/> laid out, lent ones checked, and the root signature made from them; and how
    /// to make the pipeline once its state object is.
    /// </summary>
    private (Func<BackgroundBuild<ComPtr<ID3D12PipelineState>>, int[], D3D12Pipeline> Pipeline, ComPtr<ID3D12RootSignature> Root) Lay(
        D3D12Shader[] used, ReadOnlySpan<GroupLayoutId> lent, int constantsSize, bool graphics)
    {
        var (groups, owned) = LayGroups(used, lent);
        var signature = new D3D12Signature(used, groups);
        var tables = Enumerable.Range(0, groups.Length)
            .Select(group => (signature.Table(group, resources: true), signature.Table(group, resources: false)))
            .ToArray();

        var unsized = Unsized(signature, used);
        int words = (Math.Max(constantsSize, used.Max(shader => shader.Layout.ConstantsSize)) + 3) / 4;
        int constants = words > 0 ? signature.Constants(0, words) : -1;
        int vertexInfo = graphics ? signature.Constants(1, 2) : -1;
        if (signature.Words > RootWords)
        {
            throw new NotSupportedException(
                $"'{used[^1].Name}' needs {signature.Words} words of root signature, more than Direct3D 12's {RootWords}; use fewer groups or constants.");
        }

        var root = signature.Make(api, device, graphics, used[^1].Name);
        return ((build, strides) => new D3D12Pipeline
        {
            Build = build,
            Root = root,
            Shaders = used,
            Groups = groups,
            Owned = owned,
            Tables = tables,
            Unsized = unsized,
            ConstantsParameter = constants,
            ConstantsWords = words,
            VertexInfoParameter = vertexInfo,
            Strides = strides,
        }, root);
    }

    // Each group the shaders or lent declare: laid out from the shaders where nothing was lent, or lent and checked.
    private (D3D12GroupLayout[] Groups, bool[] Owned) LayGroups(D3D12Shader[] used, ReadOnlySpan<GroupLayoutId> lent)
    {
        int declared = used.SelectMany(shader => shader.Layout.Bindings)
            .Select(named => named.Binding.Group + 1)
            .DefaultIfEmpty(0)
            .Max();
        int count = Math.Max(lent.Length, declared);
        var groups = new D3D12GroupLayout[count];
        var owned = new bool[count];
        for (int group = 0; group < count; group++)
        {
            owned[group] = group >= lent.Length || lent[group].Value == 0;
            if (owned[group])
            {
                groups[group] = D3D12GroupLayout.Of(BindingsOf(used, group), null);
                continue;
            }

            groups[group] = layouts[lent[group]];
            GroupRules.CheckLent(groups[group].Entries, used.Select(shader => (shader.Name, shader.Layout)), group);
        }

        return (groups, owned);
    }

    // A table for each array without a size the shaders read, which the layout files can't place, as they give these
    // no count: the renderer's texture table, the material's texture arrays, and arrays such as the particles' textures.
    private static (int, bool, bool)[] Unsized(D3D12Signature signature, D3D12Shader[] used) =>
        used.SelectMany(shader => shader.Uses)
            .Where(use => use.Upper == uint.MaxValue &&(use.Kind == SamplerKind || !use.Writes))
            .DistinctBy(use => (use.Kind == SamplerKind, use.Space, use.Lower))
            .Select(use =>
            {
                bool samplers = use.Kind == SamplerKind;
                var type = samplers ? DescriptorRangeType.Sampler : DescriptorRangeType.Srv;
                return (signature.Unsized(use.Space, use.Lower, type), samplers, use.Space == ArraysSpace);
            })
            .ToArray();

    // Every binding the shaders declare in group, once each.
    private static IEnumerable<(int Binding, ResourceKind Kind, int Count)> BindingsOf(D3D12Shader[] used, int group) =>
        used.SelectMany(shader => shader.Layout.Bindings)
            .Where(named => named.Binding.Group == group)
            .Select(named => (named.Binding.Binding, named.Binding.Kind, named.Binding.Count))
            .DistinctBy(binding => binding.Binding);
}

/// <summary>A root signature being put together, one parameter at a time, and what it costs in words.</summary>
internal sealed unsafe class D3D12Signature(D3D12Shader[] used, D3D12GroupLayout[] groups)
{
    private readonly List<RootParameter> _parameters = [];
    private readonly List<DescriptorRange[]> _ranges = [];

    public int Words { get; private set; }

    /// <summary>
    /// The table of group's buffer and image views, or of its samplers, as a parameter, or -1 when it has none. A storage
    /// binding's range is its written half when one of the shaders writes it.
    /// </summary>
    public int Table(int group, bool resources)
    {
        var ranges = groups[group].Slots
            .Where(slot => resources ? slot.Resource >= 0 : slot.Sampler >= 0)
            .Select(slot => RangeOf(group, slot, resources))
            .ToArray();
        return ranges.Length == 0 ? -1 : Add(ranges);
    }

    /// <summary>A table of the array without a size at <paramref name="register"/> of <paramref name="space"/>, as views or samplers.</summary>
    public int Unsized(uint space, uint register, DescriptorRangeType type) => Add([new DescriptorRange
    {
        RangeType = type,
        NumDescriptors = uint.MaxValue,
        BaseShaderRegister = register,
        RegisterSpace = space,
        OffsetInDescriptorsFromTableStart = 0,
    }]);

    /// <summary>Root constants of <paramref name="words"/> at <c>register(b<paramref name="register"/>, space15)</c>.</summary>
    public int Constants(uint register, int words)
    {
        var parameter = new RootParameter { ParameterType = RootParameterType.Type32BitConstants, ShaderVisibility = ShaderVisibility.All };
        parameter.Anonymous.Constants = new RootConstants { ShaderRegister = register, RegisterSpace = 15, Num32BitValues = (uint)words };
        _parameters.Add(parameter);
        _ranges.Add([]);
        Words += words;
        return _parameters.Count - 1;
    }

    public ComPtr<ID3D12RootSignature> Make(Silk.NET.Direct3D12.D3D12 api, ComPtr<ID3D12Device> device, bool graphics, string name)
    {
        var handles = new List<System.Runtime.InteropServices.GCHandle>();
        try
        {
            var parameters = _parameters.ToArray();
            for (int i = 0; i < parameters.Length; i++)
            {
                if (_ranges[i].Length == 0)
                {
                    continue;
                }

                var handle = System.Runtime.InteropServices.GCHandle.Alloc(_ranges[i], System.Runtime.InteropServices.GCHandleType.Pinned);
                handles.Add(handle);
                parameters[i].Anonymous.DescriptorTable = new RootDescriptorTable
                {
                    NumDescriptorRanges = (uint)_ranges[i].Length,
                    PDescriptorRanges = (DescriptorRange*)handle.AddrOfPinnedObject(),
                };
            }

            fixed (RootParameter* first = parameters)
            {
                var desc = new RootSignatureDesc
                {
                    NumParameters = (uint)parameters.Length,
                    PParameters = first,
                    Flags = graphics ? RootSignatureFlags.AllowInputAssemblerInputLayout : RootSignatureFlags.None,
                };
                return Create(api, device, desc, name);
            }
        }
        finally
        {
            foreach (var handle in handles)
            {
                handle.Free();
            }
        }
    }

    // The root signature desc describes, serialized and made; errors name name.
    private static ComPtr<ID3D12RootSignature> Create(Silk.NET.Direct3D12.D3D12 api, ComPtr<ID3D12Device> device, RootSignatureDesc desc, string name)
    {
        ID3D10Blob* blob = null;
        ID3D10Blob* error = null;
        int serialized = api.SerializeRootSignature(&desc, D3DRootSignatureVersion.Version1, &blob, &error);
        try
        {
            if (serialized < 0)
            {
                string why = error is null ? "" : ": " + new string((sbyte*)error->GetBufferPointer(), 0, (int)error->GetBufferSize()).TrimEnd('\0');
                throw new InvalidOperationException($"Direct3D 12 couldn't make the root signature of '{name}' (0x{serialized:X8}){why}");
            }

            D3D12Errors.Check(device.CreateRootSignature(0, blob->GetBufferPointer(), blob->GetBufferSize(),
                out ComPtr<ID3D12RootSignature> root), $"make the root signature of '{name}'");
            return root;
        }
        finally
        {
            if (blob is not null)
            {
                blob->Release();
            }

            if (error is not null)
            {
                error->Release();
            }
        }
    }

    // The range of slot in group's table of views, or of samplers when not resources.
    private DescriptorRange RangeOf(int group, D3D12Slot slot, bool resources)
    {
        var range = new DescriptorRange
        {
            NumDescriptors = (uint)slot.Count,
            BaseShaderRegister = (uint)slot.Binding,
            RegisterSpace = (uint)group,
        };
        if (!resources)
        {
            range.RangeType = DescriptorRangeType.Sampler;
            range.OffsetInDescriptorsFromTableStart = (uint)slot.Sampler;
            return range;
        }

        bool written = slot.Stored && used.Any(shader => shader.Writes((uint)group, (uint)slot.Binding));
        range.RangeType = slot.Kind == ResourceKind.UniformBuffer ? DescriptorRangeType.Cbv
            : written ? DescriptorRangeType.Uav : DescriptorRangeType.Srv;
        range.OffsetInDescriptorsFromTableStart = (uint)(written ? slot.Resource + slot.Count : slot.Resource);
        return range;
    }

    private int Add(DescriptorRange[] ranges)
    {
        _parameters.Add(new RootParameter { ParameterType = RootParameterType.TypeDescriptorTable, ShaderVisibility = ShaderVisibility.All });
        _ranges.Add(ranges);
        Words += 1;
        return _parameters.Count - 1;
    }
}
