using System.Globalization;
using System.Numerics;
using Rendition;
using Super;
using Super.Ui;

namespace Forest;

/// <summary>Where the game is. There's only the forest, but its ambience belongs to it.</summary>
public enum Place
{
    Forest,
}

/// <summary>Whether the world is moving or frozen.</summary>
public enum Pause
{
    Running,
    Paused,
}

/// <summary>The builder works on the cabin for a while, then walks on to the next side of it.</summary>
public sealed class Builder
{
    public const float BuildSeconds = 6f;
    public const float WalkSeconds = 4f;
    public const float Radius = 4f;

    /// <summary>The gap between knocks in hammering.wav, so the builder bobs in time with the sound.</summary>
    public const float KnockSeconds = 0.55f;

    private float _seconds;
    private int _side;

    /// <summary>True while hammering, false while walking to the next side of the cabin.</summary>
    public bool IsBuilding { get; private set; } = true;

    /// <summary>Where the builder is, on the ground around the cabin site at the origin.</summary>
    public Vector3 Position
    {
        get
        {
            float quarter = MathF.PI / 2f;
            float angle = _side * quarter;
            float bob = 0f;
            if (IsBuilding)
            {
                bob = 0.2f * MathF.Abs(MathF.Sin(_seconds / KnockSeconds * MathF.PI));
            }
            else
            {
                angle += quarter * (_seconds / WalkSeconds);
            }

            return new Vector3(MathF.Cos(angle) * Radius, 0.4f + bob, MathF.Sin(angle) * Radius);
        }
    }

    /// <summary>Moves on by this many seconds of game time. Returns true when it switched between building and walking.</summary>
    public bool Advance(float seconds)
    {
        _seconds += seconds;
        float length = IsBuilding ? BuildSeconds : WalkSeconds;
        if (_seconds < length)
        {
            return false;
        }

        _seconds -= length;
        IsBuilding = !IsBuilding;
        if (IsBuilding)
        {
            _side++;
        }

        return true;
    }
}

/// <summary>
/// A builder hammering at a cabin in a rainy, misty forest at sunrise, with music. Space clicks, 1 to 4 cycle the channel
/// volumes, P pauses the world's sounds, V switches the volumetric fog, L wipes the dirt off the lens, and the camera
/// circles the cabin so the hammering pans across the speakers. A river runs past on one side, and its water is heard as
/// the camera comes near. On the other side the camera passes through a cave, where the hammering echoes. B stands in the
/// clearing and turns round on the spot instead, so the hammering goes behind the player, to hear surround speakers or
/// headphones by.
/// </summary>
public sealed class ForestGame(
    World world,
    Content content,
    Audio audio,
    GameTime time,
    GameRandom random,
    Input input,
    States<Place> place,
    States<Pause> pause,
    Graphics graphics) : IGame
{
    private const int TreeCount = 45;
    private const float OrbitRadiansPerSecond = 0.2f;
    private const float OrbitDistance = 16f;
    private const float StandingDistance = 1f;

    /// <summary>The river runs along z at this x, beside the camera's circle, and is this wide.</summary>
    public const float RiverX = -12f;
    private const float RiverWidth = 4f;

    private static readonly float[] Levels = [1f, 0.5f, 0f];
    private static readonly (Key Key, Channel Channel)[] VolumeKeys =
    [
        (Key.D1, Channel.Music),
        (Key.D2, Channel.Ambience),
        (Key.D3, Channel.Effects),
        (Key.D4, Channel.Interface),
    ];

    private readonly int[] _levelOf = new int[VolumeKeys.Length];
    private SoundRef _hammering;
    private SoundRef _accept;
    private Entity _builder;

    public Builder Builder { get; } = new();

    /// <summary>The camera circling the cabin. Tests turn it to hear the hammering pan.</summary>
    public OrbitCamera Camera { get; } = new() { Distance = OrbitDistance, Pitch = 0.22f, MinDistance = 6f, MaxDistance = 40f, WideAs = 16f / 9f };

    /// <summary>How fast the camera circles on its own, in radians a second. Dragging with the mouse turns it as well.</summary>
    public float OrbitSpeed { get; set; } = OrbitRadiansPerSecond;

    /// <summary>
    /// For shots and recordings: <c>paused</c> pauses, so the forest blurs behind the title, and <c>cave</c> turns the
    /// music and the weather off, so the hammering's echoes in the cave stand out. <c>turn</c> does so too, and turns round in the clearing.
    /// <c>clean-lens</c> wipes the lens.
    /// </summary>
    public IReadOnlyDictionary<string, InputScript> Scripts => new Dictionary<string, InputScript>
    {
        ["paused"] = new InputScript().Press(Key.P).Wait(30),
        ["cave"] = new InputScript().Press(Key.D1).Press(Key.D1).Press(Key.D2).Press(Key.D2),
        ["turn"] = new InputScript().Press(Key.D1).Press(Key.D1).Press(Key.D2).Press(Key.D2).Press(Key.B),
        ["clean-lens"] = new InputScript().Press(Key.L),
    };

    public UiView? Ui
    {
        get
        {
            string volumes = string.Join("   ", VolumeKeys.Select((entry, index) =>
                string.Create(CultureInfo.InvariantCulture, $"{index + 1} {entry.Channel} {Levels[_levelOf[index]]:0.0}")));
            var help = new VStack(HorizontalAlignment.Leading, Spacing: 4f)
            {
                new Text(volumes),
                new Text("P pauses, Space clicks, V volumetric fog, L lens dirt, B turns round on the spot"),
            }
            .Padding(16f)
            .Frame(maxWidth: UiExtensions.Infinity, maxHeight: UiExtensions.Infinity, alignment: Alignment.TopLeading);
            if (!pause.Is(Pause.Paused))
            {
                return help;
            }

            // Paused, the forest dims and blurs behind a title, while the help stays sharp over it.
            return new ZStack
            {
                new Backdrop(),
                new TitleCard("Paused") { Subtitle = "P to carry on" },
                help,
            };
        }
    }

    public void Load()
    {
        _hammering = content.Sounds.Sound("sounds/hammering.wav");
        _accept = content.Sounds.Sound("sounds/accept.wav");
        var music = content.Sounds.Sound("music/clearing.ogg");
        var forest = content.Sounds.Ambience("sounds/forest.ambience.json");
        var river = content.Sounds.Ambience("sounds/river.ambience.json");

        place.OnEnter(Place.Forest, () =>
        {
            audio.Music(music);

            // The ambience belongs to the forest, so leaving it would stop the rain and wind.
            world.Spawn(new Ambience(forest), new ScopedTo<Place>(Place.Forest));

            BuildForest();
            AddRiver(river);
            Cave.AddTo(world);
        });
        pause.OnEnter(Pause.Paused, () => time.Scale = 0f);
        pause.OnExit(Pause.Paused, () => time.Scale = 1f);
    }

    public void Update(GameTime tick)
    {
        if (input.Pressed(Key.P))
        {
            pause.Set(pause.Is(Pause.Paused) ? Pause.Running : Pause.Paused);
        }

        if (input.Pressed(Key.Space))
        {
            audio.Play(_accept);
        }

        if (input.Pressed(Key.V))
        {
            graphics.Atmosphere.VolumetricFog = !graphics.Atmosphere.VolumetricFog;
        }

        if (input.Pressed(Key.L))
        {
            graphics.Picture.LensDirt = !graphics.Picture.LensDirt;
        }

        CycleVolumes();

        if (Builder.Advance(tick.DeltaSeconds))
        {
            ChangeWork();
        }

        world.Get<Transform>(_builder).Position = Builder.Position;
        MoveCamera(tick);
    }

    /// <summary>The camera circles on its own, a drag turns it as well, and B stands it in the clearing or takes it back.</summary>
    private void MoveCamera(GameTime tick)
    {
        if (input.Down(MouseButton.Left))
        {
            Camera.Turn(input.Mouse.Delta * 0.005f);
        }

        if (input.Pressed(Key.B))
        {
            Camera.Distance = Camera.Distance == OrbitDistance ? StandingDistance : OrbitDistance;
            Camera.Jump();
        }

        // Round the cabin, or round a spot 9 m in front of it.
        Camera.Turn(new Vector2(OrbitSpeed * tick.TickSeconds, 0f));
        Camera.Update(new Vector3(0f, 1f, Camera.Distance == OrbitDistance ? 0f : 9f));
    }

    /// <summary>1 to 4 step their channel's volume through full, half and off.</summary>
    private void CycleVolumes()
    {
        for (int i = 0; i < VolumeKeys.Length; i++)
        {
            if (input.Pressed(VolumeKeys[i].Key))
            {
                _levelOf[i] = (_levelOf[i] + 1) % Levels.Length;
                audio.Volume(VolumeKeys[i].Channel, Levels[_levelOf[i]]);
            }
        }
    }

    /// <summary>The hammering is a sound on the builder, there for as long as the builder is working.</summary>
    private void ChangeWork()
    {
        if (Builder.IsBuilding)
        {
            world.Add(_builder, new Sound(_hammering, Volume: 1f, Near: 6f, Far: 40f));
        }
        else
        {
            world.Remove<Sound>(_builder);
        }
    }

    private void BuildForest()
    {
        // Just after sunrise. The sun is low behind the trees across the clearing from where the camera starts, so
        // their trunks and crowns cut its light into shafts through the morning mist as it comes towards the camera.
        world.Spawn(
            new Sun(new Vector3(0.39f, 0.3f, -0.92f), new Vector3(3f, 2.5f, 1.9f)),
            new Sky(new SkySettings
            {
                Brightness = 1f,
                Turbidity = 3f,
                // Mist lying low in the clearing, thinning by e every 3.3 m up, so the treetops stand clear of it.
                Fog = new FogSettings(Density: 0.02f, Height: 0f, Falloff: 0.3f, SunScatter: 0.6f),
            }),
            // The first map covers the clearing and the second the trees round it, which cast the shafts.
            new Shadows(14f, 3),
            // The engine's own finish, through a lens with dust and smudges that the sun lights up.
            new Finish(new PostSettings
            {
                Vignette = 0.3f,
                Sharpen = 0.4f,
                Lens = new LensSettings { Dirt = new LensDirt(content.Texture("textures/lens-dirt.png"), 1f) },
            }),
            new ScopedTo<Place>(Place.Forest));
        Camera.Update(new Vector3(0f, 1f, 0f));
        world.Spawn(new OnRig(Camera), new ScopedTo<Place>(Place.Forest));

        Scoped(new Vector3(0f, -0.25f, 0f), new Vector3(80f, 0.5f, 80f), new Vector3(0.25f, 0.4f, 0.2f));
        Scoped(new Vector3(0f, 0.02f, 0f), new Vector3(5f, 0.05f, 5f), new Vector3(0.45f, 0.38f, 0.3f));
        Scoped(new Vector3(0f, 0.7f, 0f), new Vector3(3f, 1.4f, 3f), new Vector3(0.5f, 0.32f, 0.16f));

        _builder = Scoped(Builder.Position, new Vector3(0.8f), new Vector3(0.9f, 0.45f, 0.15f));
        ChangeWork();
        PlantTrees();
    }

    private void PlantTrees()
    {
        var trees = random.Stream("trees");
        for (int i = 0; i < TreeCount; i++)
        {
            float angle = trees.Angle();
            float distance = trees.Between(20f, 36f);
            float height = trees.Between(2.5f, 5f);
            float green = trees.Between(0.35f, 0.5f);
            var foot = new Vector3(MathF.Cos(angle) * distance, 0f, MathF.Sin(angle) * distance);
            if (MathF.Abs(foot.X - RiverX) < RiverWidth || Cave.IsNear(foot))
            {
                // No trees in or right by the river, or through the cave.
                continue;
            }

            Scoped(foot + new Vector3(0f, height / 2f, 0f), new Vector3(0.5f, height, 0.5f), new Vector3(0.35f, 0.22f, 0.12f));

            float crown = height * 0.6f;
            Scoped(foot + new Vector3(0f, height + crown * 0.3f, 0f), new Vector3(crown), new Vector3(0.1f, green, 0.12f));
        }
    }

    /// <summary>
    /// A strip of water along z, whose ambience is heard in full above it and fades out over 6 m either side. The zone
    /// is tall, so the camera's height doesn't matter.
    /// </summary>
    private void AddRiver(AmbienceRef river)
    {
        Scoped(new Vector3(RiverX, 0.02f, 0f), new Vector3(RiverWidth, 0.05f, 80f), new Vector3(0.12f, 0.25f, 0.35f));
        world.Spawn(
            new Ambience(river),
            AmbienceZone.Box(new Vector3(RiverWidth, 30f, 80f), fade: 6f),
            Transform.At(new Vector3(RiverX, 0f, 0f)),
            new ScopedTo<Place>(Place.Forest));
    }

    private Entity Scoped(Vector3 position, Vector3 size, Vector3 color) =>
        world.Spawn(new Transform(position, Quaternion.Identity, size), new Model(ModelRef.Cube, color), new ScopedTo<Place>(Place.Forest));
}
