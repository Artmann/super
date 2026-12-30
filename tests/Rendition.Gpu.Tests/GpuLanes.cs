using System.Reflection;
using Xunit.Abstractions;
using Xunit.Sdk;

[assembly: CollectionBehavior("Rendition.Gpu.Tests." + nameof(Rendition.Gpu.Tests.GpuLanes), "Rendition.Gpu.Tests")]

namespace Rendition.Gpu.Tests;

/// <summary>
/// Deals the classes in <see cref="GpuCollection"/> out to a few lanes, which run at the same time, each on a shared
/// renderer of its own. Drawing small pictures keeps one processor core busy and the GPU nearly idle, so one lane alone
/// leaves most of the computer waiting. Every other class gets the collection xunit would give it.
/// </summary>
public sealed class GpuLanes(ITestAssembly assembly, IMessageSink diagnostics) : IXunitTestCollectionFactory
{
    // Half the logical processors, as each lane's renderer also records and compiles on threads of its own.
    private static readonly int Count = Math.Clamp(Environment.ProcessorCount / 2, 1, 8);

    private readonly CollectionPerClassTestCollectionFactory _usual = new(assembly, diagnostics);
    private readonly Lane[] _lanes = [.. Enumerable.Range(1, Count).Select(number => new Lane(assembly, number))];
    private readonly Dictionary<string, Lane> _dealt = [];

    public string DisplayName => $"collection per class, {GpuCollection.Name} in {Count} lanes";

    public ITestCollection Get(ITypeInfo testClass)
    {
        var usual = _usual.Get(testClass);
        if (usual.DisplayName != GpuCollection.Name)
        {
            return usual;
        }

        lock (_dealt)
        {
            if (!_dealt.TryGetValue(testClass.Name, out var lane))
            {
                lane = _lanes.MinBy(lane => lane.Weight)!;
                lane.Weight += Weight(testClass);
                _dealt.Add(testClass.Name, lane);
            }

            return lane.Collection;
        }
    }

    private static int Weight(ITypeInfo testClass) =>
        testClass.GetMethods(includePrivateMethods: false).Count(method => method.GetCustomAttributes(typeof(FactAttribute)).Any());

    private sealed class Lane(ITestAssembly assembly, int number)
    {
        public TestCollection Collection { get; } = new(
            assembly, Reflector.Wrap(typeof(GpuCollection)), $"{GpuCollection.Name} {number}");

        public int Weight { get; set; }
    }
}
