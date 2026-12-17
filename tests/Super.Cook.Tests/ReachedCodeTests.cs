using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Super.Cook.Materials;

namespace Super.Cook.Tests;

/// <summary>
/// The id of the code a method can reach: it must change with anything that could change what the method does, and should
/// stay the same for the rest of the library.
/// </summary>
public class ReachedCodeTests
{
    private const string Library = """
        using System;
        using System.Linq;

        public interface IShape { float Area(); float Twice() => Area() * 2f; }

        public interface IAdds<T> where T : IAdds<T> { static abstract T Add(T a, T b); }

        public struct Sum : IAdds<Sum>
        {
            public float Value;

            public static Sum Add(Sum a, Sum b) => new Sum { Value = a.Value + b.Value };
        }

        public abstract class Node
        {
            public int Index;

            public abstract float Evaluate(float x);
        }

        public sealed class Scale : Node
        {
            private readonly float _by;

            public Scale(float by) { _by = by; }

            public override float Evaluate(float x) => x * _by;
        }

        public sealed class Square : IShape
        {
            public float Area() => 4f;
        }

        public enum Mode { Plain = 1, Fancy = 2 }

        public static class Tables
        {
            public static readonly int[] Primes = { 2, 3, 5, 7, 11, 13 };

            public static readonly float Start = 1.5f;
        }

        public static class Lazily
        {
            public static float Value;

            static Lazily() { Value = 8f; }

            public static float Get() => 1f;
        }

        public static class Unused
        {
            public static float Nothing() => 1f;
        }

        public static class Work
        {
            /*above*/

            public static float Run(float x)
            {
                Node node = new Scale(3f);
                IShape shape = new Square();
                Func<float, float> more = value => value + 7f;
                float total = node.Evaluate(x) + more(x) + shape.Twice() + Helper(x) + Tables.Start + Lazily.Get();
                total += Tables.Primes.Select(prime => prime * 2).Sum() + Generic<Sum>(default, default).Value;
                try { total += Inner(x); } catch (ArgumentException) { total = 0f; }
                return total + Mode.Fancy.ToString().Length;

                static float Inner(float y) => y - 9f;
            }

            private static float Helper(float x) => x > 0f ? Helper(x - 1f) : Name("low");

            private static float Name(string text) => text.Length;

            private static T Generic<T>(T a, T b) where T : IAdds<T> => T.Add(a, b);

            /*below*/
        }
        """;

    [Fact]
    public void Two_builds_of_the_same_code_have_one_id()
    {
        Assert.Equal(IdOf(Library), IdOf(Library));
    }

    [Theory]
    [InlineData("Nothing() => 1f", "Nothing() => 2f")]
    [InlineData("public static class Unused", "public class Added : Node { public override float Evaluate(float x) => 0f; }\npublic static class Unused")]
    // Both number the compiler's own methods and classes, and move every token after them.
    [InlineData("/*above*/", "public static Func<int, int> Other(int by) => x => x + by; public static Func<int, int> More() => x => x * 5;")]
    [InlineData("/*below*/", "public static string Last() => \"another text\";")]
    [InlineData("return total + Mode", "/* a comment */ return total + Mode")]
    public void A_change_the_method_cant_reach_keeps_the_id(string before, string after)
    {
        Assert.Equal(IdOf(Library), IdOf(Changed(before, after)));
    }

    [Theory]
    [InlineData("new Scale(3f)", "new Scale(4f)")] // a constant in the method itself
    [InlineData("Helper(x - 1f)", "Helper(x - 2f)")] // a method it calls
    [InlineData("Name(\"low\")", "Name(\"lot\")")] // a text
    [InlineData("text.Length", "text.Length + 1")] // two calls down
    [InlineData("x * _by", "x / _by")] // an override, called through the base class
    [InlineData("public float Area() => 4f", "public float Area() => 5f")] // an interface's method
    [InlineData("Area() * 2f", "Area() * 3f")] // an interface's own body
    [InlineData("a.Value + b.Value", "a.Value - b.Value")] // an interface's static method
    [InlineData("value + 7f", "value + 6f")] // a lambda
    [InlineData("prime * 2", "prime * 4")] // a lambda given to Linq
    [InlineData("y - 9f", "y - 8f")] // a local function
    [InlineData("11, 13", "11, 17")] // the data of an array
    [InlineData("Start = 1.5f", "Start = 2.5f")] // a static field's first value
    [InlineData("Value = 8f", "Value = 9f")] // a static constructor, run by a call to another member
    [InlineData("catch (ArgumentException)", "catch (InvalidOperationException)")]
    [InlineData("Plain = 1, Fancy = 2", "Plain = 1, Fancier = 2, Fancy = 2")] // an enum written as text
    [InlineData("public int Index;", "public long Index;")] // a field's type
    [InlineData("public float Value;\n\n    public static Sum", "public float Value; public float Rest;\n\n    public static Sum")]
    public void A_change_the_method_can_reach_changes_the_id(string before, string after)
    {
        Assert.NotEqual(IdOf(Library), IdOf(Changed(before, after)));
    }

    [Fact]
    public void Code_outside_the_libraries_counts_by_its_name()
    {
        string abs = Changed("text.Length", "Math.Abs(1f)");
        string sqrt = Changed("text.Length", "MathF.Sqrt(1f)");
        string sin = Changed("text.Length", "MathF.Sin(1f)");

        Assert.Equal(3, new[] { IdOf(abs), IdOf(sqrt), IdOf(sin) }.Distinct().Count());
    }

    private static string Changed(string before, string after)
    {
        string library = Library.ReplaceLineEndings("\n");
        before = before.ReplaceLineEndings("\n");
        Assert.Equal(2, library.Split(before).Length);
        return library.Replace(before, after);
    }

    private static string IdOf(string source)
    {
        string runtime = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        var compilation = CSharpCompilation.Create(
            "Library",
            [CSharpSyntaxTree.ParseText(source)],
            [.. new[] { "System.Private.CoreLib.dll", "System.Runtime.dll", "System.Linq.dll" }.Select(name => MetadataReference.CreateFromFile(Path.Combine(runtime, name)))],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, deterministic: true, optimizationLevel: OptimizationLevel.Release));
        using var image = new MemoryStream();
        var result = compilation.Emit(image);
        Assert.True(result.Success, string.Join("; ", result.Diagnostics));
        image.Position = 0;

        var context = new AssemblyLoadContext(null, isCollectible: true);
        try
        {
            var library = context.LoadFromStream(image);
            return ReachedCode.IdOf([library.GetType("Work")!.GetMethod("Run", BindingFlags.Public | BindingFlags.Static)!], [library]);
        }
        finally
        {
            context.Unload();
        }
    }
}
