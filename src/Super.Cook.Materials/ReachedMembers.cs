using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Reflection;

namespace Super.Cook.Materials;

/// <summary>
/// Writes references to types, methods and fields for <see cref="ReachedCode"/>, and keeps the ones from the libraries
/// to be written out in full later, once each.
/// </summary>
internal sealed class ReachedMembers(IEnumerable<Assembly> libraries, BinaryWriter writer)
{
    private readonly HashSet<Assembly> _libraries = [.. libraries];
    private readonly BinaryWriter _writer = writer;

    // Members are written as the order they were found in. The compiler numbers its own classes and methods, and
    // metadata tokens count from the top of the file, so both shift when an unrelated method is added above.
    private readonly Dictionary<MemberInfo, int> _found = [];
    private readonly Queue<MemberInfo> _pending = [];

    /// <summary>The next member that was found and hasn't been written out in full.</summary>
    public bool TryTakeNext([NotNullWhen(true)] out MemberInfo? member) => _pending.TryDequeue(out member);

    public void WriteMember(MemberInfo member)
    {
        switch (member)
        {
            case Type type:
                WriteType(type);
                break;
            case FieldInfo field:
                WriteField(field);
                break;
            case MethodBase method:
                WriteMethod(method);
                break;
        }
    }

    // A reference to a member of the libraries, which is written out in full later, once.
    private void WriteReference(MemberInfo definition)
    {
        if (!_found.TryGetValue(definition, out int index))
        {
            index = _found.Count;
            _found.Add(definition, index);
            _pending.Enqueue(definition);
        }

        _writer.Write('#');
        _writer.Write(index);
    }

    public void WriteType(Type type)
    {
        if (type.IsGenericParameter)
        {
            _writer.Write(type.DeclaringMethod is null ? "!" : "!!");
            _writer.Write(type.GenericParameterPosition);
        }
        else if (type.HasElementType)
        {
            // An array says which assembly its elements are from, so it's asked about first.
            _writer.Write(type.IsArray ? "[" + type.GetArrayRank().ToString(CultureInfo.InvariantCulture) + type.IsSZArray : type.IsPointer ? "*" : "&");
            WriteType(type.GetElementType()!);
        }
        else if (type.IsFunctionPointer)
        {
            _writer.Write("function");
            WriteTypes([type.GetFunctionPointerReturnType(), .. type.GetFunctionPointerParameterTypes()]);
        }
        else
        {
            WriteNamedType(type);
        }
    }

    private void WriteNamedType(Type type)
    {
        var definition = type.IsGenericType ? type.GetGenericTypeDefinition() : type;
        if (_libraries.Contains(type.Assembly))
        {
            WriteReference(definition);
        }
        else
        {
            _writer.Write(definition.FullName ?? definition.Name);
            _writer.Write(type.Assembly.FullName ?? "");
        }

        WriteTypes(type.GetGenericArguments());
    }

    public void WriteTypes(IReadOnlyCollection<Type> types)
    {
        _writer.Write(types.Count);
        foreach (var type in types)
        {
            WriteType(type);
        }
    }

    public void WriteMethod(MethodBase method)
    {
        // Only a method of the runtime's own, such as an array's, has no declaring type in a library to look it up in.
        WriteType(method.DeclaringType!);
        if (IsInLibraries(method.DeclaringType!))
        {
            WriteReference(method.Module.ResolveMethod(method.MetadataToken)!);
        }
        else
        {
            _writer.Write(method.Name);
            WriteSignature(method);
        }

        WriteTypes(method.IsGenericMethod ? method.GetGenericArguments() : []);
    }

    public void WriteField(FieldInfo field)
    {
        WriteType(field.DeclaringType!);
        if (IsInLibraries(field.DeclaringType!))
        {
            WriteReference(field.Module.ResolveField(field.MetadataToken)!);
        }
        else
        {
            _writer.Write(field.Name);
        }
    }

    private bool IsInLibraries(Type type) => !type.HasElementType && _libraries.Contains(type.Assembly);

    public void WriteSignature(MethodBase method)
    {
        _writer.Write(method.IsStatic);
        WriteType(method is MethodInfo { ReturnType: var returned } ? returned : typeof(void));
        WriteTypes([.. method.GetParameters().Select(parameter => parameter.ParameterType)]);
    }
}
