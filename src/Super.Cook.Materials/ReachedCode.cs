using System.Globalization;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace Super.Cook.Materials;

/// <summary>
/// Names the code a graph's run can reach, for the key its kept run is under: the methods, types and fields found by
/// following the instructions from some starting methods, through the libraries given and no further. A change to
/// anything in them that the starting methods never get to leaves the id as it is.
///
/// Calls through a base class or an interface are followed by taking every virtual method of every type reached, so the
/// id may change for a change that couldn't matter, but never the other way. Code reached only by reflection isn't
/// found, so it must be given as a start. Code outside the libraries counts by its name and its assembly's version.
/// </summary>
internal sealed class ReachedCode
{
    private const BindingFlags Declared =
        BindingFlags.DeclaredOnly | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;

    private readonly MemoryStream _bytes = new();
    private readonly BinaryWriter _writer;
    private readonly ReachedMembers _members;

    private ReachedCode(IEnumerable<Assembly> libraries)
    {
        _writer = new BinaryWriter(_bytes, Encoding.UTF8);
        _members = new ReachedMembers(libraries, _writer);
    }

    /// <summary>The id of the code <paramref name="starts"/> can reach within <paramref name="libraries"/>.</summary>
    public static string IdOf(IEnumerable<MethodBase> starts, IEnumerable<Assembly> libraries)
    {
        var code = new ReachedCode(libraries);
        foreach (var start in starts)
        {
            code._members.WriteMethod(start);
        }

        while (code._members.TryTakeNext(out var member))
        {
            code.WriteFound(member);
        }

        code._writer.Flush();
        return Convert.ToHexString(SHA256.HashData(code._bytes.ToArray()));
    }

    private void WriteFound(MemberInfo member)
    {
        switch (member)
        {
            case Type type:
                WriteTypeBody(type);
                break;
            case FieldInfo field:
                WriteFieldBody(field);
                break;
            case MethodBase method:
                WriteMethodBody(method);
                break;
        }
    }

    /// <summary>
    /// Writes a name, unless the compiler made it up, since those have a number in them that shifts. The fields that hold
    /// an array's data are written too: their names are the hash of the data, with nothing around it.
    /// </summary>
    private void WriteName(MemberInfo member)
    {
        _writer.Write(member.Name.StartsWith('<') ? "<" : member.Name);
    }

    private void WriteTypeBody(Type type)
    {
        WriteName(type);
        _writer.Write((int)type.Attributes);
        if (type.StructLayoutAttribute is { } layout)
        {
            _writer.Write(layout.Size);
            _writer.Write(layout.Pack);
        }

        if (type.BaseType is { } parent)
        {
            _members.WriteType(parent);
        }

        var interfaces = type.GetInterfaces();
        _members.WriteTypes([.. interfaces.OrderBy(face => face.FullName ?? face.Name, StringComparer.Ordinal)]);

        // An enum's names and values too, since an enum can be written as text.
        foreach (var field in type.GetFields(Declared).Where(field => !field.IsStatic || type.IsEnum).OrderBy(field => field.MetadataToken))
        {
            _members.WriteField(field);
        }

        WriteMethodsRunUnseen(type, interfaces);
    }

    // The methods that can run without an instruction that names them.
    private void WriteMethodsRunUnseen(Type type, Type[] interfaces)
    {
        // A static method can stand in for one an interface declares, with nothing on it to say so.
        bool staticsMatter = interfaces.Any(face => face.GetMethods(Declared).Any(method => method.IsStatic && method.IsVirtual));
        foreach (var method in type.GetMethods(Declared).OrderBy(method => method.MetadataToken))
        {
            if (method.IsVirtual || (staticsMatter && method.IsStatic))
            {
                _members.WriteMethod(method);
            }
        }

        // Runs at the first use of the type. Otherwise it only sets static fields, and reaching one of those finds it.
        if (!type.Attributes.HasFlag(TypeAttributes.BeforeFieldInit) && type.TypeInitializer is { } initializer)
        {
            _members.WriteMethod(initializer);
        }
    }

    private void WriteFieldBody(FieldInfo field)
    {
        WriteName(field);
        _writer.Write((int)field.Attributes);
        _members.WriteType(field.FieldType);
        if (field.IsLiteral)
        {
            _writer.Write(Convert.ToString(field.GetRawConstantValue(), CultureInfo.InvariantCulture) ?? "");
        }
        else if (field.IsStatic && field.DeclaringType!.TypeInitializer is { } initializer)
        {
            _members.WriteMethod(initializer);
        }

        if (field.GetCustomAttribute<FieldOffsetAttribute>() is { } offset)
        {
            _writer.Write(offset.Value);
        }
    }

    private void WriteMethodBody(MethodBase method)
    {
        WriteName(method);
        _writer.Write((int)method.Attributes);
        _members.WriteSignature(method);
        if (method.GetMethodBody() is not { } body)
        {
            return;
        }

        _writer.Write(body.InitLocals);
        foreach (var local in body.LocalVariables)
        {
            _writer.Write(local.IsPinned);
            _members.WriteType(local.LocalType);
        }

        foreach (var clause in body.ExceptionHandlingClauses)
        {
            _writer.Write((int)clause.Flags);
            _writer.Write(clause.TryOffset);
            _writer.Write(clause.TryLength);
            _writer.Write(clause.HandlerOffset);
            _writer.Write(clause.HandlerLength);
            if (clause.Flags == ExceptionHandlingClauseOptions.Filter)
            {
                _writer.Write(clause.FilterOffset);
            }
            else if (clause.Flags == ExceptionHandlingClauseOptions.Clause && clause.CatchType is { } caught)
            {
                _members.WriteType(caught);
            }
        }

        WriteInstructions(method, body.GetILAsByteArray() ?? []);
    }

    private void WriteInstructions(MethodBase method, byte[] code)
    {
        Type[] typeArguments = method.DeclaringType!.GetGenericArguments();
        Type[] methodArguments = method.IsGenericMethod ? method.GetGenericArguments() : [];
        foreach (var (instruction, at, length) in Instructions.In(code))
        {
            _writer.Write(instruction.Value);
            if (instruction.OperandType is OperandType.InlineMethod or OperandType.InlineField or OperandType.InlineType or OperandType.InlineTok)
            {
                _members.WriteMember(method.Module.ResolveMember(BitConverter.ToInt32(code, at), typeArguments, methodArguments)!);
            }
            else if (instruction.OperandType == OperandType.InlineString)
            {
                _writer.Write(method.Module.ResolveString(BitConverter.ToInt32(code, at)));
            }
            else
            {
                _writer.Write(code, at, length);
                if (instruction.OperandType == OperandType.InlineSig)
                {
                    // A call through a function pointer names its signature by number alone, so any change to the library counts.
                    _writer.Write(CodeId.Of(method.Module.Assembly).ToByteArray());
                }
            }
        }
    }
}
