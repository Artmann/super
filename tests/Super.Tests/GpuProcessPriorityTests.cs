using Rendition;

namespace Super.Tests;

[Collection(GpuProcessPriorityTests.Name)]
[Trait("Speed", "Slow")]
public class GpuProcessPriorityTests
{
    public const string Name = "GPU process priority";

    [Fact]
    public void Raising_sets_the_process_to_high_on_Windows_and_does_nothing_elsewhere()
    {
        try
        {
            bool raised = GpuProcessPriority.Set(GpuProcessPriority.High);

            Assert.Equal(OperatingSystem.IsWindows(), raised);
            Assert.Equal(OperatingSystem.IsWindows() ? 4 : null, GpuProcessPriority.Current());
        }
        finally
        {
            GpuProcessPriority.Set(GpuProcessPriority.Normal);
        }
    }
}

[CollectionDefinition(GpuProcessPriorityTests.Name, DisableParallelization = true)]
public class GpuProcessPriorityCollection;
