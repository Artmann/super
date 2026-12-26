# Audio

Super plays sound effects, music and ambiences, placed in the world or flat, on channels with their own volumes.
Sounds are named from content, the way models and images are.
Naming a sound reads and checks the file at once, so a missing or broken file stops the game with a `ContentException` that names it.

## Sounds and ambiences

```csharp
SoundRef pop = content.Sounds.Sound("sounds/pop.wav");
AmbienceRef forest = content.Sounds.Ambience("sounds/forest.ambience.json");
```

A name is the [path from the content root](content.md#names), and the file must have been cooked.
Naming the same file again gives the same ref.

### Formats

| Extension | Read |
| --- | --- |
| `.wav` | 16-bit and 32-bit float PCM, mono or stereo |
| `.ogg` | Vorbis, mono or stereo |
| `.mp3` | mono or stereo |

Any other extension, or a clip with more than two channels, is a `ContentException` naming the path.
Any sample rate up to 384 kHz works.

`content.Sounds.Read(path)` and `content.Sounds.Decode(bytes, name)` read a sound that wasn't cooked, such as one a player adds: see [Pictures and sounds from files](content.md#pictures-and-sounds-from-files).

Clips up to 10 seconds are decoded once and kept in memory, and longer ones are decoded as they play.
Music is always streamed.
Decoding as it plays makes garbage, so keep effects that play often under 10 seconds.

### Ambience files

An ambience is the sound of a place, such as wind and birds in a forest.
It's a JSON file, usually named `<name>.ambience.json`, with two kinds of sound.
Layers loop for as long as the ambience plays.
Scattered sounds are one-shots: every so often a random file from `files` plays, at a random volume and with its pitch moved a little.

```json
{
  "layers": [
    { "file": "ambient/wind.ogg", "volume": 0.6 },
    { "file": "ambient/birds.ogg", "volume": 0.3 }
  ],
  "scattered": [
    {
      "files": ["ambient/crow.wav", "ambient/owl.wav"],
      "every": [4, 12],
      "volume": [0.4, 0.8],
      "pitchVariation": 0.1
    }
  ]
}
```

| Key | Meaning | Default |
| --- | --- | --- |
| `layers[].file` | The clip to loop | required |
| `layers[].volume` | Layer volume, 1 is the clip's own level, not below 0 | 1 |
| `scattered[].files` | Clips to pick from, at least one | required |
| `scattered[].every` | `[min, max]` seconds between plays, min above 0 and not above max | required |
| `scattered[].volume` | `[min, max]` volume of each play, min not below 0 and not above max | `[1, 1]` |
| `scattered[].pitchVariation` | How far a play's pitch may move up or down, from 0 up to (not including) 1. 0.1 is 10% | 0 |

Both `layers` and `scattered` may be left out.

Each layer starts at a random point in its clip, so the ambience doesn't begin the same way every time.
Each scattered sound also gets a random spot between left and right.
Up to 8 ambiences can play at once.
Stopping one fades its layers out, and a scattered sound already playing finishes.
The random choices come from the game's audio random stream, so headless runs, screenshots and recordings hear the same ambience every run.

### Path rules

Paths inside an ambience file are relative to that file's folder, so `sounds/forest.ambience.json` naming `"ambient/rain.wav"` reads `sounds/ambient/rain.wav`.
`..` steps up a folder, and `\` works like `/`.
Paths given to `content.Sounds.Sound` and `content.Sounds.Ambience` are relative to the content folder.

A mistake in an ambience, such as `"every": [12, 4]`, a number outside the limits in the table, a missing file or invalid JSON, is a `ContentException`.
It names the ambience file, the field (for example `scattered[0].pitchVariation`) and what is wrong.

## Playing sounds

Ask for `Audio` in a constructor, as for `Content`, and play a clip once with `Play`:

```csharp
class Combat(Audio audio, Content content)
{
    private readonly SoundRef _click = content.Sounds.Sound("sounds/click.wav");
    private readonly SoundRef _hit = content.Sounds.Sound("sounds/hit.wav");

    public void Strike(Vector3 where)
    {
        audio.Play(_hit, at: where, pitchVariation: 0.05f);
    }

    public void ButtonPressed() => audio.Play(_click);
}
```

Without `at:` a sound is flat.
It keeps its own stereo, plays on the `Interface` channel and ignores the [time scale](#time-scale-and-pausing).

With `at:` the sound is placed in the world on the `Effects` channel, and heard from the camera.
It's at full volume within `near` metres, silent from `far` on, and panned by where it sits relative to the camera's facing.
A stereo clip placed in the world is folded to mono.

The interface's own clicks play on the `Interface` channel too; see [Sounds](interfaces.md#sounds) in the interface guide.

| Argument | Meaning | Default |
| --- | --- | --- |
| `at` | Where in the world, or null for flat | null |
| `volume` | 0 or more. 1 is the clip as recorded | 1 |
| `channel` | The channel to play on | `Interface` when flat, `Effects` when placed |
| `pitchVariation` | How far the pitch may move up or down each play, from 0 up to 1. 0.05 is ±5% | 0 |
| `near` | Full volume up to this many metres, 0 or more | 2 |
| `far` | Silent from this many metres, beyond `near` | 50 |
| `doppler` | How much the pitch follows the [Doppler effect](#doppler), 0 or more. 1 is as in air | 1 |
| `pitch` | The pitch to play at, above 0. 2 is an octave up and plays twice as fast; `pitchVariation` varies around it | 1 |
| `occlusion` | How much [walls in the way](#walls-that-muffle-sound) muffle a placed sound, from 0 (never) to 1 | 1 |
| `reverb` | How much of what its channel sends to the [reverbs](#reverb) the sound takes, from 0 (it stays dry) to 1 | 1 |

A value outside these limits, or an `at` that isn't a finite position, throws `ArgumentOutOfRangeException` naming the argument.

An exact `pitch` plays a clip as a note, such as stepping up a scale on quick repeats.
1.5 is a fifth up, and 2 to the power of n/12 is n semitones.

Pitch variation comes from audio's own random stream, never the game's `GameRandom`, so playing sounds can't change how a seed plays out.

`Play` can be called from `Update` and from interface handlers, and it never waits.

Up to 64 sounds play at once.
Past that the quietest sound gives way to a new one, or the new one isn't played if it's the quietest.
Music and ambience layers never give way.

## Sounds and ambiences on entities

For a sound that lasts as long as something exists, such as a humming machine or a stream, put a [`Sound`](ecs.md#sounds-from-entities) component on the entity.
Super plays it, moves it and stops it for you, so your code makes no sound calls:

```csharp
world.Add(machine, Transform.At(new Vector3(8f, 0f, 3f)));
world.Add(machine, new Sound(content.Sounds.Sound("sounds/hum.ogg"), Volume: 0.6f, Near: 3, Far: 30));
```

| Field | Meaning | Default |
| --- | --- | --- |
| `Clip` | The clip, which loops | |
| `Volume` | 0 or more | 1 |
| `Channel` | The channel to play on | `Effects` |
| `Near`, `Far` | Full volume within `Near` metres, silent from `Far` | 2, 50 |
| `Doppler` | How much the pitch follows the [Doppler effect](#doppler) as the entity moves, 0 or more | 1 |
| `Pitch` | How fast the clip plays, above 0: 2 is an octave up, 0.5 an octave down | 1 |
| `PitchVariation` | Moves the pitch up or down by up to this share each time the loop starts, from 0 up to but not including 1: 0.05 is ±5% | 0 |
| `Occlusion` | How much [walls in the way](#walls-that-muffle-sound) muffle it, from 0 (never) to 1 | 1 |
| `Reverb` | How much of what its channel sends to the [reverbs](#reverb) it takes, from 0 (it stays dry) to 1 | 1 |

With a `Transform`, the sound is placed where the entity is drawn and follows it, including through its `Parent`.
Without one it's flat, but unlike a flat `audio.Play` it still follows the time scale.

It fades in over 0.1 s.
Removing the component or destroying the entity fades it out, and so does giving the entity, or one of its parents, [`Hidden`](ecs.md).

Changing `Volume` fades to the new volume, changing `Occlusion` glides to it, and changing `Doppler` takes effect at once.
Changing `Clip`, `Channel`, `Near`, `Far`, `Reverb`, `Pitch`, `PitchVariation`, or whether the entity has a `Transform`, fades the old sound out and starts the new one.

With a `PitchVariation`, each loop draws its pitch once as it starts, so many entities with one clip don't sound alike, and it keeps that pitch while it plays.
A loop that comes back after the voice limit dropped it draws again.
The draw doesn't touch the game's random numbers.

A `Sound` dropped by the 64-voice limit comes back from the start of its clip once a voice is free.
A one-shot `audio.Play` that's dropped is just gone.

A bad value on a component, such as a negative `Volume` or a `Far` that isn't beyond `Near`, throws `ArgumentOutOfRangeException` naming the entity and the field.
The sounds already playing carry on, and once you fix the value the next frame picks up from there.

### A loop with no entity

When no entity is there to hold the sound, such as an engine that runs while a key is down, start the loop yourself and keep its handle.
`audio.Start` takes what a `Sound` takes and makes the same voice:

```csharp
SoundHandle engine;

if (input.Pressed(Key.W))
{
    engine = audio.Start(content.Sounds.Sound("sounds/engine.ogg"), at: ship.Position, near: 4, far: 60);
}

engine.Move(ship.Position, ship.Velocity);
engine.Volume(throttle, fadeSeconds: 0.2f);

if (input.Released(Key.W))
{
    engine.Stop(fadeSeconds: 0.5f);
}
```

| Call | What it does |
| --- | --- |
| `audio.Start(clip, at:, volume:, channel:, pitch:, pitchVariation:, near:, far:, doppler:, occlusion:, reverb:)` | Starts the loop, fading in over 0.1 s. With `at` it's placed, on `Effects`; without, flat on `Interface` |
| `sound.Stop(fadeSeconds: 0.3f)` | Fades it out and lets it go |
| `sound.Move(at, velocity)` | Moves a placed loop. The velocity, in metres a second, is what the [Doppler effect](#doppler) follows; leave it out and the pitch stays |
| `sound.Volume(volume, fadeSeconds: 0.1f)` | Fades to a new volume |
| `sound.IsPlaying` | False once it's stopped, and while the 64-voice limit has dropped it |

A handle that was stopped, the default `SoundHandle`, and one whose `IsNone` is true because all 1024 loops were taken, are ignored by every call, so none needs a check first.
A bad value, such as a negative volume or fade, still throws `ArgumentOutOfRangeException`, except on the default handle, which has no sound to check it for.

- A loop the voice limit dropped doesn't come back by itself as a `Sound` does: when `IsPlaying` turns false, stop it and start it again.
- A started loop doesn't stop when a [state](states.md) or a scene ends. Stop it there, or use a `Sound` on a scoped entity.
- Its `occlusion` can't be changed after it starts.
- There's no handle for a sound that plays once: `audio.Play` plays it to its end.

An [`Ambience`](ecs.md#sounds-from-entities) component plays an ambience, fading in and out over 2 s, for as long as the entity has it.
Tag the entity with `ScopedTo<TState>` and the ambience belongs to that [state](states.md), so leaving the state destroys the entity and the layers fade out:

```csharp
forest.OnEnter(Screen.Forest, () =>
{
    world.Spawn(
        new Ambience(content.Sounds.Ambience("ambience/forest.ambience.json"), Volume: 0.7f),
        new ScopedTo<Screen>(Screen.Forest));
});
```

### Ambience zones

Give an ambience's entity an `AmbienceZone` and it's heard only near a place, so walking from a forest to a river to a town blends birds, water and market chatter.
A zone is a box or a sphere, centred on the entity's `Transform` and turned with it:

```csharp
world.Spawn(
    new Ambience(content.Sounds.Ambience("sounds/river.ambience.json")),
    AmbienceZone.Box(new Vector3(4f, 30f, 80f), fade: 6f),
    Transform.At(new Vector3(-12f, 0f, 0f)));

world.Spawn(
    new Ambience(content.Sounds.Ambience("sounds/cave.ambience.json")),
    AmbienceZone.Sphere(radius: 10f, fade: 4f),
    Transform.At(caveMouth));
```

In a [scene file](ecs.md#scene-files) a zone is `"ambienceZone": { "size": [4, 30, 80], "fade": 6 }` or `"ambienceZone": { "radius": 10, "fade": 4 }`.

The camera hears the ambience in full inside the shape.
Outside, it gets quieter in a straight line over `fade` metres from the nearest point of the shape, so halfway through the fade it's at half volume.
A `fade` of 0 cuts it off at the edge.
The sizes are in metres and ignore the entity's scale.
Without a `Transform` the zone sits at the world's origin.

The ambience starts when the camera first hears any of it, and stops once it hears none, so zones far away hold no voices.
Its volume follows the camera with the same 2 s fade as a changed `Volume`, so a quick step across an edge doesn't jump.

Zones may overlap, and their ambiences then play together.
Give a zone a higher `Priority` to quiet the ones under it, such as a cabin inside a forest:

```csharp
world.Spawn(
    new Ambience(content.Sounds.Ambience("sounds/cabin.ambience.json")),
    AmbienceZone.Box(new Vector3(6f, 3f, 5f), fade: 2f) with { Priority = 1 },
    Transform.At(cabin));
```

A zone quiets each zone of a lower priority by as much as it's heard: in full inside it, and to three quarters of their volume when it's heard at a quarter.
Ambiences without a zone count as priority 0, so the cabin quiets them too.
When several zones are above one, the loudest of them counts, not their sum.

A negative or non-finite size, radius or fade throws `ArgumentOutOfRangeException` naming it.
The Forest example has a river along one side, which the circling camera hears come and go.

## Sounds from animation

Footsteps, swings and other sounds tied to a moment in a clip don't need code.
Name the sound on the clip's event, in the model's sidecar or with `rig.Event`, and it plays at the event's joint each time the clip passes it.
See [Sounds from events](animation.md#sounds-from-events).

## Music

```csharp
audio.Music(content.Sounds.Sound("music/forest.ogg"));
audio.Music(content.Sounds.Sound("music/battle.ogg"), fadeSeconds: 0.5f);
audio.Music(null);
```

One track plays at a time, looping, on the `Music` channel.
A new track cross-fades from the old one over `fadeSeconds` (2 by default), and the first track fades in over the same time.
Asking for the track that's already playing does nothing, so it's fine to call `Music` every tick from whatever decides the mood.
`Music(null)` fades the music out.
Asking for a track while it's fading out starts it again from the beginning.

## Channel volumes

Every sound plays on one of six channels: `Master`, `Music`, `Ambience`, `Effects`, `Interface` and `Dialogue`.
Each has a volume from 0 to 1, starting at 1, and `Master` scales all the others.
So a sound's loudness is its own volume × its channel × any [ducking](#ducking) × `Master`.
Play speech on `Dialogue`, with `channel: Channel.Dialogue` or a `Sound`'s `Channel`.

```csharp
audio.Volume(Channel.Music, 0.5f);
audio.Volume(Channel.Master, 0.8f);
float music = audio.Volume(Channel.Music);
```

A volume outside 0 to 1 throws `ArgumentOutOfRangeException` naming the channel.
Saving the player's choices is up to your game, for example with [user data](user-data.md).

## Ducking

Ducking dips one channel so another is heard over it, then brings it back.
Out of the box, `Music` goes down 10 dB (to about a third) and `Ambience` 6 dB (about half) while anything plays on `Dialogue`, so speech isn't lost under the score.

A duck goes down over its attack, 0.1 s unless you say otherwise.
It comes back over its release, 0.8 s, once the last sound on the other channel ends.
Where several ducks reach one channel, the deepest wins rather than adding up.

`audio.Duck` sets the rule for a pair of channels, replacing the one before it, and 0 dB removes it:

```csharp
audio.Duck(Channel.Music, by: Channel.Dialogue, decibels: -14, attack: 0.2f, release: 1.5f);
audio.Duck(Channel.Effects, by: Channel.Dialogue, decibels: -4);
audio.Duck(Channel.Ambience, by: Channel.Dialogue, decibels: 0);
```

A rule watches whether a sound is playing on the channel, not how loud it is, so a quiet line ducks as much as a shout.

For a big moment that isn't on a channel of its own, such as a boss's roar, `audio.DuckFor` dips a channel for a while.
It goes down over the attack, stays down until `seconds` have passed since the call, then comes back over the release.
Calling it again while one is under way keeps the deeper dip and the later end.

```csharp
audio.Play(roar, at: boss.Position, volume: 1);
audio.DuckFor(Channel.Music, -6, seconds: 2);
```

`Master` as either channel, decibels above 0, or a negative attack, release or `seconds` throws `ArgumentOutOfRangeException`.
Ducking a channel under itself throws `ArgumentException`.

## Effects

`audio.Effects` runs everything on a channel through filters, to muffle it, thin it out or change its tone:

```csharp
audio.Mix.Effects(Channel.Music, new ChannelEffects(LowPass: 800));
audio.Mix.Effects(Channel.Dialogue, new ChannelEffects(HighPass: 400, Middle: 6), fade: 0.3f);
audio.Mix.Effects(Channel.Music, default);
```

| Effect | What it does |
| --- | --- |
| `LowPass` | Cuts what's above this pitch, from 20 to 20,000 hertz: 500 is under water, 2000 through a door |
| `HighPass` | Cuts what's below this pitch, from 20 to 20,000 hertz: 400 is a small radio |
| `Bass` | Turns what's below 200 Hz up or down, from -24 to 24 decibels |
| `Middle` | Turns what's round 1 kHz up or down, from -24 to 24 decibels |
| `Treble` | Turns what's above 4 kHz up or down, from -24 to 24 decibels |

0 leaves an effect off, so `default` turns them all off.
Each call replaces the channel's effects, and they glide there over `fade` seconds, 0.1 unless you say otherwise.
On `Channel.Master` they reach the whole mix, the interface's clicks too.

### Reverb

A reverb adds the echoes of a space.
It's costly to run one for each sound, so sounds share a few: make one under a name, and send channels to it.

```csharp
audio.Mix.ReverbBus("hall", Reverb.Hall);
audio.Mix.Send(Channel.Dialogue, "hall", 0.5f);
audio.Play(narrator, channel: Channel.Dialogue, reverb: 0);
```

The channel itself stays as loud as it was, and the echoes come on top.
At 0.5 the reverb gets half of the channel, and at 0 none, so its echoes fade out.
A sound's own `reverb` scales what it sends, so the narrator above stays dry.
There can be four named buses.

`Reverb.Room`, `Reverb.Hall`, `Reverb.Cave` and `Reverb.Forest` are ready to use, and `with` changes one:

```csharp
audio.Mix.ReverbBus("vault", Reverb.Hall with { Decay = 4f, Damping = 0.2f });
```

| Setting | Meaning | Default |
| --- | --- | --- |
| `Decay` | How long the echoes take to fade by 60 dB, to a thousandth, from 0.1 to 20 s | 1.5 |
| `Size` | How big the space is, from 0 (a cupboard) to 1 (a cathedral) | 0.5 |
| `Damping` | How much faster the high notes die, from 0 (bare tiles) to 1 (thick carpet) | 0.5 |
| `PreDelay` | The gap before the first echo, from 0 to 0.25 s | 0.02 |
| `Level` | How loud the echoes are; at 1 about as loud as the sound itself, up to 4 | 0.4 |

Giving a bus other settings cuts off what still rang in it.
To change spaces while sounds play, use two buses and fade the sends.

### Reverb zones

Put a `ReverbZone` on an entity and the world echoes there, with no bus and no sends of your own.
It uses the same [`AmbienceZone`](#ambience-zones) shape as an ambience does, so a cave can have both its drips and its echo from one entity:

```csharp
world.Spawn(
    new Ambience(content.Sounds.Ambience("sounds/cave.ambience.json")),
    new ReverbZone(Reverb.Cave),
    AmbienceZone.Sphere(radius: 10f, fade: 4f),
    Transform.At(caveMouth));
```

The camera hears the echoes in full inside the shape, and less and less over `fade` metres outside it.
What sounds on `Effects` and `Dialogue` echoes; music, the interface and ambiences stay dry, as an ambience is usually recorded in its own space.
A zone of a higher `Priority` quiets the reverbs under it, so a hut can be dry in an echoing valley.
`Amount`, from 0 to 1, turns a zone's echo down.
Without an `AmbienceZone` the entity's reverb is heard everywhere, which suits a `Reverb.Forest` scoped to a state.

Up to four different reverbs can be heard from zones at once, and zones with equal settings share one.
A zone past that stays dry until another falls silent.

### Snapshots

A snapshot is a named set of volumes, effects and sends to blend to together, such as how everything sounds under water:

```csharp
audio.Mix.AddSnapshot("underwater", new AudioSnapshot()
    .Volume(Channel.Music, 0.4f)
    .Effects(Channel.Effects, new ChannelEffects(LowPass: 500))
    .Effects(Channel.Ambience, new ChannelEffects(LowPass: 300)));

audio.Mix.Snapshot("underwater", fade: 0.5f);
audio.Mix.Snapshot(null, fade: 0.5f);
```

One snapshot is on at a time, and `null` goes back to what the game set itself.
Volumes move in a straight line over the fade, and a cutoff evenly in pitch.
A snapshot's volume scales the channel's own, so the player's volume settings still count.
Its effects and sends stand in for the channel's own, and what it doesn't name stays as it was.
Asking for the snapshot that's already on does nothing, so it's fine to call it every tick.

### Keeping the mix from clipping

Many loud sounds at once add up to more than the speakers can take, and the peaks are cut off with a crackle.
A limiter turns the whole mix down for those moments instead:

```csharp
audio.Mix.Limit(-1);
audio.Mix.Compress(new Compressor { Threshold = -20, Ratio = 3, Gain = 4 });
```

`Limit` keeps every sample under a ceiling in decibels, where 0 is as loud as the speakers take.
What's under the ceiling isn't changed.
`Compress` turns down what's louder than `Threshold` so that `Ratio` decibels over it come out as one, and `Gain` turns the result up, which brings loud and quiet moments closer together.
`Attack` and `Release` are how fast it turns down and comes back, 0.01 and 0.2 s.
Both are off until you ask for them, and null turns them off again.

A value outside its limits throws `ArgumentOutOfRangeException` naming it.
An unknown bus or snapshot throws `ArgumentException` listing the ones there are.

## Time scale and pausing

Placed sounds follow [`GameTime.Scale`](getting-started.md#a-first-game).
Below 1 they play slower and lower, matching slow motion, and at 0 they pause where they are and carry on when the scale comes back.
A `Sound` component follows the scale too, even without a `Transform`.
Flat `audio.Play` sounds, music and ambiences ignore it, so a pause menu still clicks and the music keeps going.

A pause is a [state](states.md), so a pause screen freezes world sounds the same way it freezes the world, by setting `Scale` to 0:

```csharp
pause.OnEnter(Pause.Paused, () => time.Scale = 0);
pause.OnExit(Pause.Paused, () => time.Scale = 1);
```

## Doppler

A placed sound rises in pitch as it and the camera come together and falls as they part, so a cart rushing past sweeps down as it goes.
The change is kept within an octave either way.

Super works out the speeds itself, from where the camera and each `Sound` entity are drawn.
A sudden jump, such as a teleport or a camera cut, counts as standing still rather than as a swoop.
A one-shot `audio.Play(at:)` stays where it started, so only the camera's own movement bends its pitch.
Flat sounds have no Doppler.

Set `Doppler` on a `Sound`, or `doppler:` on `Play`, to 0 for a sound that should keep its pitch, such as a voice line following a character.
`audio.Doppler` scales it for every sound at once: 0 turns it off, and above 1 makes a cartoonish swoop.
It starts at 1, and a value below 0 throws `ArgumentOutOfRangeException`.

```csharp
audio.Doppler = 0.5f;
world.Add(cart, new Sound(rattle, Near: 4, Far: 60, Doppler: 1.5f));
```

## Walls that muffle sound

A monster behind a wall should sound dull and distant, not as if it's in the room.
Super doesn't know what your walls are, so tell it with an `IAudioOcclusion`, which answers how blocked the way from the camera to a sound is, from 0 (clear) to 1 (fully blocked).
A grid game can answer from its own cells:

```csharp
class DungeonWalls(Dungeon dungeon) : IAudioOcclusion
{
    // One wall between them takes half the sound away, and two or more take all of it.
    public float Occlusion(Vector3 listener, Vector3 source) =>
        MathF.Min(1f, dungeon.WallsBetween(listener, source) * 0.5f);
}

audio.Occlude(new DungeonWalls(dungeon));
```

A game with [physics](physics.md) can hand over a `PhysicsOcclusion`, which casts rays against the colliders on the layers you name:

```csharp
audio.Occlude(new PhysicsOcclusion(physics, layers: Walls | Doors));
```

It casts one ray to the sound and one to a point `spread` metres (0.5 by default) to each side of it, and answers with the share of them that are blocked, so a sound is partly muffled as it goes round a corner.
Leave the characters' layers out, or a monster's own collider blocks its growl.

A fully blocked sound goes through a low-pass filter at 800 Hz and gets 9 dB quieter.
Change that with `cutoff` and `decibels`; a lower cutoff is duller.
A partly blocked sound gets part of both.
Changes glide over 0.15 s, so a sound opens up as it comes through a doorway.

```csharp
audio.Occlude(walls, cutoff: 500, decibels: -12);
audio.Occlude(null);
```

Super asks about ten times a second for each placed sound the camera is within `far` of, always from the game's own thread, so the answer may read the game's state.
A sound is asked about before it's first heard, so it starts as muffled as it should be.
Flat sounds, music and ambiences are never muffled.
Set `Occlusion` on a `Sound`, or `occlusion:` on `Play`, to 0 for a placed sound that should cut through walls, or in between for one that's less affected.

The answer needn't go by the listener it's given.
With a camera high above the player, go by where the player stands instead, as the Rooms example does.

An answer outside 0 to 1 throws `InvalidOperationException` naming your class.
A `cutoff` outside 20 to 20,000 hertz, or `decibels` above 0, throws `ArgumentOutOfRangeException`.

## Speakers

Playing in the window sends the sound to the computer's default sound device through OpenAL Soft, which ships with Super, so there's nothing to install.
Sound runs on its own thread, so a slow frame doesn't make it stutter.
Screenshots, recordings, profiles and `HeadlessGame` runs never open the device.

A computer set up for quad, 5.1 or 7.1 speakers gets sound for all of them: a sound in the world comes from the two speakers it's between, so one behind the camera is heard behind the player.
Flat sounds, music and ambiences stay on the two in front, and [echoes](#reverb) come from all round.

### Headphones and other choices

Headphones can put a sound anywhere round the head, behind and above too, but a computer can't tell them from speakers, so let the player say so in your settings:

```csharp
audio.Mix.Speakers = Speakers.Headphones;
```

| Choice | What the player hears |
| --- | --- |
| `Auto` | However the sound device is set up: stereo, quad, 5.1 or 7.1. This is the default |
| `Stereo` | Two speakers in front, whatever the device has |
| `Headphones` | Each sound in the world as the two ears would hear it from where it is |
| `Quad` | Two speakers in front and two behind |
| `Surround51` | Left, right and centre in front, and two at the sides towards the back |
| `Surround71` | As 5.1, with two at the sides and two behind |

Super saves the choice with the player's [user data](user-data.md), in `AudioSpeakers.json`, so it's there the next time.
It can change at any time, with a gap of about 40 ms when the number of speakers does.
A choice with more speakers than the device has is folded into the ones there are.
A [browser](web.md#sound) always gets two channels, so there every choice but `Headphones` is stereo.

To try one without saving it, use `--speakers headphones`, or `stereo`, `quad`, `5.1` or `7.1`; see [command-line.md](command-line.md).

### Recording

`--record` and `GameCapture.StartRecording` put the game's sound in the video; see [command-line.md](command-line.md#videos).
In live play the speakers go quiet while a recording runs.

A recording is in stereo, with the other speakers folded in: the centre on both sides and the back and sides on their own, each 3 dB down.
Set `audio.Mix.RecordsAllSpeakers = true` before it starts for a channel for each speaker in `audio.Mix.Speakers`, as `--speakers 5.1` with `--record` does.
With `Headphones` the recording is what the headphones play.

### No sound device

If there's no sound device, or it won't open, the game still runs silently and prints one line saying why:

```
No sound device (the default device didn't open); playing silently.
```

Everything else carries on as if it were heard, so sounds still start, move and end on time.

If a sound fails while it plays, such as a streamed `.ogg` with a damaged part, that sound stops and the others carry on.
The game prints a line such as `A sound failed and stopped (1 so far): ...` with the reason.
If the device itself fails while playing, the game prints `Sound stopped: ...` once and carries on silently.

## In tests

There's no sound card in a test, and none is needed.
`run.Sounds` lists what the mixer is playing.
Each `PlayingSound` has its clip path, channel, whether it loops, its gain (volume × fade × distance × muffling × channel × `Master`), its pan from −1 (left) to 1 (right), how many seconds into the clip it is and how muffled it is by [walls](#walls-that-muffle-sound), from 0 to 1.
Audio moves on by exactly one tick each tick, so fades and lengths can be checked to the tick.

```csharp
run.Ticks(1);
PlayingSound hit = Assert.Single(run.Sounds);
Assert.Equal("sounds/hit.wav", hit.Clip);
Assert.Equal(Channel.Effects, hit.Channel);
Assert.True(hit.Pan < 0);
```

A sound started in an `Update` shows in `run.Sounds` after that tick, and starts moving on the tick after.

## Example

The [Forest example](../examples/Forest) puts it together.
It has rain and wind as an ambience scoped to the forest state, music, and a builder whose `Sound` component is added while hammering and removed while walking.
The circling camera passes through a cave with a `ReverbZone`, where the hammering echoes.
Press `Space` for a flat click, `1` to `4` to cycle the channel volumes and `P` to pause with `Scale` 0.
Press `B` to stand in the clearing and turn round on the spot, so the hammering goes behind you: try it with `--speakers headphones`.
Its tests in [tests/Forest.Tests](../tests/Forest.Tests) check the layers, the hammering and its pan with `run.Sounds`.

The [Rooms example](../examples/Rooms) has a music box behind a wall in the house, muffled until the player stands by the doorway.
Run it with `--script music-box` to walk past the doorway and back.
