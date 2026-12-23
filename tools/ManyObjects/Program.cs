using System.Numerics;
using Rendition;
using Super;

bool check = args.Contains("--check");
var options = GameArguments.Parse(args);
if (check && options.ProfilePath is null)
{
    throw new ArgumentException("--check needs --profile and a report path.");
}

Game.Run<ManyObjects>(new GameOptions { Title = "Many objects", Width = 1280, Height = 720 });
if (check)
{
    var lines = File.ReadAllLines(Path.ChangeExtension(options.ProfilePath!, ".csv"));
    int column = Array.IndexOf(lines[0].Split(','), "allocated_bytes");
    if (lines.Length != options.Frames + 1 || column < 0)
    {
        throw new InvalidDataException("Incomplete profile or missing allocation counts.");
    }

    foreach (string line in lines.Skip(1))
    {
        var fields = line.Split(',');
        if (fields[column] != "0")
        {
            Console.Error.WriteLine($"Frame {fields[0]} allocated {fields[column]} bytes on the game thread.");
            Environment.ExitCode = 1;
            break;
        }
    }
}

internal sealed class ManyObjects(Content content, World world) : IGame, IDisposable
{
    private readonly string _scene = Environment.GetEnvironmentVariable("SUPER_SCENE") ?? "city";
    private readonly bool _gpu = Environment.GetEnvironmentVariable("SUPER_PATH") switch
    {
        null or "gpu" => true,
        "cached" => false,
        _ => throw new ArgumentException("SUPER_PATH must be cached or gpu."),
    };
    private ModelRef[] _models = [];
    private Placing[] _copies = [];
    private ShaderBuffer? _buffer;
    private Crowd? _crowd;
    private JumpingJacks? _class;
    private int CopiesPerModel => _copies.Length / _models.Length;

    public void Load()
    {
        if (_scene == "jacks")
        {
            _class = new JumpingJacks(content, world);
            return;
        }

        var (kinds, count) = _scene switch
        {
            "city" => (200, 50_000),
            "forest" => (10, 200_000),
            "colony" => (20, 10_000),
            _ => throw new ArgumentException("SUPER_SCENE must be city, forest, colony or jacks."),
        };
        _models = new ModelRef[kinds];
        _copies = new Placing[count];
        var random = new Random(28);
        for (int kind = 0; kind < kinds; kind++)
        {
            Scatter(kind, random);
        }

        if (_gpu)
        {
            _buffer = new ShaderBuffer(count * Placing.Size);
            _buffer.Write<Placing>(0, _copies);
        }

        if (_scene == "colony")
        {
            _crowd = new Crowd(content);
        }

        world.Spawn(new Camera(new Vector3(0, 40, 85), Vector3.Zero, MathF.PI / 3));
        world.Spawn(new Sun(Vector3.Normalize(new Vector3(1, 2, 1)), new Vector3(5)), new Shadows(120f, 3));
    }

    private void Scatter(int kind, Random random)
    {
        float t = (kind + 1f) / _models.Length;
        bool forest = _scene == "forest";
        float height = forest ? (kind < 3 ? 5f + t : 0.4f + t) : 0.6f + 4f * t;
        var surface = new Surface { Color = forest ? new Vector3(0.1f, 0.25f + t / 3, 0.1f) : new Vector3(0.4f + t / 2, 0.45f, 0.35f) };
        _models[kind] = content.Mesh(forest
            ? Shapes.Cone(height / 5, height, segments: 6, surface: surface)
            : Shapes.Box(new Vector3(1 + t, height, 1), surface));
        for (int i = 0; i < CopiesPerModel; i++)
        {
            float x = random.NextSingle() * 500 - 250;
            float z = random.NextSingle() * 500 - 250;
            _copies[kind * CopiesPerModel + i] = new Placing(Matrix4x4.CreateTranslation(x, height / 2, z));
        }
    }

    public void Update(GameTime time)
    {
        _crowd?.Advance((float)time.TotalSeconds);
        _class?.Advance((float)time.TotalSeconds);
    }

    public void Draw(View view)
    {
        if (_class is not null)
        {
            _class.Draw(view);
            return;
        }

        if (_buffer is { } buffer)
        {
            for (int kind = 0; kind < _models.Length; kind++)
            {
                view.Effects.ShaderInputs.Placed(_models[kind], buffer, CopiesPerModel, Vector3.Zero, 360f, first: kind * CopiesPerModel);
            }
        }
        else
        {
            view.Cached(1, 1, this, static (game, frame) => game.DrawProps(frame));
        }

        _crowd?.Draw(view);
    }

    private void DrawProps(View view)
    {
        for (int i = 0; i < _copies.Length; i++)
        {
            view.Model(i + 1, _models[i / CopiesPerModel], _copies[i].Model);
        }
    }

    public void Dispose() => _buffer?.Dispose();
}
