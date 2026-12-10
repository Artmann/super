using Super;

namespace Reef;

/// <summary>One kind of fish and how it behaves.</summary>
internal sealed record Species(
    string Model,
    float Length,
    int Count,
    int Schools,
    float MinSpeed,
    float MaxSpeed,
    float Personal, // Fish closer than this push apart, in metres.
    float Sight); // How far a fish sees its school, in metres. At most NeighbourGrid.Cell.

/// <summary>How big the reef is. Tests use a smaller one.</summary>
internal class ReefSettings
{
    // The browser runs .NET through an interpreter on one thread, where every fish's steering and draw cost many
    // times what they do on the desktop, so it gets an eighth of the fish.
    public virtual IReadOnlyList<Species> Species { get; } = OperatingSystem.IsBrowser()
        ?
        [
            new("reef/tilapia/tilapia.glb", 0.5f, 750, 6, 1.6f, 3.2f, 0.7f, 2.5f),
            new("reef/tuna/tuna.fbx", 1.8f, 30, 1, 4.5f, 7f, 2.5f, 5f),
        ]
        :
        [
            new("reef/tilapia/tilapia.glb", 0.5f, 6000, 16, 1.6f, 3.2f, 0.7f, 2.5f),
            new("reef/tuna/tuna.fbx", 1.8f, 240, 3, 4.5f, 7f, 2.5f, 5f),
        ];

    public virtual int CoralClusters => 26;

    public virtual string Coral => "reef/coral/coral.glb";

    public virtual string SoftCoral => "reef/softcoral/softcoral.fbx";

    /// <summary>Each species' model, in the order of <see cref="Species"/>.</summary>
    public ModelRef[] FishModels(Content content) => Species.Select(kind => Model(content, kind.Model)).ToArray();

    /// <summary>Loads a model named above. Tests draw built-in shapes, so they don't need the licensed models.</summary>
    public virtual ModelRef Model(Content content, string name) => content.Model(name);

    /// <summary>
    /// One of the reef's material graphs, such as <c>sand</c>, from <c>content/materials</c>. Tests use plain surfaces,
    /// so they don't need the cook.
    /// </summary>
    public virtual Surface Material(Content content, string name) =>
        content.Surface($"materials/{name}.material.cs") with { Features = SurfaceFeatures.WorldVariation };

    /// <summary>Fish stay within this distance of the centre, sideways.</summary>
    public float Radius => 55f;

    public float SurfaceHeight => 30f;
}
