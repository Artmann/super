using System.Numerics;
using Rendition;
using Super;
using Super.Ui;

var graphics = Graphics.Fastest();
graphics.Lighting.Specular = false;
Game.Run<ComputeGrid>(new GameOptions { Title = "Compute Grid", Width = 960, Height = 660, Graphics = graphics });

internal enum EditGrid
{
    Wall,
    Light,
}

internal sealed class ComputeGrid(Content content, Input input, Actions<EditGrid> actions) : IGame
{
    private const int Side = 32;
    private static readonly Camera Camera = Camera.Orthographic(new Vector3(0f, 0f, 4f), Vector3.Zero, 2.5f);
    private readonly ShaderFrameTexture _grid = new(Side, Side, computeWritable: true);
    private readonly bool[] _walls = new bool[Side * Side];
    private ModelRef _board;
    private Vector2 _light = new(7f, 14f);

    public void Load()
    {
        actions.Bind(EditGrid.Wall, MouseButton.Left);
        actions.Bind(EditGrid.Light, MouseButton.Right);
        var tangent = new Vector4(1f, 0f, 0f, 1f);
        Vertex[] vertices =
        [
            new(new Vector3(-1f, -1f, 0f), Vector3.UnitZ, tangent, new Vector2(0f, 1f)),
            new(new Vector3(1f, -1f, 0f), Vector3.UnitZ, tangent, new Vector2(1f, 1f)),
            new(new Vector3(1f, 1f, 0f), Vector3.UnitZ, tangent, new Vector2(1f, 0f)),
            new(new Vector3(-1f, 1f, 0f), Vector3.UnitZ, tangent, Vector2.Zero),
        ];
        var surface = new Super.Surface { Color = Vector3.Zero, Shader = new SurfaceShader(content.Shader("board")) };
        _board = content.Mesh(new GeneratedMesh(vertices, [0, 1, 2, 0, 2, 3], surface, Simplify: false));
        for (int y = 4; y < 28; y++)
        {
            if (y < 14 || y > 17)
            {
                SetWall(15, y, true);
            }
        }
    }

    public void Update(GameTime time)
    {
        bool toggle = actions.Pressed(EditGrid.Wall);
        bool placeLight = actions.Pressed(EditGrid.Light);
        if (!toggle && !placeLight)
        {
            return;
        }

        var ray = input.Mouse.Ray(Camera);
        var hit = ray.Origin + ray.Direction * (-ray.Origin.Z / ray.Direction.Z);
        if (MathF.Abs(hit.X) >= 1f || MathF.Abs(hit.Y) >= 1f)
        {
            return;
        }

        int x = Math.Min(Side - 1, (int)((hit.X + 1f) * Side / 2f));
        int y = Math.Min(Side - 1, (int)((1f - hit.Y) * Side / 2f));
        if (toggle)
        {
            SetWall(x, y, !_walls[y * Side + x]);
        }

        if (placeLight)
        {
            _light = new Vector2(x, y);
        }
    }

    public void Draw(View view)
    {
        view.Camera(Camera);
        view.Effects.ShaderInputs.WritableTexture(0, _grid);
        view.Effects.ShaderInputs.Dispatch("light.comp", 0, new ComputeGroups(1), new Vector4(_light, 0f, 0f));
        view.Model(1, _board, Matrix4x4.Identity);
    }

    public UiView Ui => new Text("Left click to edit walls · Right click to place the light")
        .Padding(12f).Frame(maxWidth: UiExtensions.Infinity, maxHeight: UiExtensions.Infinity, alignment: Alignment.Bottom);

    private void SetWall(int x, int y, bool wall)
    {
        _walls[y * Side + x] = wall;
        _grid.Write(x, y, 1, 1, [0, 0, 0, wall ? (byte)255 : (byte)0]);
    }
}
