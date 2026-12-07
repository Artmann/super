using System.Buffers.Binary;
using System.Text;

namespace Rendition.Gpu;

/// <summary>What a shader binding holds, which decides the kind of resource bound to it.</summary>
internal enum ResourceKind
{
    UniformBuffer,
    StorageBuffer,
    SampledImage,
    StorageImage,
    Sampler,
    ImageWithSampler,
    Structure,
}

/// <summary>
/// Where a shader expects one resource: its group (descriptor set) and binding number, what kind it is,
/// and how many there are. A <see cref="Count"/> of 0 is an array without a size.
/// </summary>
internal readonly record struct ShaderBinding(int Group, int Binding, ResourceKind Kind, int Count);

/// <summary>
/// Where one member of a block of constants starts, in bytes, and how far apart its elements are when it is an array, or 0
/// when it isn't.
/// </summary>
internal readonly record struct BlockMember(int Offset, int Stride)
{
    public override string ToString() => Stride == 0 ? $"{Offset}" : $"{Offset} (every {Stride})";
}

/// <summary>A binding with the name the shader gives it.</summary>
internal readonly record struct NamedBinding(string Name, ShaderBinding Binding);

/// <summary>
/// The bindings of one compiled shader, by name, read from SPIR-V that keeps its names: the
/// <c>.layout.spv</c> files Shaders.targets writes beside each optimized <c>.spv</c>.
/// </summary>
internal sealed class ShaderLayout
{
    /// <summary>
    /// The group a web shader reads its constants from, at binding 0, since WebGPU has no push constants. It is the last of
    /// the four WebGPU has; see constants.glsl.
    /// </summary>
    public const int WebConstantsGroup = 3;

    private readonly Dictionary<string, ShaderBinding> _byName;
    private readonly Dictionary<(int Group, int Binding), BlockMember[]> _blocks;

    private ShaderLayout(Dictionary<string, ShaderBinding> byName, Dictionary<(int, int), BlockMember[]> blocks, (int Size, BlockMember[] Members) constants, int colourTargets, int highestInput)
    {
        HighestInput = highestInput;
        _byName = byName;
        _blocks = blocks;
        ConstantsSize = constants.Size;
        ConstantsMembers = constants.Members;
        ColourTargets = colourTargets;
        Bindings = [.. byName.Select(pair => new NamedBinding(pair.Key, pair.Value))];
    }

    /// <summary>Every binding the shader declares, in no particular order.</summary>
    public IReadOnlyList<NamedBinding> Bindings { get; }

    /// <summary>How many bytes of push constants the shader reads, or 0 when it reads none.</summary>
    public int ConstantsSize { get; }

    /// <summary>Each member of the push constants, in order, or none when the shader reads none.</summary>
    public IReadOnlyList<BlockMember> ConstantsMembers { get; }

    /// <summary>How many colour targets a fragment shader writes, or 0 for any other stage.</summary>
    public int ColourTargets { get; }

    /// <summary>
    /// The highest location a fragment shader reads an input from, or -1 for one that reads none or any other stage.
    /// A surface shader that reads from <see cref="Passes.SceneDraws.FirstChannel"/> on reads a mesh's channels.
    /// </summary>
    public int HighestInput { get; }

    public bool TryFind(string name, out ShaderBinding binding) => _byName.TryGetValue(name, out binding);

    /// <summary>Each member of the uniform buffer at <paramref name="group"/> and <paramref name="binding"/>, in order.</summary>
    public IReadOnlyList<BlockMember> MembersAt(int group, int binding) =>
        _blocks.TryGetValue((group, binding), out var members) ? members : throw new KeyNotFoundException($"The shader has no uniform buffer at group {group}, binding {binding}.");

    /// <summary>The layout of a desktop shader in the shaders folder, such as <c>tonemap.frag</c>, from its unoptimized build.</summary>
    public static ShaderLayout Load(string name) =>
        FromSpirv(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "shaders", name + ".layout.spv")));

    public static ShaderLayout FromSpirv(ReadOnlySpan<byte> spirv)
    {
        const uint Magic = 0x07230203;
        if (spirv.Length < 20 || spirv.Length % 4 != 0 || BinaryPrimitives.ReadUInt32LittleEndian(spirv) != Magic)
        {
            throw new InvalidDataException("This is not SPIR-V: it does not start with the magic number.");
        }

        var module = SpirvModule.Read(spirv);
        var byName = new Dictionary<string, ShaderBinding>();
        var blocks = new Dictionary<(int, int), BlockMember[]>();
        (int, BlockMember[]) constants = (0, []);
        foreach (var (id, pointerType) in module.Variables)
        {
            var (storage, type) = module.Pointers[pointerType];
            if (storage == SpirvModule.PushConstant)
            {
                constants = (module.SizeOf(type), module.Members(type));
                continue;
            }

            if (!module.TryFindBinding(id, out int set, out int number))
            {
                continue;
            }

            var (kind, count) = module.Describe(storage, type);
            byName[NameOf(module, (id, type), (set, number))] = new ShaderBinding(set, number, kind, count);
            if (kind == ResourceKind.UniformBuffer && count == 1)
            {
                blocks[(set, number)] = module.Members(type);
            }
        }

        return new ShaderLayout(byName, blocks, constants, module.ColourTargets(), module.HighestInput());
    }

    // A binding goes by its variable's name, or else its block's. Optimized code keeps neither, so such a binding goes
    // by where it is, which no name a shader gives can be.
    private static string NameOf(SpirvModule module, (int Variable, int Type) ids, (int Set, int Number) at)
    {
        string name = module.Names.GetValueOrDefault(ids.Variable) ?? "";
        if (name.Length == 0)
        {
            name = module.Names.GetValueOrDefault(ids.Type) ?? "";
        }

        return name.Length > 0 ? name : $"(group {at.Set}, binding {at.Number})";
    }
}

/// <summary>The parts of a SPIR-V module <see cref="ShaderLayout"/> needs: names, decorations, types and variables.</summary>
internal sealed class SpirvModule
{
    public const int Input = 1;

    public const int Output = 3;

    public const int PushConstant = 9;

    private const int StorageBuffer = 12;

    private const int ExecutionModelFragment = 4;

    private readonly Dictionary<int, int[]> _types = [];
    private readonly Dictionary<int, int> _constants = [];
    private readonly Dictionary<(int Struct, int Member), int> _offsets = [];

    // Every decoration, by what it decorates and which it is, with its value, or 0 when it has none.
    private readonly Dictionary<(int Target, int Decoration), int> _decorations = [];

    private bool _isFragment;

    public Dictionary<int, string> Names { get; } = [];

    /// <summary>Each pointer type's storage class and the type it points to.</summary>
    public Dictionary<int, (int Storage, int Type)> Pointers { get; } = [];

    /// <summary>Each global variable and its pointer type.</summary>
    public List<(int Id, int PointerType)> Variables { get; } = [];

    public static SpirvModule Read(ReadOnlySpan<byte> bytes)
    {
        var module = new SpirvModule();
        int count = bytes.Length / 4;
        var words = new int[count];
        for (int i = 0; i < count; i++)
        {
            words[i] = BinaryPrimitives.ReadInt32LittleEndian(bytes[(i * 4)..]);
        }

        // The header is five words: magic, version, generator, bound and schema.
        int at = 5;
        while (at < count)
        {
            int length = (int)((uint)words[at] >> 16);
            if (length == 0 || at + length > count)
            {
                throw new InvalidDataException($"The SPIR-V instruction at word {at} runs past the end of the module.");
            }

            module.Take(words.AsSpan(at, length));
            at += length;
        }

        return module;
    }

    /// <summary>The group and binding number a variable is decorated with, when it has both.</summary>
    public bool TryFindBinding(int variable, out int group, out int binding) =>
        _decorations.TryGetValue((variable, DecorationDescriptorSet), out group) & _decorations.TryGetValue((variable, DecorationBinding), out binding);

    /// <summary>The kind of binding a variable of <paramref name="type"/> in <paramref name="storage"/> is, and how many.</summary>
    public (ResourceKind Kind, int Count) Describe(int storage, int type)
    {
        int count = 1;
        var op = _types[type];
        if (op[0] == OpTypeArray)
        {
            count = _constants.GetValueOrDefault(op[3], 1);
            type = op[2];
        }
        else if (op[0] == OpTypeRuntimeArray)
        {
            count = 0;
            type = op[2];
        }

        return (KindOf(storage, type), count);
    }

    /// <summary>
    /// How many colour targets a fragment shader writes: its outputs at a location, counting each element of an array.
    /// The depth it may write is built in and has no location. Other stages write none.
    /// </summary>
    public int ColourTargets()
    {
        if (!_isFragment)
        {
            return 0;
        }

        int targets = 0;
        foreach (var (id, pointerType) in Variables)
        {
            var (storage, type) = Pointers[pointerType];
            if (storage == Output && _decorations.ContainsKey((id, DecorationLocation)))
            {
                var op = _types[type];
                targets += op[0] == OpTypeArray ? _constants.GetValueOrDefault(op[3], 1) : 1;
            }
        }

        return targets;
    }

    /// <summary>The locations of the inputs the module reads, in order.</summary>
    public int[] InputLocations() =>
    [
        .. Variables
            .Where(variable => Pointers[variable.PointerType].Storage == Input
                && _decorations.ContainsKey((variable.Id, DecorationLocation)))
            .Select(variable => _decorations[(variable.Id, DecorationLocation)])
            .Order(),
    ];

    /// <summary>The highest location a fragment shader reads an input from, or -1 when it reads none or isn't one.</summary>
    public int HighestInput()
    {
        int highest = -1;
        if (!_isFragment)
        {
            return highest;
        }

        foreach (var (id, pointerType) in Variables)
        {
            if (Pointers[pointerType].Storage == Input && _decorations.TryGetValue((id, DecorationLocation), out int location))
            {
                highest = Math.Max(highest, location);
            }
        }

        return highest;
    }

    private ResourceKind KindOf(int storage, int type)
    {
        var op = _types[type];
        return op[0] switch
        {
            OpTypeSampledImage => ResourceKind.ImageWithSampler,
            OpTypeSampler => ResourceKind.Sampler,
            OpTypeImage => op[7] == 2 ? ResourceKind.StorageImage : ResourceKind.SampledImage,
            OpTypeAccelerationStructure => ResourceKind.Structure,
            // Old SPIR-V marks a storage buffer as a BufferBlock in Uniform storage; newer SPIR-V uses StorageBuffer storage.
            OpTypeStruct when storage == StorageBuffer || _decorations.ContainsKey((type, DecorationBufferBlock)) => ResourceKind.StorageBuffer,
            OpTypeStruct => ResourceKind.UniformBuffer,
            _ => throw new InvalidDataException($"A binding has a type SPIR-V calls opcode {op[0]}, which the GPU layer doesn't bind."),
        };
    }

    /// <summary>Where each member of the block <paramref name="type"/> starts, and its stride when it is an array.</summary>
    public BlockMember[] Members(int type)
    {
        var op = _types[type];
        var members = new BlockMember[op.Length - 2];
        for (int member = 0; member < members.Length; member++)
        {
            members[member] = new BlockMember(_offsets.GetValueOrDefault((type, member)), _decorations.GetValueOrDefault((op[2 + member], DecorationArrayStride)));
        }

        return members;
    }

    /// <summary>How many bytes a push-constant block takes: the end of its furthest member.</summary>
    public int SizeOf(int type)
    {
        var op = _types[type];
        switch (op[0])
        {
            case OpTypeInt or OpTypeFloat:
                return op[2] / 8;
            case OpTypeVector or OpTypeMatrix:
                return op[3] * SizeOf(op[2]);
            case OpTypeArray:
                return _constants.GetValueOrDefault(op[3], 1) * SizeOf(op[2]);
            case OpTypeStruct:
                int end = 0;
                for (int member = 0; member < op.Length - 2; member++)
                {
                    int offset = _offsets.GetValueOrDefault((type, member));
                    end = Math.Max(end, offset + SizeOf(op[2 + member]));
                }

                return end;
            default:
                throw new InvalidDataException($"Push constants hold a type SPIR-V calls opcode {op[0]}, which has no size here.");
        }
    }

    private const int OpName = 5;
    private const int OpEntryPoint = 15;
    private const int OpTypeInt = 21;
    private const int OpTypeFloat = 22;
    private const int OpTypeVector = 23;
    private const int OpTypeMatrix = 24;
    private const int OpTypeImage = 25;
    private const int OpTypeSampler = 26;
    private const int OpTypeSampledImage = 27;
    private const int OpTypeArray = 28;
    private const int OpTypeRuntimeArray = 29;
    private const int OpTypeStruct = 30;
    private const int OpTypePointer = 32;
    private const int OpConstant = 43;
    private const int OpVariable = 59;
    private const int OpDecorate = 71;
    private const int OpMemberDecorate = 72;
    private const int OpTypeAccelerationStructure = 5341;

    private const int DecorationArrayStride = 6;
    private const int DecorationBufferBlock = 3;
    private const int DecorationLocation = 30;
    private const int DecorationBinding = 33;
    private const int DecorationDescriptorSet = 34;
    private const int DecorationOffset = 35;

    /// <summary>Notes one instruction. Word 0 holds its opcode in the low half; the rest are its operands.</summary>
    private void Take(ReadOnlySpan<int> instruction)
    {
        int opcode = instruction[0] & 0xFFFF;
        switch (opcode)
        {
            case OpName:
                Names[instruction[1]] = ReadString(instruction[2..]);
                break;
            case OpEntryPoint:
                _isFragment = instruction[1] == ExecutionModelFragment;
                break;
            case OpDecorate:
                _decorations[(instruction[1], instruction[2])] = instruction.Length > 3 ? instruction[3] : 0;
                break;
            case OpMemberDecorate when instruction[3] == DecorationOffset:
                _offsets[(instruction[1], instruction[2])] = instruction[4];
                break;
            default:
                Define(opcode, instruction);
                break;
        }
    }

    /// <summary>Notes an instruction that defines something: a type, a constant or a variable.</summary>
    private void Define(int opcode, ReadOnlySpan<int> instruction)
    {
        switch (opcode)
        {
            case OpTypePointer:
                Pointers[instruction[1]] = (instruction[2], instruction[3]);
                break;
            case OpConstant:
                _constants[instruction[2]] = instruction[3];
                break;
            case OpVariable when instruction[3] != 7 && instruction[3] != 6:
                // Function (7) and Private (6) variables are not bindings.
                Variables.Add((instruction[2], instruction[1]));
                break;
            case >= OpTypeInt and <= OpTypeStruct or OpTypeAccelerationStructure:
                // Keep the opcode in place of the result id, so op[0] says what the type is.
                int[] type = instruction.ToArray();
                type[0] = opcode;
                _types[instruction[1]] = type;
                break;
        }
    }

    private static string ReadString(ReadOnlySpan<int> words)
    {
        var bytes = System.Runtime.InteropServices.MemoryMarshal.AsBytes(words);
        int end = bytes.IndexOf((byte)0);
        return Encoding.UTF8.GetString(end < 0 ? bytes : bytes[..end]);
    }
}
