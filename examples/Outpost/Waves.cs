using Super;

namespace OutpostExample;

/// <summary>Sends the enemies out, one wave after another.</summary>
public sealed class Waves(Enemies enemies) : IChangeSystem
{
    public const int Count = 10;

    public Effects Effects { get; } = new Effects().Sets<Wave>().Sets<Dice>().Spawns<Enemy>();

    /// <summary>Seconds before the first enemy of the first wave, so the player can look around.</summary>
    public float FirstDelay { get; set; } = 3f;

    /// <summary>Seconds between two enemies of the same wave.</summary>
    public float Gap { get; set; } = 0.8f;

    /// <summary>Seconds between the last enemy of a wave and the first of the next.</summary>
    public float Pause { get; set; } = 5f;

    /// <summary>How a new game starts, before the first wave.</summary>
    public Wave Start => new(Number: 1, Sent: 0, Wait: FirstDelay);

    /// <summary>How many walk in a wave.</summary>
    public static int Size(int wave) => Walkers(wave) + Runners(wave) + Brutes(wave);

    /// <summary>Who walks in a wave: more walkers each time, runners from wave 3, brutes from wave 5.</summary>
    public static IReadOnlyList<EnemyKind> Makeup(int wave) => [.. Enumerable.Range(0, Size(wave)).Select(place => KindAt(wave, place))];

    /// <summary>Sends the next enemy out when its time comes.</summary>
    public Changes Update(ReadOnlyWorld world, GameTime time)
    {
        var changes = world.Changes();
        var (wave, sent) = Next(world.Only<Wave>(), time.DeltaSeconds);
        changes.Set(world.Single<Wave>(), wave);
        if (sent is { } kind)
        {
            enemies.Spawn(world, changes, kind);
        }

        return changes;
    }

    /// <summary>The wave this much later, and who sets out now, if anyone does.</summary>
    public (Wave Wave, EnemyKind? Sent) Next(in Wave wave, float seconds)
    {
        if (wave.AllSent)
        {
            return (wave, null);
        }

        float wait = wave.Wait - seconds;
        if (wait > 0f)
        {
            return (wave with { Wait = wait }, null);
        }

        var (number, place) = wave.Sent < Size(wave.Number) ? (wave.Number, wave.Sent) : (wave.Number + 1, 0);
        bool last = place + 1 == Size(number);
        return (new Wave(number, place + 1, last ? Pause : Gap), KindAt(number, place));
    }

    private static int Walkers(int wave) => 4 + wave;

    private static int Runners(int wave) => Math.Max(0, wave - 2);

    private static int Brutes(int wave) => Math.Max(0, (wave - 3) / 2);

    private static EnemyKind KindAt(int wave, int place) =>
        place < Walkers(wave) ? EnemyKind.Walker
        : place < Walkers(wave) + Runners(wave) ? EnemyKind.Runner
        : EnemyKind.Brute;
}
