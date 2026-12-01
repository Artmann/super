using Rendition;

namespace Super.Tests;

public sealed class SurfaceReflectionSourceTests
{
    [Fact]
    public void SurfaceFeature_MarksOnlyOptedInMaterialAsReflectionSource()
    {
        var material = SurfaceMaterials.FlagsOf(new Surface { Features = SurfaceFeatures.ReflectionSource });
        var defaultMaterial = SurfaceMaterials.FlagsOf(new Surface());

        Assert.Equal(MaterialFlags.ReflectionSource, material & MaterialFlags.ReflectionSource);
        Assert.Equal(MaterialFlags.None, defaultMaterial & MaterialFlags.ReflectionSource);
    }
}
