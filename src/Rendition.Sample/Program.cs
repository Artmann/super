using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using Rendition;
using Silk.NET.GLFW;

// --check runs a fixed number of frames with validation on, then fails if the
// renderer produced Vulkan errors or allocated managed memory while rendering. Its
// warmup also creates and destroys a textured mesh every frame, so the deferred
// uploads and the destroy queue get a workout before counting starts.
// --screenshot <file.png> saves one frame, with validation on, then quits.
// Neither of those shows a window, so they can run while someone works.
// --model <file> shows a cooked model instead of the spinning cube.
// --yaw, --pitch, --distance and --height <number> place the camera.
// --glow draws the cube with a custom surface shader.
// --wave <metres> shows a flag over a floor instead, whose shader's vertex part waves it that far. 0 hangs it still.
// --probes puts a fixed light probe volume round the cube. Its probes update a few a frame
// and lag the spin, so the turning cube shows streaks; it's for checking probes.
bool check = args.Contains("--check");
string? screenshotPath = StringOption(args, "--screenshot");
bool hidden = check || screenshotPath is not null;
bool validation = hidden || args.Contains("--validate");
string? modelPath = StringOption(args, "--model");
bool glow = args.Contains("--glow");
bool flag = args.Contains("--wave");
float wave = NumberOption(args, "--wave", 0f);
bool probes = args.Contains("--probes");

const int warmupFrames = 240;
const int checkFrames = 900;
const int churnFrames = 20;

// Anti-aliasing builds up over several frames, so a screenshot waits for it to settle.
const int screenshotFrame = 48;

unsafe
{
    var glfw = Glfw.GetApi();
    glfw.Context.TryGetProcAddress("glfwInitVulkanLoader", out nint initVulkanLoader);
    VulkanLibrary.ShareWithGlfw(initVulkanLoader);
    if (!glfw.Init())
    {
        throw new InvalidOperationException("Could not initialize GLFW.");
    }

    glfw.WindowHint(WindowHintClientApi.ClientApi, ClientApi.NoApi);
    glfw.WindowHint(WindowHintBool.Visible, !hidden);
    var window = glfw.CreateWindow(1280, 720, "Rendition", null, null);
    glfw.GetFramebufferSize(window, out int width, out int height);

    var renderer = new Renderer(new RendererOptions
    {
        Surface = RendererSurface.Window((nint)window),
        Width = width,
        Height = height,
        EnableValidation = validation,
    });

    renderer.Assets.SetOverlayAtlas(SolidAtlas());
    OverlayQuad[] overlay = OverlayQuads(OverlayQuad.For(renderer.Assets.CreateTexture(Checkerboard())));

    DrawItem[] draws;
    bool placeProbe = false;
    OrbitCamera camera;
    float shadowRadius = 5f;
    float shadowHeight = 0.5f;
    if (modelPath is not null)
    {
        var floor = new DrawItem
        {
            Mesh = renderer.Assets.CreateMesh(Ground.Vertices, Ground.Indices),
            IndexCount = (uint)Ground.Indices.Length,
            Material = renderer.Assets.CreateMaterial(new Material
            {
                BaseColor = new Vector4(0.13f, 0.13f, 0.14f, 1f),
                Roughness = 0.26f,
            }),
            Transform = Matrix4x4.Identity,
        };
        var model = ModelFile.Read(modelPath);
        draws = [.. renderer.Assets.CreateModel(model), floor];
        placeProbe = true;

        // Frames the model by its size, so a person and a car both fill the window.
        var size = Vector3.Zero;
        foreach (ref readonly var vertex in model.Vertices.AsSpan())
        {
            size = Vector3.Max(size, Vector3.Abs(vertex.Position));
        }

        camera = new OrbitCamera
        {
            Target = new Vector3(0f, size.Y * 0.5f, 0f),
            Yaw = 0.7f,
            Pitch = 0.3f,
            Distance = 3f * MathF.Max(size.X, MathF.Max(size.Y * 0.5f, size.Z)),
        };

        // A shadow map spread over less ground gives a smaller model sharper shadows.
        shadowRadius = 2.15f * MathF.Max(size.X, MathF.Max(size.Y * 0.5f, size.Z));
        shadowHeight = size.Y * 0.5f;
    }
    else if (flag)
    {
        var cloth = new Material
        {
            BaseColor = new Vector4(0.7f, 0.08f, 0.06f, 1f),
            Roughness = 0.8f,
            Flags = MaterialFlags.TwoSided,
            Custom = new CustomSurface
            {
                Shader = renderer.Assets.CreateSurfaceShader(LoadShader("wave.frag"), "wave.frag", new SurfaceVertexCode(
                    LoadShader("wave.surface.vert"), LoadShader("wave.surface.channels.vert"), LoadShader("wave.surface.shadow.vert"))),
            },
        };
        cloth.Custom.Parameters[0] = new Vector4(wave, 0f, 0f, 0f);
        var (flagVertices, flagIndices) = Flag.Mesh();
        var banner = renderer.Assets.CreateDrawItem(flagVertices, flagIndices, renderer.Assets.CreateMaterial(cloth));
        banner.Transform = Matrix4x4.CreateTranslation(0f, 1.2f, 0f);
        var floor = renderer.Assets.CreateDrawItem(Ground.Vertices, Ground.Indices,
            renderer.Assets.CreateMaterial(new Material { BaseColor = new Vector4(0.5f, 0.5f, 0.5f, 1f), Roughness = 0.9f }),
            simplify: false);
        draws = [banner, floor];
        camera = new OrbitCamera { Target = new Vector3(0f, 0.7f, 0f), Yaw = 0.5f, Pitch = 0.45f, Distance = 4.5f };
        shadowRadius = 3f;
    }
    else
    {
        var glowing = new Material
        {
            BaseColor = new Vector4(0.9f, 0.55f, 0.2f, 1f),
            Metallic = 0.9f,
            Roughness = 0.35f,
            Custom = new CustomSurface { Shader = glow ? renderer.Assets.CreateSurfaceShader(LoadShader("glow_bands.frag"), "glow_bands.frag") : null },
        };
        glowing.Custom.Parameters[0] = new Vector4(4f, 1.2f, 0.3f, 3f);
        var material = renderer.Assets.CreateMaterial(glowing);
        draws =
        [
            new DrawItem
            {
                Mesh = renderer.Assets.CreateMesh(Cube.Vertices, Cube.Indices),
                IndexCount = (uint)Cube.Indices.Length,
                Material = material,
            },
        ];
        camera = new OrbitCamera { Yaw = 0f, Pitch = 0.33f, Distance = 3.7f };
    }

    camera.Yaw = NumberOption(args, "--yaw", camera.Yaw);
    camera.Pitch = NumberOption(args, "--pitch", camera.Pitch);
    camera.Distance = NumberOption(args, "--distance", camera.Distance);
    camera.Target.Y = NumberOption(args, "--height", camera.Target.Y);

    // The studio the car reflects, with a softbox lined up with each of the three lights.
    renderer.SetEnvironment(new EnvironmentDescription
    {
        Ceiling = new Vector3(0.2f, 0.2f, 0.21f),
        Horizon = new Vector3(0.42f, 0.42f, 0.44f),
        Floor = new Vector3(0.3f, 0.3f, 0.31f),
        Panels = (EnvironmentPanel[])
        [
            new()
            {
                Direction = new Vector3(0.1f, 1f, 0.05f),
                HalfWidth = 0.55f,
                HalfHeight = 1.0f,
                Radiance = new Vector3(3.5f, 3.45f, 3.3f),
            },
            new()
            {
                Direction = new Vector3(-0.8f, 0.35f, 0.5f),
                HalfWidth = 0.7f,
                HalfHeight = 0.35f,
                Radiance = new Vector3(1.4f, 1.5f, 1.7f),
            },
            new()
            {
                Direction = new Vector3(-0.15f, 0.45f, -0.9f),
                HalfWidth = 1.1f,
                HalfHeight = 0.25f,
                Radiance = new Vector3(1.9f, 1.9f, 2.0f),
            },
        ],
    });

    float wheelSteps = 0f;
    GlfwCallbacks.ScrollCallback onScroll = (_, _, y) => wheelSteps += (float)y;
    glfw.SetScrollCallback(window, onScroll);

    // Three-point lighting: a strong key from above, a soft fill on the opposite side to
    // lift the shadows, and a rim from behind to separate the car from the backdrop.
    DirectionalLight[] lights =
    [
        new()
        {
            Direction = new Vector3(0.35f, 0.85f, 0.4f),
            Radiance = new Vector3(2.2f, 2.16f, 2.05f),
            CastsShadow = true,
        },
        new() { Direction = new Vector3(-0.8f, 0.35f, 0.5f), Radiance = new Vector3(0.65f, 0.72f, 0.82f) },
        new() { Direction = new Vector3(-0.15f, 0.45f, -0.9f), Radiance = new Vector3(0.55f, 0.55f, 0.58f) },
    ];

    var clock = Stopwatch.StartNew();
    int frame = 0;
    long allocatedAtWarmup = 0;
    DrawItem? churn = null;
    bool dragging = false;
    double lastX = 0, lastY = 0;

    while (!glfw.WindowShouldClose(window) && glfw.GetKey(window, Keys.Escape) != (int)InputAction.Press)
    {
        // Resizing allocates, so --check tries it during warmup, before it starts counting.
        if (check)
        {
            switch (frame)
            {
                case 60: glfw.SetWindowSize(window, 800, 600); break;
                case 120: glfw.SetWindowSize(window, 1600, 500); break;
                case 180: glfw.SetWindowSize(window, 300, 900); break;
                case 210: glfw.SetWindowSize(window, 1280, 720); break;
            }
        }

        // Each churn frame throws away last frame's textured cube, still in flight, and makes a new one.
        if (churn is { } previous)
        {
            renderer.Assets.DestroyModel([previous]);
            churn = null;
        }

        if (check && frame < churnFrames)
        {
            var texture = renderer.Assets.CreateTexture(new TextureData
            {
                Width = 2,
                Height = 2,
                Kind = TextureKind.Color,
                Mips = [[255, 64, 64, 255, 64, 255, 64, 255, 64, 64, 255, 255, 255, 255, 64, 255]],
            });
            var churnMaterial = renderer.Assets.CreateMaterial(new Material
            {
                BaseColor = Vector4.One,
                Textures = new MaterialTextures { BaseColor = texture },
                Roughness = 0.5f,
            });
            var item = renderer.Assets.CreateDrawItem(Cube.Vertices, Cube.Indices, churnMaterial, simplify: frame % 2 == 0);
            item.Transform = Matrix4x4.CreateTranslation(1.5f, 0f, 0f);
            churn = item;
        }

        glfw.PollEvents();
        glfw.GetFramebufferSize(window, out width, out height);

        glfw.GetCursorPos(window, out double x, out double y);
        bool buttonDown = glfw.GetMouseButton(window, (int)MouseButton.Left) == (int)InputAction.Press;
        if (buttonDown && dragging)
        {
            camera.Orbit((float)(x - lastX), (float)(y - lastY));
        }

        dragging = buttonDown;
        lastX = x;
        lastY = y;
        camera.Zoom(wheelSteps);
        wheelSteps = 0f;

        // A screenshot counts frames, so two of them show the same moment.
        float time = screenshotPath is null ? (float)clock.Elapsed.TotalSeconds : frame / 60f;
        if (modelPath is null && !flag)
        {
            draws[0].Transform = Matrix4x4.CreateRotationY(time * 0.8f) * Matrix4x4.CreateRotationX(time * 0.5f);
        }

        var view = new FrameView
        {
            Width = width,
            Height = height,
            View = camera.View,
            Projection = Projection.PerspectiveInfiniteReversedZ(
                MathF.PI / 4f, width / (float)Math.Max(height, 1), 0.1f),
            CameraPosition = camera.Position,
            Time = time,
            Lights = lights,
            Shadows = new ShadowSettings
            {
                Center = new Vector3(0f, shadowHeight, 0f),
                Radius = shadowRadius,
                Cascades = 2,
                LightAngle = 0.12f,
            },
            Environment = new EnvironmentSettings { Intensity = 0.85f },
            Background = new BackgroundSettings { Radiance = new Vector3(0.15f, 0.15f, 0.16f), FadeStart = 9f, FadeEnd = 26f },
            Picture = new PictureSettings
            {
                Post = new PostSettings { Contrast = 0.08f, Saturation = 0.1f, Vignette = 0.3f, Sharpen = 0.4f, Grain = 0.006f },
            },
            Extras = new FrameExtras { Overlay = overlay },
            // Light probes round the cube, some of them inside it. Those see only the backs of
            // its faces and must be left out, or they'd pour darkness onto the cube's sides.
            LightProbes = probes && modelPath is null
                ? new ProbeVolumeSettings(new Vector3(-1.25f), new Vector3(1.25f), 0.25f)
                : null,
        };

        // The car sees the floor and the shadow it casts there. The probe sits inside it, and sees out through the backs
        // of its one-sided faces, which a capture leaves out. The room has a floor but no real walls, so the box only
        // needs to be accurate at the bottom. A later frame draws the picture.
        if (placeProbe)
        {
            renderer.Reflections.Add(new ReflectionProbe
            {
                Position = new Vector3(0f, 0.6f, 0f),
                BoxMin = new Vector3(-200f, -0.02f, -200f),
                BoxMax = new Vector3(200f, 200f, 200f),
                BlendDistance = 0.01f,
            });
            placeProbe = false;
        }

        if (screenshotPath is not null && frame == screenshotFrame)
        {
            byte[] pixels = renderer.Capture(view, draws, out int capturedWidth, out int capturedHeight);
            PngFile.Write(screenshotPath, pixels, capturedWidth, capturedHeight);
            break;
        }

        renderer.Render(view, churn is { } extra ? [.. draws, extra] : draws);
        frame++;

        if (check)
        {
            if (frame == warmupFrames)
            {
                allocatedAtWarmup = GC.GetAllocatedBytesForCurrentThread();
            }
            else if (frame == warmupFrames + checkFrames)
            {
                break;
            }
        }
    }

    long allocated = GC.GetAllocatedBytesForCurrentThread() - allocatedAtWarmup;
    int validationErrors = renderer.ValidationErrors;

    renderer.Dispose();
    GC.KeepAlive(onScroll);
    glfw.DestroyWindow(window);
    glfw.Terminate();

    if (check)
    {
        Console.WriteLine($"{checkFrames} frames: {allocated} bytes allocated, {validationErrors} validation messages");
        return allocated == 0 && validationErrors == 0 ? 0 : 1;
    }

    if (screenshotPath is not null)
    {
        Console.WriteLine($"{screenshotPath}: {validationErrors} validation messages");
        return validationErrors == 0 ? 0 : 1;
    }

    return 0;
}

static byte[] LoadShader(string name) =>
    File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "shaders", name + ".spv"));

// Gives --check and --screenshot something of everything an overlay quad can do.
static TextureData SolidAtlas()
{
    return new TextureData { Width = 1, Height = 1, Kind = TextureKind.Linear, Mips = [[255, 255, 255, 255]] };
}

static TextureData Checkerboard()
{
    byte[] pixels = new byte[4 * 4 * 4];
    for (int i = 0; i < 16; i++)
    {
        bool light = ((i % 4) + (i / 4)) % 2 == 0;
        pixels[i * 4] = (byte)(light ? 240 : 40);
        pixels[i * 4 + 1] = (byte)(light ? 200 : 90);
        pixels[i * 4 + 2] = (byte)(light ? 60 : 160);
        pixels[i * 4 + 3] = 255;
    }

    byte[] Average(int count)
    {
        byte[] mip = new byte[count * 4];
        for (int i = 0; i < mip.Length; i += 4)
        {
            mip[i] = 140;
            mip[i + 1] = 145;
            mip[i + 2] = 110;
            mip[i + 3] = 255;
        }

        return mip;
    }

    return new TextureData { Width = 4, Height = 4, Kind = TextureKind.Color, Mips = [pixels, Average(4), Average(1)] };
}

static OverlayQuad[] OverlayQuads(int image)
{
    var panel = new Vector4(0.1f, 0.12f, 0.16f, 0.85f);
    var gold = new Vector4(0.95f, 0.75f, 0.3f, 1f);
    var clip = new Vector4(40f, 40f, 240f, 120f);
    return
    [
        // Rounded, with a border.
        new OverlayQuad
        {
            Position = new Vector2(30f, 30f),
            Size = new Vector2(260f, 140f),
            Color = panel,
            BorderColor = gold,
            BorderWidth = 2f,
            Radii = new Vector4(16f),
        },

        // An image, rounded, inside a clip.
        new OverlayQuad
        {
            Position = new Vector2(50f, 50f),
            Size = new Vector2(100f, 100f),
            UvMax = Vector2.One,
            Color = Vector4.One,
            Radii = new Vector4(12f),
            Clip = clip,
            TextureIndex = image,
        },

        // A tinted image, cut off by a rounded clip.
        new OverlayQuad
        {
            Position = new Vector2(220f, 70f),
            Size = new Vector2(120f, 60f),
            UvMax = Vector2.One,
            Color = new Vector4(0.6f, 0.9f, 1f, 1f),
            Clip = clip,
            ClipRadii = new Vector4(24f),
            TextureIndex = image,
        },

        // A square quad from the atlas, as text and plain rectangles are.
        new OverlayQuad
        {
            Position = new Vector2(30f, 180f),
            Size = new Vector2(260f, 6f),
            Color = gold,
        },
    ];
}

static string? StringOption(string[] args, string name)
{
    int index = Array.IndexOf(args, name);
    return index >= 0 ? args[index + 1] : null;
}

static float NumberOption(string[] args, string name, float fallback) =>
    StringOption(args, name) is { } text ? float.Parse(text, CultureInfo.InvariantCulture) : fallback;
