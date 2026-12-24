namespace Super;

/// <summary>
/// Makes an entity play a looping sound for as long as it has this. With a <see cref="Transform"/> (and a
/// <see cref="Parent"/>, as for drawing) the sound sits where the entity is drawn and
/// follows it; without one it's flat. It fades in over 0.1 s when added and out over 0.3 s when removed or when its
/// entity goes, and it pauses and slows with <see cref="GameTime.Scale"/>. Near and Far are the distances, in
/// metres, within which it's at full volume and beyond which it's silent. Doppler is how much a placed sound's pitch
/// rises as it and the camera come together and falls as they part: 1 as in air, 0 not at all. Pitch is how fast the
/// clip plays, above 0: 2 is an octave up, 0.5 an octave down. PitchVariation, from 0 up to but not including 1, moves
/// it up or down by up to that share each time the loop starts, so many copies of one clip don't sound alike: 0.05 is
/// ±5%. Occlusion is how much of what stands in the way of a placed sound counts, from 0 (it's never muffled) to 1; see
/// <see cref="Audio.Occlude"/>.
/// </summary>
public record struct Sound(SoundRef Clip, float Volume = 1, Channel Channel = Channel.Effects, float Near = 2, float Far = 50, float Doppler = 1, float Pitch = 1, float PitchVariation = 0, float Occlusion = 1);

/// <summary>
/// Makes an entity play an ambience for as long as it has this: it fades in over 2 s and out over 2 s. Put it on an
/// entity with <see cref="ScopedTo{TState}"/> and the ambience belongs to that state, or an <see cref="AmbienceZone"/> and
/// it's heard only near a place. It sits on <see cref="Channel.Ambience"/> and ignores <see cref="GameTime.Scale"/>.
/// </summary>
public record struct Ambience(AmbienceRef Value, float Volume = 1);
