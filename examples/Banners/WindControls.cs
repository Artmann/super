using System.Numerics;
using Super;
using Super.Ui;

namespace BannersExample;

/// <summary>
/// The wind and the two sliders that set it. It starts as a breeze from the left and behind, at about 7 metres a
/// second, with strong gusts. Strength goes from 0 to 1, where 1 is about 20 metres a second, and direction is in
/// degrees round from blowing straight at the camera, so 90 blows to the right. Calm holds it still without losing them.
/// </summary>
internal sealed class WindControls
{
    private const float Gustiness = 0.7f;

    private readonly World _world;
    private readonly Entity _wind;
    private float _strength = 0.35f;
    private float _degrees = 25f;
    private bool _calm;

    /// <summary>Starts the breeze blowing.</summary>
    public WindControls(World world)
    {
        _world = world;
        _wind = world.Spawn(new Wind(Vector3.UnitZ, 0f, Gustiness));
        Blow(_strength, _degrees);
    }

    /// <summary>The two sliders and what they're set to, in a small dark panel in the top left corner.</summary>
    public UiView Panel() => new VStack(HorizontalAlignment.Leading, 8f)
    {
        new Text("Wind").Bold(),
        new LabeledContent("Strength", new Slider(_strength, strength => Blow(strength, _degrees)) { Label = "Wind strength" }.Frame(width: 180f).Id("wind.strength")),
        new LabeledContent("Direction", new Slider(_degrees, degrees => Blow(_strength, degrees), 0f, 360f) { Step = 5f, Label = "Wind direction" }.Frame(width: 180f).Id("wind.direction")),
        new Text(_calm ? "Calm: C lets it blow" : $"{_strength * 20f:0} m/s, {_degrees:0}°").Foreground(Tone.Muted),
    }
    .Padding(12f)
    .Background(Color.Hex("#1E2228", 0.85f))
    .CornerRadius(8f)
    .FixedSize()
    .Padding(16f)
    .Frame(maxWidth: UiExtensions.Infinity, maxHeight: UiExtensions.Infinity, alignment: Alignment.TopLeading);

    /// <summary>Calms the wind, or lets it blow again as the sliders say.</summary>
    public void ToggleCalm()
    {
        _calm = !_calm;
        Blow(_strength, _degrees);
    }

    /// <summary>Sets the wind to this strength and direction, or to none while it's calm.</summary>
    private void Blow(float strength, float degrees)
    {
        _strength = strength;
        _degrees = degrees;
        float radians = degrees * MathF.PI / 180f;
        _world.Get<Wind>(_wind) = new Wind(new Vector3(MathF.Sin(radians), 0f, MathF.Cos(radians)), _calm ? 0f : strength, Gustiness);
    }
}
