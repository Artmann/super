namespace Rendition.Gpu.Tests;

/// <summary>
/// A GPU device with no GPU behind it, as the browser's is to the renderer: it hands out ids, keeps the binds of each
/// bind group and the words of the last frame submitted, and draws nothing. It shows the renderer reaches nothing of
/// Vulkan's when it runs on another backend.
/// </summary>
internal sealed class CountingGpu : GpuDevice
{
    private readonly Dictionary<int, byte[]> _buffers = [];
    private int _nextId;

    public CountingGpu()
        : base(new GpuAbilities(new GpuInfo("Counting GPU", GpuKind.Unknown, 0, false), "a counting GPU can't trace rays",
            Multiview: false, StoresHalfFloats: true, MaterialTable: false))
    {
        Queue = new CountingQueue();
    }

    /// <summary>The binds each bind group was made with.</summary>
    public Dictionary<BindGroupId, Bind[]> Groups { get; } = [];

    /// <summary>The textures each view was made of.</summary>
    public Dictionary<ViewId, TextureId> Views { get; } = [];

    /// <summary>The words of the last frame submitted.</summary>
    public int[] LastFrame => ((CountingQueue)Queue).LastFrame;

    /// <summary>A surface of this size, which counts the frames presented to it.</summary>
    public CountingSurface CreateSurface(int width, int height) => new(this, width, height);

    /// <summary>The commands in <paramref name="words"/>, read the way a backend plays them.</summary>
    public static List<Command> Commands(ReadOnlySpan<int> words)
    {
        var commands = new List<Command>();
        int at = 0;
        while (at < words.Length)
        {
            var command = (Command)words[at];
            commands.Add(command);
            at += Length(command, words[at..]);
        }

        return commands;
    }

    // How many words the command at the start of words takes, as CommandList writes them.
    private static int Length(Command command, ReadOnlySpan<int> words) => command switch
    {
        Command.BeginRenderPass => 2 + words[1] * 6 + 4,
        Command.EndPass or Command.BeginComputePass => 1,
        Command.SetPipeline => 2,
        Command.SetBindGroup or Command.SetIndexBuffer or Command.DrawIndirect or Command.WriteTimestamp => 3,
        Command.SetConstants => 3 + (words[2] + 3) / 4,
        Command.SetVertexBuffer or Command.Dispatch or Command.ClearBuffer => 4,
        Command.Draw or Command.SetViewport or Command.SetScissor => 5,
        Command.DrawIndexed or Command.CopyBuffer => 6,
        Command.CopyTextureToBuffer => 12,
        Command.CopyTextureToTexture => 14,
        _ => throw new NotSupportedException($"The counting GPU can't read {command}."),
    };

    public int NextId() => ++_nextId;

    public override TextureId CreateTexture(in TextureDescription description) => new(NextId());

    public override ViewId CreateView(TextureId texture, in ViewDescription description)
    {
        var view = new ViewId(NextId());
        Views[view] = texture;
        return view;
    }

    public override void Destroy(TextureId texture)
    {
    }

    public override void WriteTexture(TextureId texture, in TextureWrite write, ReadOnlySpan<byte> bytes)
    {
    }

    public override BufferId CreateBuffer(in BufferDescription description)
    {
        var buffer = new BufferId(NextId());
        _buffers[buffer.Value] = new byte[description.Size];
        return buffer;
    }

    public override void WriteBuffer(BufferId buffer, long offset, ReadOnlySpan<byte> bytes) =>
        bytes.CopyTo(_buffers[buffer.Value].AsSpan((int)offset));

    public override void Destroy(BufferId buffer) => _buffers.Remove(buffer.Value);

    public override Span<byte> Mapped(BufferId buffer) => _buffers[buffer.Value];

    public override void MarkWritten(BufferId buffer, long offset, long length)
    {
    }

    public override bool Read(BufferId buffer, Span<byte> bytes) => false;

    public override SamplerId CreateSampler(in SamplerDescription description) => new(NextId());

    public override ShaderId CreateShader(string name) => new(NextId());

    public override ShaderId CreateShader(byte[] code, ShaderStages stage, string? name = null) => new(NextId());

    public override PipelineId CreateRenderPipeline(in RenderPipelineDescription description) => new(NextId());

    public override PipelineId CreateComputePipeline(in ComputePipelineDescription description) => new(NextId());

    public override BindGroupId CreateBindGroup(PipelineId pipeline, int group, ReadOnlySpan<Bind> binds) => Keep(binds);

    public override GroupLayoutId CreateGroupLayout(ReadOnlySpan<GroupEntry> entries) => new(NextId());

    public override BindGroupId CreateBindGroup(GroupLayoutId layout, ReadOnlySpan<Bind> binds) => Keep(binds);

    public override void Destroy(GroupLayoutId layout)
    {
    }

    public override QuerySetId CreateQuerySet(int count) => default;

    public override bool Read(QuerySetId set, Span<ulong> nanoseconds) => false;

    public override void Destroy(QuerySetId set)
    {
    }

    public override void Destroy(PipelineId pipeline)
    {
    }

    public override void Destroy(BindGroupId bindGroup) => Groups.Remove(bindGroup);

    public override void Dispose()
    {
    }

    private BindGroupId Keep(ReadOnlySpan<Bind> binds)
    {
        var group = new BindGroupId(NextId());
        Groups[group] = binds.ToArray();
        return group;
    }

    private sealed class CountingQueue : GpuQueue
    {
        private readonly CommandList _frame = new();

        public int[] LastFrame { get; private set; } = [];

        public override void WaitIdle()
        {
        }

        public override void SubmitNow(Action<CommandList> record) => record(new CommandList());

        public override void Flush()
        {
        }

        public override void DropWrites(TextureId texture)
        {
        }

        public override void DropWrites(BufferId buffer)
        {
        }

        public override void WaitFrame(int slot)
        {
        }

        public override CommandList BeginFrame(int slot, List<IDisposable> retire)
        {
            _frame.Reset();
            return _frame;
        }

        public override void SubmitFrame(int slot, List<IDisposable> retire, GpuSurface surface)
        {
            LastFrame = _frame.Words.ToArray();
            foreach (var retired in retire)
            {
                retired.Dispose();
            }

            retire.Clear();
        }
    }
}

/// <summary>A surface of a <see cref="CountingGpu"/>, which counts what is presented to it.</summary>
internal sealed class CountingSurface(CountingGpu gpu, int width, int height) : GpuSurface
{
    private readonly ViewId _image = new(gpu.NextId());

    public int Presented { get; private set; }

    public override GpuFormat Format => GpuFormat.Bgra8UnormSrgb;

    public override int Width => width;

    public override int Height => height;

    public override void Configure(int width, int height, bool vsync)
    {
    }

    public override bool Acquire(int frame, out ViewId image)
    {
        image = _image;
        return true;
    }

    public override void Begin(CommandList list)
    {
    }

    public override void End(CommandList list)
    {
    }

    public override bool Present()
    {
        Presented++;
        return true;
    }

    public override void Collect(int frame)
    {
    }

    public override void Dispose()
    {
    }
}
