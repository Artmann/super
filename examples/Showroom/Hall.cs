using System.Numerics;
using Super;

namespace Showroom;

/// <summary>
/// The showroom's floor, walls, windows, ceiling, pillars and counter, built once in Load from boxes. North is -z.
/// Tall windows run down the west wall, a lowered band of ceiling goes round the edge with a glowing strip along its
/// inner face, and downlights stand in a grid over the middle. Where everything stands is in <see cref="Plan"/>.
/// </summary>
public sealed class Hall(World world, Content content)
{
    private const float Wall = 0.3f;
    private const float PilasterStep = 3.6f;
    private const float PilasterWidth = 0.45f;
    private const float PilasterDepth = 0.2f;
    private const float Sunk = 0.01f; // How far each pilaster reaches into its wall, so the two share no face.
                                      // Only a centimetre: the part inside the wall bakes dark and streaked the pilasters' sides.
    private const float SlatsFrom = 8.2f; // Where the oak slats behind the counter start along the north wall.

    // The textures' sizes in metres are Poly Haven's. The floor is drawn at 4.8 m, so its tiles are 1.2 m and fit the hall.
    private readonly Surface _stucco = Textured(content, "stucco", 2f);
    private readonly Surface _floor = Textured(content, "floor", 4.8f);
    private readonly Surface _oak = Textured(content, "oak", 1.83f);
    private readonly Surface _wood = Textured(content, "oak", 1.83f) with { Color = new Vector3(0.55f, 0.45f, 0.38f) };
    private readonly Surface _darkWood = new() { Color = new Vector3(0.12f, 0.07f, 0.04f), Roughness = 0.7f };
    private readonly Surface _glass = new() { Color = new Vector3(0.92f, 0.95f, 0.97f), Roughness = 0.3f, Opacity = 0.12f };
    private readonly Surface _strip = new() { Color = new Vector3(1f), Roughness = 0.5f, Emissive = new Vector3(14f, 13.2f, 12f) };
    private readonly Surface _downlight = new() { Color = new Vector3(1f), Roughness = 0.5f, Emissive = new Vector3(40f, 37f, 33f) };
    private readonly Surface _trim = new() { Color = new Vector3(0.75f), Metallic = 1f, Roughness = 0.3f };
    private readonly Surface _counterTop = new() { Color = new Vector3(0.05f), Roughness = 0.15f };

    public void Build()
    {
        Floor();
        Walls();
        Windows();
        Ceiling();
        Pillars();
        Pilasters();
        Counter();
    }

    private void Floor()
    {
        var size = new Vector2(Plan.HalfWidth * 2f, Plan.HalfDepth * 2f);
        world.Spawn(Transform.Identity, new Model(content.Mesh(Shapes.Plane(size, surface: _floor), isStatic: true)), new Static());

        // The ground outside the windows, so the frosted glass has something lit below the sky.
        var ground = new Surface { Color = new Vector3(0.35f, 0.36f, 0.33f), Roughness = 0.9f };
        world.Spawn(Transform.At(new Vector3(0f, -0.02f, 0f)), new Model(content.Mesh(Shapes.Plane(new Vector2(120f, 120f), surface: ground))));
    }

    private void Walls()
    {
        float x = Plan.HalfWidth;
        float z = Plan.HalfDepth;
        float h = Plan.CeilingHeight;
        Box(new(-x - Wall, 0f, -z - Wall), new(x + Wall, h, -z), _stucco); // north
        Box(new(-x - Wall, 0f, z), new(x + Wall, h, z + Wall), _stucco); // south
        Box(new(x, 0f, -z), new(x + Wall, h, z), _stucco); // east

        // The west wall is piers between the windows, with a sill wall under them and a lintel over them.
        Box(new(-x - Wall, 0f, -z), new(-x, Plan.WindowBottom, z), _stucco);
        Box(new(-x - Wall, Plan.WindowTop, -z), new(-x, h, z), _stucco);
        float from = -z;
        foreach (var (start, end) in Plan.Windows)
        {
            Box(new(-x - Wall, Plan.WindowBottom, from), new(-x, Plan.WindowTop, start), _stucco);
            from = end;
        }

        Box(new(-x - Wall, Plan.WindowBottom, from), new(-x, Plan.WindowTop, z), _stucco);
    }

    private void Windows()
    {
        // Each window is a frosted pane in a wooden frame, split in two down the middle and once across.
        float x = -Plan.HalfWidth - Wall / 2f;
        const float Frame = 0.07f;
        float bottom = Plan.WindowBottom;
        float top = Plan.WindowTop;
        float transom = bottom + (top - bottom) * 0.62f;
        foreach (var (start, end) in Plan.Windows)
        {
            Box(new(x - 0.01f, bottom, start), new(x + 0.01f, top, end), _glass);
            float middle = (start + end) / 2f;
            foreach (float z in new[] { start + Frame / 2f, middle, end - Frame / 2f })
            {
                Box(new(x - Frame / 2f, bottom, z - Frame / 2f), new(x + Frame / 2f, top, z + Frame / 2f), _wood);
            }

            foreach (float y in new[] { bottom + Frame / 2f, transom, top - Frame / 2f })
            {
                Box(new(x - Frame / 2f, y - Frame / 2f, start), new(x + Frame / 2f, y + Frame / 2f, end), _wood);
            }
        }
    }

    private void Ceiling()
    {
        float x = Plan.HalfWidth;
        float z = Plan.HalfDepth;
        float h = Plan.CeilingHeight;
        Box(new(-x - Wall, h, -z - Wall), new(x + Wall, h + 0.3f, z + Wall), _stucco);

        // A lowered band round the edge, with a glowing strip along the step up to the middle.
        float band = Plan.Band;
        float low = Plan.BandHeight;
        Box(new(-x, low, -z), new(x, h, -z + band), _stucco);
        Box(new(-x, low, z - band), new(x, h, z), _stucco);
        Box(new(-x, low, -z + band), new(-x + band, h, z - band), _stucco);
        Box(new(x - band, low, -z + band), new(x, h, z - band), _stucco);

        const float Strip = 0.06f;
        const float Depth = 0.01f;
        float ix = x - band;
        float iz = z - band;
        // Each strip stands proud of the step toward the middle, so its face never shares a plane with the step's.
        Box(new(-ix, low, -iz), new(ix, low + Strip, -iz + Depth), _strip);
        Box(new(-ix, low, iz - Depth), new(ix, low + Strip, iz), _strip);
        Box(new(-ix, low, -iz), new(-ix + Depth, low + Strip, iz), _strip);
        Box(new(ix - Depth, low, -iz), new(ix, low + Strip, iz), _strip);

        // Each downlight is a bright disc in a thin metal ring, flush with the ceiling.
        var disc = content.Mesh(Shapes.Cylinder(0.075f, 0.075f, 0.01f, 32, _downlight), isStatic: true);
        var ring = content.Mesh(Shapes.Cylinder(0.11f, 0.11f, 0.008f, 32, _trim), isStatic: true);
        foreach (var spot in Plan.Downlights)
        {
            var at = new Vector3(spot.X, h, spot.Y);
            world.Spawn(Transform.At(at - new Vector3(0f, 0.012f, 0f)), new Model(disc), new Static());
            world.Spawn(Transform.At(at - new Vector3(0f, 0.004f, 0f)), new Model(ring), new Static());
        }
    }

    private void Pillars()
    {
        // Dark granite tiles, so the pillars stand out from the white walls.
        var granite = Textured(content, "granite", 2.3f);
        float half = Plan.PillarSize / 2f;
        foreach (var pillar in Plan.Pillars)
        {
            Box(new(pillar.X - half, 0f, pillar.Y - half), new(pillar.X + half, Plan.CeilingHeight, pillar.Y + half), granite);
        }
    }

    // Shallow pilasters up the plain walls, so they have a rhythm of light and shade instead of one blank face.
    private void Pilasters()
    {
        float half = PilasterWidth / 2f;
        float top = Plan.BandHeight;
        for (float x = -Plan.HalfWidth + PilasterStep; x < Plan.HalfWidth - 1f; x += PilasterStep)
        {
            if (x + half < SlatsFrom)
            {
                Box(new(x - half, 0f, -Plan.HalfDepth - Sunk), new(x + half, top, -Plan.HalfDepth + PilasterDepth), _stucco);
            }

            Box(new(x - half, 0f, Plan.HalfDepth - PilasterDepth), new(x + half, top, Plan.HalfDepth + Sunk), _stucco);
        }

        for (float z = -PilasterStep * 2f; z <= PilasterStep * 2f; z += PilasterStep)
        {
            Box(new(Plan.HalfWidth - PilasterDepth, 0f, z - half), new(Plan.HalfWidth + Sunk, top, z + half), _stucco);
        }
    }

    private void Counter()
    {
        // The reception counter in the north-east corner: a white block under a black gloss top.
        var at = Plan.Counter;
        Box(new(at.X - 1.6f, 0f, at.Y - 0.45f), new(at.X + 1.6f, 1.0f, at.Y + 0.45f), _stucco);
        Box(new(at.X - 1.65f, 1.0f, at.Y - 0.5f), new(at.X + 1.65f, 1.04f, at.Y + 0.5f), _counterTop);

        // Behind it, the north wall is faced with oak slats from the floor to the band of ceiling.
        float back = -Plan.HalfDepth;
        Box(new(SlatsFrom, 0f, back), new(Plan.HalfWidth, Plan.BandHeight, back + 0.02f), _darkWood);
        for (float x = SlatsFrom + 0.04f; x + 0.06f < Plan.HalfWidth; x += 0.12f)
        {
            Box(new(x, 0f, back + 0.02f), new(x + 0.06f, Plan.BandHeight, back + 0.06f), _oak);
        }
    }

    // A texture set from content/textures, each map named after it as the Crypt's are, repeating every tileWidth metres.
    // The roughness map is the whole roughness, so the surface's own Roughness stays 1.
    internal static Surface Textured(Content content, string name, float tileWidth) => new()
    {
        Color = Vector3.One,
        Roughness = 1f,
        ColorTexture = content.Texture($"textures/{name}.jpg"),
        NormalTexture = content.Texture($"textures/{name}-normal.jpg"),
        SurfaceTexture = content.Texture($"textures/{name}-surface.png"),
        TileWidth = tileWidth,
    };

    // A box from min to max in the world.
    private void Box(Vector3 min, Vector3 max, Surface surface)
    {
        var model = content.Mesh(Shapes.Box(max - min, surface), isStatic: true);
        world.Spawn(Transform.At((min + max) / 2f), new Model(model), new Static());
    }
}
