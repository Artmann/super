using Silk.NET.Core.Native;
using Silk.NET.Vulkan;

namespace Rendition.Vulkan;

/// <summary>What differs between the renderer's graphics pipelines.</summary>
internal ref struct PipelineDescription
{
    public string VertexShader;

    /// <summary>Null for a pass that only writes depth, which lets the GPU skip shading.</summary>
    public string? FragmentShader;

    /// <summary>
    /// Compiled code to use instead of <see cref="FragmentShader"/>, and the file it came from, as shaders are named,
    /// such as <c>terrain.frag</c>, when it has one. Live shader reload reads the code from there again when that
    /// file changes.
    /// </summary>
    public (byte[] Bytes, string? Name)? FragmentCode;

    /// <summary>Compiled code to use instead of the file <see cref="VertexShader"/> names, as for <see cref="FragmentCode"/>.</summary>
    public (byte[] Bytes, string? Name)? VertexCode;
    public PipelineLayout Layout;
    public ReadOnlySpan<Format> ColorFormats;
    public Format DepthFormat;
    public ReadOnlySpan<VertexInputBindingDescription> VertexBindings;
    public ReadOnlySpan<VertexInputAttributeDescription> VertexAttributes;
    public bool TwoSided;

    /// <summary>Blends premultiplied colour and leaves depth alone.</summary>
    public bool Transparent;

    /// <summary>
    /// Runs inside a pass with a depth attachment but neither tests nor writes it, nor
    /// culls, for camera-facing squares that read depth themselves.
    /// </summary>
    public bool IgnoreDepth;

    /// <summary>One blend state per colour target, in place of the ones <see cref="Transparent"/> picks.</summary>
    public ReadOnlySpan<PipelineColorBlendAttachmentState> Blends;

    /// <summary>Which faces to leave out, in place of the usual choice.</summary>
    public CullModeFlags? CullMode;

    /// <summary>Which layers one draw renders to at once, through multiview, with 0 for a single one.</summary>
    public uint ViewMask;

    /// <summary>Samples a pixel of the targets has. Left unset, one.</summary>
    public SampleCountFlags Samples;

    /// <summary>
    /// Counts a pixel as covered when any part of a triangle touches it, by VK_EXT_conservative_rasterization's
    /// overestimation. Only where <see cref="DeviceAbilities.ConservativeRasterization"/> is true.
    /// </summary>
    public bool Conservative;

    /// <summary>
    /// Builds a surface shader for materials without holes: its CUT_OUTS specialization constant (constant_id 0, in
    /// surface.glsl) is false, so it never discards and the GPU can reject hidden pixels before shading them.
    /// </summary>
    public bool Solid;

    /// <summary>
    /// For surfaces whose depth is already in the depth image: draws only the pixels at exactly that depth, and
    /// writes no depth of its own. So each pixel is shaded once, by the surface that shows.
    /// </summary>
    public bool DepthDrawn;

    /// <summary>The states the GPU layer gives, in place of what the fields above pick.</summary>
    public GivenStates? Given;
}

/// <summary>
/// What the GPU layer sets itself. <paramref name="Constants"/> are the specialization constants of both stages, where
/// value i is for constant_id i, in place of the fragment stage's one that <see cref="PipelineDescription.Solid"/>
/// sets; empty keeps every shader default. <paramref name="Depth"/> is how the depth test compares and whether it
/// writes, in place of what <see cref="PipelineDescription.DepthDrawn"/> and
/// <see cref="PipelineDescription.Transparent"/> pick.
/// </summary>
internal readonly record struct GivenStates(uint[] Constants, (CompareOp Compare, bool Write)? Depth, bool Lines = false);

/// <summary>
/// A pipeline, used wherever its handle is, which another thread may still be building: see
/// <see cref="Gpu.BackgroundBuild{T}"/>. With <see cref="RendererOptions.LiveShaders"/> it also remembers how it
/// was made, so <see cref="PipelineFactory.Reload"/> can build it again from changed shaders and swap the handle.
/// So keep this object, never a copy of <see cref="Handle"/>, and end it with <see cref="Destroy"/> before its layout.
/// Its owner is the device it was made on and the set of live pipelines it leaves when destroyed, null without live shaders.
/// </summary>
internal sealed class LivePipeline(
    (Vk Api, Device Device, HashSet<LivePipeline>? Live) owner,
    Gpu.BackgroundBuild<Pipeline> build,
    Func<Pipeline>? rebuild,
    string[] shaders)
{
    private Gpu.BackgroundBuild<Pipeline> _build = build;

    /// <summary>The pipeline, once it is built. Throws, naming its shaders, when it couldn't be.</summary>
    public Pipeline Handle => _build.Result;

    public static implicit operator Pipeline(LivePipeline pipeline) => pipeline.Handle;

    public bool Uses(IReadOnlySet<string> changed) => shaders.Any(changed.Contains);

    /// <summary>
    /// Builds the pipeline again and returns the old handle, which the caller destroys once the GPU is idle. It is null
    /// when the first build failed or hadn't started.
    /// </summary>
    public Pipeline Rebuild()
    {
        var built = Gpu.BackgroundBuild<Pipeline>.Done(rebuild!());
        var old = _build.Drop();
        _build = built;
        return old;
    }

    public unsafe void Destroy()
    {
        owner.Live?.Remove(this);
        owner.Api.DestroyPipeline(owner.Device, _build.Drop(), null);
    }
}

internal static unsafe class PipelineFactory
{
    /// <summary>
    /// Starts building a pipeline on another thread and returns at once. The layout must outlive the pipeline. The
    /// shaders are read here, so a missing one throws here, and saving one doesn't disturb a build that waits.
    /// </summary>
    public static LivePipeline Create(VulkanContext context, in PipelineDescription description)
    {
        if (description.Conservative && !context.Abilities.ConservativeRasterization)
        {
            throw new InvalidOperationException("Conservative rasterization needs VK_EXT_conservative_rasterization, which this device lacks.");
        }

        var kept = Keep(description);
        string? fragment = description.FragmentCode is { } code ? code.Name : description.FragmentShader;
        string[] shaders = fragment is null ? [description.VertexShader] : [description.VertexShader, fragment];
        return Start(context, shaders, () => Build(context, kept.Restore(reread: false)), () => Build(context, kept.Restore(reread: true)));
    }

    // Hands the build to the threads that build pipelines, and lists the pipeline when shaders are live.
    private static LivePipeline Start(VulkanContext context, string[] shaders, Func<Pipeline> build, Func<Pipeline> rebuild)
    {
        var started = new Gpu.BackgroundBuild<Pipeline>($"the pipeline of {string.Join(" and ", shaders)}", build);
        context.Pipelines.Builds.Add(started.Run);
        var live = context.Pipelines.Live;
        var pipeline = new LivePipeline((context.Api, context.Device, live), started, live is null ? null : rebuild, shaders);
        live?.Add(pipeline);
        return pipeline;
    }

    // The description's spans don't outlive the call, so what they hold is copied for the build.
    private static KeptDescription Keep(in PipelineDescription description) => new()
    {
        Code = (description.FragmentCode ?? (description.FragmentShader is { } fragment ? (ReadShader(fragment), fragment) : null),
            description.VertexCode ?? (ReadShader(description.VertexShader), description.VertexShader), description.VertexCode is not null),
        Layout = description.Layout,
        ColorFormats = description.ColorFormats.ToArray(),
        DepthFormat = description.DepthFormat,
        VertexBindings = description.VertexBindings.ToArray(),
        VertexAttributes = description.VertexAttributes.ToArray(),
        Blends = description.Blends.ToArray(),
        TwoSided = description.TwoSided,
        Transparent = description.Transparent,
        IgnoreDepth = description.IgnoreDepth,
        CullMode = description.CullMode,
        ViewMask = description.ViewMask,
        Samples = description.Samples,
        Conservative = description.Conservative,
        Solid = description.Solid,
        DepthDrawn = description.DepthDrawn,
        Given = description.Given,
    };

    /// <summary>A <see cref="PipelineDescription"/> that can be kept, with its shaders' code, to build its pipeline later.</summary>
    private sealed class KeptDescription
    {
        /// <summary>Both shaders' code, and whether the vertex shader's came with the description rather than from its file.</summary>
        public ((byte[] Bytes, string? Name)? Fragment, (byte[] Bytes, string? Name) Vertex, bool VertexGiven) Code;
        public PipelineLayout Layout;
        public required Format[] ColorFormats;
        public Format DepthFormat;
        public required VertexInputBindingDescription[] VertexBindings;
        public required VertexInputAttributeDescription[] VertexAttributes;
        public required PipelineColorBlendAttachmentState[] Blends;
        public bool TwoSided;
        public bool Transparent;
        public bool IgnoreDepth;
        public CullModeFlags? CullMode;
        public uint ViewMask;
        public SampleCountFlags Samples;
        public bool Conservative;
        public bool Solid;
        public bool DepthDrawn;
        public GivenStates? Given;

        /// <summary>
        /// The description again, with its shaders as code. With <paramref name="reread"/>, code that has a file is read
        /// from it as it is now.
        /// </summary>
        public PipelineDescription Restore(bool reread)
        {
            var (fragment, vertex) = reread ? (Code.Fragment is { } code ? Reread(code) : null, Reread(Code.Vertex)) : (Code.Fragment, Code.Vertex);
            return new PipelineDescription
            {
                FragmentCode = fragment,
                VertexCode = vertex,
                // Only a shader given as code may leave attributes unread.
                VertexAttributes = Gpu.Vulkan.VulkanStates.Consumed(VertexAttributes, Code.VertexGiven ? vertex.Bytes : null),
                Layout = Layout,
                ColorFormats = ColorFormats,
                DepthFormat = DepthFormat,
                VertexBindings = VertexBindings,
                Blends = Blends,
                TwoSided = TwoSided,
                Transparent = Transparent,
                IgnoreDepth = IgnoreDepth,
                CullMode = CullMode,
                ViewMask = ViewMask,
                Samples = Samples,
                Conservative = Conservative,
                Solid = Solid,
                DepthDrawn = DepthDrawn,
                Given = Given,
            };
        }
    }

    /// <summary>
    /// Builds every pipeline that uses one of these shaders again, from the compiled files as they are now, and
    /// returns how many it built. Names are as shaders are named, such as <c>lighting.frag</c>. Waits for the GPU
    /// to finish with the old pipelines, so call it between frames. Does nothing without
    /// <see cref="RendererOptions.LiveShaders"/>.
    /// </summary>
    public static int Reload(VulkanContext context, IReadOnlySet<string> changed)
    {
        if (context.Pipelines.Live is not { } live)
        {
            return 0;
        }

        // A build that throws leaves that pipeline and the ones after it as they were, and the ones before it new.
        var old = new List<Pipeline>();
        try
        {
            foreach (var pipeline in live)
            {
                if (pipeline.Uses(changed))
                {
                    old.Add(pipeline.Rebuild());
                }
            }
        }
        finally
        {
            if (old.Count > 0)
            {
                context.WaitIdle();
                foreach (var pipeline in old)
                {
                    context.Api.DestroyPipeline(context.Device, pipeline, null);
                }
            }
        }

        return old.Count;
    }

    private static Pipeline Build(VulkanContext context, in PipelineDescription description)
    {
        var (vertexModule, fragmentModule) = LoadModules(context, description);
        bool hasFragment = fragmentModule.Handle != 0;
        nint entryPoint = SilkMarshal.StringToPtr("main");

        var stages = stackalloc PipelineShaderStageCreateInfo[2];
        stages[0] = ShaderStep(ShaderStageFlags.VertexBit, vertexModule, entryPoint);
        stages[1] = ShaderStep(ShaderStageFlags.FragmentBit, fragmentModule, entryPoint);

        // Without its own constants, CUT_OUTS is always given to the fragment stage: for a shader without it, it
        // changes nothing.
        uint cutOuts = Convert.ToUInt32(!description.Solid);
        ReadOnlySpan<uint> values = description.Given is { } given ? given.Constants : new ReadOnlySpan<uint>(&cutOuts, 1);
        var entries = stackalloc SpecializationMapEntry[Math.Max(values.Length, 1)];
        for (int i = 0; i < values.Length; i++)
        {
            entries[i] = new SpecializationMapEntry((uint)i, (uint)(i * sizeof(uint)), sizeof(uint));
        }

        fixed (uint* data = values)
        {
            var specialization = new SpecializationInfo
            {
                MapEntryCount = (uint)values.Length,
                PMapEntries = entries,
                DataSize = (nuint)(values.Length * sizeof(uint)),
                PData = data,
            };
            stages[1].PSpecializationInfo = &specialization;
            if (description.Given is not null)
            {
                stages[0].PSpecializationInfo = &specialization;
            }

            var pipeline = CreateGraphics(context, description, stages, hasFragment ? 2u : 1u);
            Free(context, entryPoint, vertexModule, fragmentModule);
            return pipeline;
        }
    }

    // What building needed and the pipeline doesn't.
    private static void Free(VulkanContext context, nint entryPoint, ShaderModule vertex, ShaderModule fragment)
    {
        SilkMarshal.Free(entryPoint);
        context.Api.DestroyShaderModule(context.Device, vertex, null);
        if (fragment.Handle != 0)
        {
            context.Api.DestroyShaderModule(context.Device, fragment, null);
        }
    }

    // Code that has a file, read from it again.
    private static (byte[] Bytes, string? Name) Reread((byte[] Bytes, string? Name) code) =>
        code.Name is { } name ? (ReadShader(name), name) : code;

    // The two stages' modules, from the code KeptDescription read. No fragment module (a null handle) for a pass that
    // only writes depth.
    private static (ShaderModule Vertex, ShaderModule Fragment) LoadModules(VulkanContext context, in PipelineDescription description)
    {
        var vertex = CreateModule(context, description.VertexCode!.Value.Bytes);
        return (vertex, description.FragmentCode is { } code ? CreateModule(context, code.Bytes) : default);
    }

    // Made through the constructor, whose stage argument doesn't read as the name of a type to Roe.
    private static PipelineShaderStageCreateInfo ShaderStep(ShaderStageFlags stage, ShaderModule module, nint entryPoint) =>
        new(stage: stage, module: module, pName: (byte*)entryPoint);

    // How the description's triangles become pixels, and how those pixels land in the depth and colour targets.
    private static Pipeline CreateGraphics(
        VulkanContext context, in PipelineDescription description, PipelineShaderStageCreateInfo* stages, uint stageCount)
    {
        bool hasDepth = description.DepthFormat != Format.Undefined && !description.IgnoreDepth;
        var conservative = new PipelineRasterizationConservativeStateCreateInfoEXT
        {
            SType = StructureType.PipelineRasterizationConservativeStateCreateInfoExt,
            ConservativeRasterizationMode = ConservativeRasterizationModeEXT.OverestimateExt,
        };
        var rasterizer = Rasterizer(context, description, hasDepth, &conservative);
        var multisample = new PipelineMultisampleStateCreateInfo
        {
            SType = StructureType.PipelineMultisampleStateCreateInfo,
            RasterizationSamples = description.Samples == 0 ? SampleCountFlags.Count1Bit : description.Samples,
        };
        var depthStencil = DepthStencil(description, hasDepth);

        int colorCount = description.ColorFormats.Length;
        var blendAttachments = stackalloc PipelineColorBlendAttachmentState[colorCount];
        FillBlends(description, new Span<PipelineColorBlendAttachmentState>(blendAttachments, colorCount));
        var blend = new PipelineColorBlendStateCreateInfo
        {
            SType = StructureType.PipelineColorBlendStateCreateInfo,
            AttachmentCount = (uint)colorCount,
            PAttachments = blendAttachments,
        };

        var createInfo = new GraphicsPipelineCreateInfo
        {
            SType = StructureType.GraphicsPipelineCreateInfo,
            StageCount = stageCount,
            PStages = stages,
            PRasterizationState = &rasterizer,
            PMultisampleState = &multisample,
            PDepthStencilState = &depthStencil,
            PColorBlendState = &blend,
            Layout = description.Layout,
        };
        return CreateWithSharedState(context, description, createInfo);
    }

    private static PipelineRasterizationStateCreateInfo Rasterizer(
        VulkanContext context,
        in PipelineDescription description,
        bool hasDepth,
        PipelineRasterizationConservativeStateCreateInfoEXT* conservative)
    {
        var rasterizer = new PipelineRasterizationStateCreateInfo
        {
            SType = StructureType.PipelineRasterizationStateCreateInfo,
            PolygonMode = description.Given is { Lines: true } ? PolygonMode.Line : PolygonMode.Fill,
            CullMode = description.CullMode
                ?? (hasDepth && !description.TwoSided ? CullModeFlags.BackBit : CullModeFlags.None),
            FrontFace = FrontFace.CounterClockwise,
            LineWidth = 1f,
        };
        if (description.Conservative)
        {
            rasterizer.PNext = conservative;
        }

        return rasterizer;
    }

    // The description's vertex layout. The caller pins its spans.
    private static PipelineVertexInputStateCreateInfo VertexInput(
        in PipelineDescription description,
        VertexInputBindingDescription* bindings,
        VertexInputAttributeDescription* attributes) => new()
    {
        SType = StructureType.PipelineVertexInputStateCreateInfo,
        VertexBindingDescriptionCount = (uint)description.VertexBindings.Length,
        PVertexBindingDescriptions = bindings,
        VertexAttributeDescriptionCount = (uint)description.VertexAttributes.Length,
        PVertexAttributeDescriptions = attributes,
    };

    // Reversed-Z: nearer surfaces have larger depth.
    private static PipelineDepthStencilStateCreateInfo DepthStencil(in PipelineDescription description, bool hasDepth)
    {
        var given = description.Given?.Depth;
        return new PipelineDepthStencilStateCreateInfo
        {
            SType = StructureType.PipelineDepthStencilStateCreateInfo,
            DepthTestEnable = hasDepth,
            DepthWriteEnable = hasDepth && (given?.Write ?? (!description.Transparent && !description.DepthDrawn)),
            DepthCompareOp = given?.Compare ?? (description.DepthDrawn ? CompareOp.Equal : CompareOp.Greater),
        };
    }

    // The description's own blend states, or else premultiplied blending when it is transparent and none when not.
    private static void FillBlends(in PipelineDescription description, Span<PipelineColorBlendAttachmentState> blends)
    {
        for (int i = 0; i < blends.Length; i++)
        {
            if (!description.Blends.IsEmpty)
            {
                blends[i] = description.Blends[i];
                continue;
            }

            blends[i] = new PipelineColorBlendAttachmentState
            {
                BlendEnable = description.Transparent,
                SrcColorBlendFactor = BlendFactor.One,
                DstColorBlendFactor = BlendFactor.OneMinusSrcAlpha,
                ColorBlendOp = BlendOp.Add,
                SrcAlphaBlendFactor = BlendFactor.One,
                DstAlphaBlendFactor = BlendFactor.OneMinusSrcAlpha,
                AlphaBlendOp = BlendOp.Add,
                ColorWriteMask = ColorComponentFlags.RBit | ColorComponentFlags.GBit
                    | ColorComponentFlags.BBit | ColorComponentFlags.ABit,
            };
        }
    }

    // Adds what every graphics pipeline shares (triangle lists, one viewport and scissor set while drawing) and the
    // description's vertex layout and target formats, then creates the pipeline.
    private static Pipeline CreateWithSharedState(
        VulkanContext context, in PipelineDescription description, GraphicsPipelineCreateInfo createInfo)
    {
        var inputAssembly = new PipelineInputAssemblyStateCreateInfo(topology: PrimitiveTopology.TriangleList);
        var viewport = new PipelineViewportStateCreateInfo(viewportCount: 1, scissorCount: 1);
        var dynamicStates = stackalloc DynamicState[] { DynamicState.Viewport, DynamicState.Scissor };
        var dynamicState = new PipelineDynamicStateCreateInfo
        {
            SType = StructureType.PipelineDynamicStateCreateInfo,
            DynamicStateCount = 2,
            PDynamicStates = dynamicStates,
        };
        createInfo.PInputAssemblyState = &inputAssembly;
        createInfo.PViewportState = &viewport;
        createInfo.PDynamicState = &dynamicState;

        Pipeline pipeline;
        fixed (Format* colorFormats = description.ColorFormats)
        fixed (VertexInputBindingDescription* bindings = description.VertexBindings)
        fixed (VertexInputAttributeDescription* attributes = description.VertexAttributes)
        {
            var vertexInput = VertexInput(description, bindings, attributes);
            var rendering = new PipelineRenderingCreateInfo
            {
                SType = StructureType.PipelineRenderingCreateInfo,
                ViewMask = description.ViewMask,
                ColorAttachmentCount = (uint)description.ColorFormats.Length,
                PColorAttachmentFormats = colorFormats,
                DepthAttachmentFormat = description.DepthFormat,
            };
            createInfo.PNext = &rendering;
            createInfo.PVertexInputState = &vertexInput;
            context.Api.CreateGraphicsPipelines(context.Device, context.Pipelines.Handle, 1, &createInfo, null, &pipeline).Check();
        }

        return pipeline;
    }

    /// <summary>Starts building a compute pipeline, as <see cref="Create"/> does.</summary>
    public static LivePipeline CreateCompute(VulkanContext context, string shader, PipelineLayout layout)
    {
        byte[] code = ReadShader(shader);
        return Start(context, [shader], () => BuildCompute(context, code, layout), () => BuildCompute(context, ReadShader(shader), layout));
    }

    private static Pipeline BuildCompute(VulkanContext context, byte[] code, PipelineLayout layout)
    {
        var api = context.Api;
        var module = CreateModule(context, code);
        nint entryPoint = SilkMarshal.StringToPtr("main");
        // Made through the constructor, whose stage argument doesn't read as the name of a type to Roe.
        var createInfo = new ComputePipelineCreateInfo(
            stage: ShaderStep(ShaderStageFlags.ComputeBit, module, entryPoint),
            layout: layout);

        Pipeline pipeline;
        api.CreateComputePipelines(context.Device, context.Pipelines.Handle, 1, &createInfo, null, &pipeline).Check();
        SilkMarshal.Free(entryPoint);
        api.DestroyShaderModule(context.Device, module, null);
        return pipeline;
    }

    private static byte[] ReadShader(string name) =>
        File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "shaders", name + ".spv"));

    private static ShaderModule CreateModule(VulkanContext context, byte[] code)
    {
        fixed (byte* ptr = code)
        {
            var createInfo = new ShaderModuleCreateInfo
            {
                SType = StructureType.ShaderModuleCreateInfo,
                CodeSize = (nuint)code.Length,
                PCode = (uint*)ptr,
            };
            context.Api.CreateShaderModule(context.Device, &createInfo, null, out var module).Check();
            return module;
        }
    }
}
