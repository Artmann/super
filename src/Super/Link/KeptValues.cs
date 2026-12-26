using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;

namespace Super;

/// <summary>
/// Tells a property that hands out what a component keeps from one that works something out. Without a public setter the
/// two look alike from outside, so this looks at what the getter does.
/// </summary>
internal static class KeptValues
{
    // The instructions of a getter that does nothing but return a field. The two that name a field have its token after them.
    private const byte Nothing = 0x00;
    private const byte LoadThis = 0x02;
    private const byte LoadFieldAddress = 0x7C;
    private const byte LoadField = 0x7B;
    private const byte Return = 0x2A;

    /// <summary>
    /// Whether the property does nothing but return a field that only its type can reach, or a part of one. The field
    /// the compiler makes for an automatic property is one too.
    /// </summary>
    [UnconditionalSuppressMessage("Trimming", "IL2026",
        Justification = "The link only runs in a game run from source on a desktop, which is never trimmed.")]
    public static bool IsKept(PropertyInfo property) =>
        property.GetMethod is { IsStatic: false } getter
        && getter.GetMethodBody()?.GetILAsByteArray() is { } code
        && FieldPath(code) is { IsEmpty: false } path
        && getter.Module.ResolveField(BinaryPrimitives.ReadInt32LittleEndian(path[1..]), getter.DeclaringType?.GetGenericArguments(), null) is { IsPublic: false };

    /// <summary>The instructions from the one that names the field on, or nothing for a getter that does anything else.</summary>
    private static ReadOnlySpan<byte> FieldPath(ReadOnlySpan<byte> code)
    {
        // A debug build starts a getter that has a body in braces with an instruction that does nothing.
        if (code is [Nothing, .. var started])
        {
            code = started;
        }

        return code is [LoadThis, .. var path] && OnlyReturnsField(path) ? path : [];
    }

    private static bool OnlyReturnsField(ReadOnlySpan<byte> code)
    {
        // The way to a part of a field, such as the position in a transform.
        while (code is [LoadFieldAddress, _, _, _, _, .. var part])
        {
            code = part;
        }

        // A debug build puts the value aside, jumps to the next instruction and takes it up again before it returns.
        return code is [LoadField, _, _, _, _, Return] or [LoadField, _, _, _, _, 0x0A, 0x2B, 0x00, 0x06, Return];
    }
}
