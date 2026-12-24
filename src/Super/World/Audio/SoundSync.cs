using System.Numerics;

namespace Super;

/// <summary>
/// Keeps the audio in step with the entities that have a <see cref="Sound"/> or an <see cref="Ambience"/>, after each
/// frame's Draw. Entities are told apart by <see cref="Entity"/> (id and generation), so an id reused by a new entity
/// in the same tick starts a fresh sound and lets the old one fade. Only changes are sent: the queue to the mixer is
/// drained once a tick, but this runs every frame.
/// </summary>
internal sealed class SoundSync(World world, Audio audio) : IDrawHook
{
    private const int NoId = -1;

    // What was sent for an entity, to tell what changed. A voice of -1 never started, so it's tried again; one the
    // voice limit dropped is started again once a slot is free.
    private struct PlayingLoop
    {
        public int Voice;
        public SoundRef Clip;
        public Channel Channel;
        public float Volume;
        public float Near;
        public float Far;
        public float Pitch;
        public float PitchVariation;
        public bool Placed;
        public Vector3 At;
        public Vector3 Velocity;
        public float Doppler;
        public HeardMotion Motion;

        /// <summary>
        /// Whether this loop still plays <paramref name="sound"/>: the same clip, channel, distances, pitch and placing.
        /// </summary>
        public readonly bool Plays(Sound sound, bool placed) =>
            Clip == sound.Clip && Channel == sound.Channel && Near == sound.Near && Far == sound.Far
            && Pitch == sound.Pitch && PitchVariation == sound.PitchVariation && Placed == placed;
    }

    // An entity's sound as this frame draws it: where it is, if it's placed, at what time on screen.
    private readonly record struct Heard(Sound Sound, bool Placed, Vector3 At, double Now);

    private struct PlayingAmbience
    {
        public int Id;
        public AmbienceRef Value;
        public float Volume;
    }

    // Each frame fills one and empties the other, which is then swapped in. Whatever is left in the old one lost its
    // component.
    private Dictionary<Entity, PlayingLoop> _loops = [];
    private Dictionary<Entity, PlayingLoop> _lastLoops = [];
    private Dictionary<Entity, PlayingAmbience> _ambiences = [];
    private Dictionary<Entity, PlayingAmbience> _lastAmbiences = [];

    // This frame's ambiences, and how much of each the camera hears, kept between frames so a frame makes no garbage.
    private readonly List<(Entity Entity, Ambience Ambience)> _heardAmbiences = [];
    private (int Priority, float Weight)[] _weights = new (int, float)[8];

    public void AfterDraw(View view)
    {
        SyncSounds(view.Blend, view.Clock.Now);
        SyncAmbiences(view.Shot.Position, view.Blend);
    }

    /// <summary>
    /// Sends what changed of the entities' sounds, <paramref name="blend"/> of the way to the next tick and at the time
    /// <paramref name="now"/>. A tick whose frame isn't drawn calls this and <see cref="SyncAmbiences"/> itself.
    /// </summary>
    public void SyncSounds(float blend, double now)
    {
        bool completed = false;
        try
        {
            foreach (var row in world.Query<Sound>())
            {
                Entity entity = row.Entity;
                if (WorldFrame.IsHidden(world, entity))
                {
                    continue;
                }

                Sound sound = row.First;
                bool placed = world.Has<Transform>(entity);
                Vector3 at = placed ? WorldFrame.WorldMatrix(world, entity, blend).Translation : default;
                Check(entity, sound, placed, at);
                _loops[entity] = SyncLoop(entity, new Heard(sound, placed, at, now));
                _lastLoops.Remove(entity);
            }

            completed = true;
        }
        finally
        {
            EndSync(ref _loops, ref _lastLoops, completed, audio, static (audio, left) => audio.Loops.Stop(left.Voice));
        }
    }

    /// <summary>
    /// Starts the entity's loop, restarts it when it changed or was dropped, or moves it, with how fast it moves for
    /// the Doppler effect, and sets its volume.
    /// </summary>
    private PlayingLoop SyncLoop(Entity entity, Heard heard)
    {
        if (!_lastLoops.TryGetValue(entity, out PlayingLoop loop))
        {
            return StartLoop(heard);
        }

        if (loop.Voice == NoId || !loop.Plays(heard.Sound, heard.Placed))
        {
            return Restart(entity, loop, heard);
        }

        if (audio.Loops.WasDropped(loop.Voice))
        {
            // The voice limit dropped it. It comes back once the mixer has a slot free; until then nothing is
            // sent for it, so a full mixer isn't asked again every frame.
            return audio.Loops.TryClaimVoice() ? Restart(entity, loop, heard) : loop;
        }

        if (heard.Placed)
        {
            Follow(ref loop, heard);
        }

        if (loop.Volume != heard.Sound.Volume)
        {
            audio.Loops.ChangeVolume(loop.Voice, heard.Sound.Volume);
            loop.Volume = heard.Sound.Volume;
        }

        return loop;
    }

    /// <summary>Moves a placed loop when where it is, how fast it moves or its Doppler amount changed.</summary>
    private void Follow(ref PlayingLoop loop, Heard heard)
    {
        Vector3 velocity = loop.Motion.Update(heard.At, heard.Now);
        float doppler = heard.Sound.Doppler;
        if (loop.At == heard.At && loop.Velocity == velocity && loop.Doppler == doppler)
        {
            return;
        }

        audio.Loops.Move(loop.Voice, heard.At, velocity, doppler);
        loop.At = heard.At;
        loop.Velocity = velocity;
        loop.Doppler = doppler;
    }

    private static void Check(Entity entity, Sound sound, bool placed, Vector3 at)
    {
        CheckLevels(entity, sound);
        if (!AudioChecks.IsChannel(sound.Channel))
        {
            throw new ArgumentOutOfRangeException(nameof(sound), sound.Channel, $"Entity {entity.Id}'s Sound has Channel {sound.Channel}; it must be one of the Channel values.");
        }

        if (!(sound.Near >= 0) || !float.IsFinite(sound.Near))
        {
            throw new ArgumentOutOfRangeException(nameof(sound), sound.Near, $"Entity {entity.Id}'s Sound has Near {sound.Near}; it must be a distance of at least 0.");
        }

        if (!(sound.Far > sound.Near) || !float.IsFinite(sound.Far))
        {
            throw new ArgumentOutOfRangeException(nameof(sound), sound.Far, $"Entity {entity.Id}'s Sound has Far {sound.Far}; it must be finite and further than its Near, {sound.Near}.");
        }

        if (placed && !IsFinite(at))
        {
            throw new ArgumentOutOfRangeException(nameof(sound), at, $"Entity {entity.Id}'s Sound is at {at}, which isn't a finite position. Check its Transform and its parents'.");
        }
    }

    // The amounts that scale the sound, its volume and Doppler, must be finite and at least 0.
    private static void CheckLevels(Entity entity, Sound sound)
    {
        if (!(sound.Volume >= 0) || !float.IsFinite(sound.Volume))
        {
            throw new ArgumentOutOfRangeException(nameof(sound), sound.Volume, $"Entity {entity.Id}'s Sound has Volume {sound.Volume}; it must be a number of at least 0.");
        }

        if (!(sound.Doppler >= 0) || !float.IsFinite(sound.Doppler))
        {
            throw new ArgumentOutOfRangeException(nameof(sound), sound.Doppler, $"Entity {entity.Id}'s Sound has Doppler {sound.Doppler}; it must be a number of at least 0.");
        }

        if (!(sound.Pitch > 0) || !float.IsFinite(sound.Pitch))
        {
            throw new ArgumentOutOfRangeException(nameof(sound), sound.Pitch, $"Entity {entity.Id}'s Sound has Pitch {sound.Pitch}; it must be a number above 0.");
        }

        if (!(sound.PitchVariation >= 0 && sound.PitchVariation < 1))
        {
            throw new ArgumentOutOfRangeException(nameof(sound), sound.PitchVariation, $"Entity {entity.Id}'s Sound has PitchVariation {sound.PitchVariation}; it must be from 0 up to, but not including, 1.");
        }
    }

    private static bool IsFinite(Vector3 at) => float.IsFinite(at.X) && float.IsFinite(at.Y) && float.IsFinite(at.Z);

    private PlayingLoop Restart(Entity entity, PlayingLoop loop, Heard heard)
    {
        // Written back first, so a throw below leaves the entity tracked with no voice, not with a stopped one.
        audio.Loops.Stop(loop.Voice);
        loop.Voice = NoId;
        _lastLoops[entity] = loop;
        return StartLoop(heard);
    }

    /// <summary>Starts the loop still: its speed is known from the next frame on.</summary>
    private PlayingLoop StartLoop(Heard heard)
    {
        (Sound sound, bool placed, Vector3 at, double now) = heard;
        var motion = new HeardMotion();
        motion.Update(at, now);
        return new PlayingLoop
        {
            Voice = audio.Loops.Start(new SoundLoop
            {
                Clip = sound.Clip,
                Volume = sound.Volume,
                Channel = sound.Channel,
                At = placed ? at : null,
                Near = sound.Near,
                Far = sound.Far,
                Doppler = sound.Doppler,
                Pitch = sound.Pitch,
                PitchVariation = sound.PitchVariation,
            }),
            Clip = sound.Clip,
            Channel = sound.Channel,
            Volume = sound.Volume,
            Near = sound.Near,
            Far = sound.Far,
            Pitch = sound.Pitch,
            PitchVariation = sound.PitchVariation,
            Placed = placed,
            At = at,
            Doppler = sound.Doppler,
            Motion = motion,
        };
    }

    /// <summary>Sends what changed of the ambiences, heard by a camera at <paramref name="listener"/>.</summary>
    public void SyncAmbiences(Vector3 listener, float blend)
    {
        _heardAmbiences.Clear();
        foreach (var row in world.Query<Ambience>())
        {
            if (!WorldFrame.IsHidden(world, row.Entity))
            {
                _heardAmbiences.Add((row.Entity, row.First));
            }
        }

        if (_weights.Length < _heardAmbiences.Count)
        {
            Array.Resize(ref _weights, Math.Max(_heardAmbiences.Count, _weights.Length * 2));
        }

        for (int i = 0; i < _heardAmbiences.Count; i++)
        {
            _weights[i] = Weigh(_heardAmbiences[i].Entity, listener, blend);
        }

        AmbienceZoneWeights.Mute(_weights.AsSpan(0, _heardAmbiences.Count));

        bool completed = false;
        try
        {
            for (int i = 0; i < _heardAmbiences.Count; i++)
            {
                var (entity, ambience) = _heardAmbiences[i];
                _ambiences[entity] = SyncAmbience(entity, ambience, _weights[i].Weight);
                _lastAmbiences.Remove(entity);
            }

            completed = true;
        }
        finally
        {
            EndSync(ref _ambiences, ref _lastAmbiences, completed, audio, static (audio, left) => audio.Ambiences.Stop(left.Id));
        }
    }

    /// <summary>An ambience's priority and how much of it the camera hears, before the zones above quiet it.</summary>
    private (int Priority, float Weight) Weigh(Entity entity, Vector3 listener, float blend)
    {
        if (!world.Has<AmbienceZone>(entity))
        {
            return (0, 1f);
        }

        AmbienceZone zone = world.Get<AmbienceZone>(entity);
        Vector3 position = Vector3.Zero;
        Quaternion rotation = Quaternion.Identity;
        if (world.Has<Transform>(entity) && !Matrix4x4.Decompose(WorldFrame.WorldMatrix(world, entity, blend), out _, out rotation, out position))
        {
            // A zero scale leaves no turn to find, so the zone keeps the world's axes.
            rotation = Quaternion.Identity;
        }

        return (zone.Priority, AmbienceZoneWeights.Weight(zone, position, rotation, listener));
    }

    /// <summary>
    /// Starts the entity's ambience, restarts it when it changed, or sets its volume, which is its own volume times how
    /// much of it the camera hears. One the camera doesn't hear at all is stopped, so it holds no voices.
    /// </summary>
    private PlayingAmbience SyncAmbience(Entity entity, Ambience ambience, float weight)
    {
        if (!(ambience.Volume >= 0) || !float.IsFinite(ambience.Volume))
        {
            throw new ArgumentOutOfRangeException(nameof(ambience), ambience.Volume, $"Entity {entity.Id}'s Ambience has Volume {ambience.Volume}; it must be a number of at least 0.");
        }

        float volume = ambience.Volume * weight;
        if (!_lastAmbiences.TryGetValue(entity, out PlayingAmbience playing))
        {
            return StartAmbience(ambience.Value, volume);
        }

        if (playing.Id == NoId || playing.Value != ambience.Value || volume == 0f)
        {
            // Written back first, so a throw below leaves the entity tracked with no ambience, not with a stopped one.
            audio.Ambiences.Stop(playing.Id);
            playing.Id = NoId;
            _lastAmbiences[entity] = playing;
            return StartAmbience(ambience.Value, volume);
        }

        // Walking through a zone's fade changes its volume a little every frame. Each change restarts the mixer's 2 s
        // fade, which smooths it, but only a step of a hundredth is worth sending; the full volume always is.
        bool full = weight == 1f;
        if (full ? playing.Volume != volume : MathF.Abs(playing.Volume - volume) >= ambience.Volume / 100f)
        {
            audio.Ambiences.ChangeVolume(playing.Id, volume);
            playing.Volume = volume;
        }

        return playing;
    }

    /// <summary>
    /// Ends a sync: stops what it didn't meet, then makes what it met the ones playing. After a throw, what wasn't
    /// reached keeps playing as it was, rather than counting as removed.
    /// </summary>
    private static void EndSync<T>(ref Dictionary<Entity, T> met, ref Dictionary<Entity, T> last, bool completed, Audio audio, Action<Audio, T> stop)
    {
        foreach (var (entity, left) in last)
        {
            if (completed)
            {
                stop(audio, left);
            }
            else
            {
                met[entity] = left;
            }
        }

        last.Clear();
        (met, last) = (last, met);
    }

    /// <summary>Starts an ambience, unless it's silent: then it's only kept track of, and starts once it's heard.</summary>
    private PlayingAmbience StartAmbience(AmbienceRef value, float volume)
    {
        int id = volume > 0f ? audio.Ambiences.Start(value, volume) : NoId;
        return new PlayingAmbience { Id = id, Value = value, Volume = volume };
    }
}
