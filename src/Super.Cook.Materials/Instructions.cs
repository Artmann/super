using System.Reflection;
using System.Reflection.Emit;

namespace Super.Cook.Materials;

/// <summary>Splits a method's compiled code into its instructions.</summary>
internal static class Instructions
{
    private static readonly Dictionary<short, OpCode> ByValue = typeof(OpCodes)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Select(field => (OpCode)field.GetValue(null)!)
        .ToDictionary(code => code.Value);

    /// <summary>The instructions in order, each with where its operand starts and how many bytes that takes.</summary>
    public static IEnumerable<(OpCode Instruction, int Operand, int Length)> In(byte[] code)
    {
        int at = 0;
        while (at < code.Length)
        {
            // Every two-byte instruction starts with 0xFE.
            short value = code[at++];
            if (value == 0xFE)
            {
                value = unchecked((short)(0xFE00 | code[at++]));
            }

            var instruction = ByValue[value];
            int length = OperandLength(instruction, code, at);
            yield return (instruction, at, length);
            at += length;
        }
    }

    private static int OperandLength(OpCode instruction, byte[] code, int at) => instruction.OperandType switch
    {
        OperandType.InlineNone => 0,
        OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
        OperandType.InlineVar => 2,
        OperandType.InlineI8 or OperandType.InlineR => 8,
        OperandType.InlineSwitch => 4 + (4 * BitConverter.ToInt32(code, at)),
        _ => 4,
    };
}
