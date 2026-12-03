# Audio design

The reasons behind the audio.

## Decisions

These are decided.

| Area | Choice | Why |
| --- | --- | --- |
| Audio mixing | Super's own `Mixer` writes 48 kHz stereo floats into a span, with a fixed 64 voice slots; OpenAL only plays the result. See [Audio mixer](#audio-mixer) | The same code runs with a device or without one, so headless runs and tests hear exactly what a player would, sample for sample |

## Audio mixer

`Mixer` (in `src/Super/Audio`) owns every playing voice. `Mix(span)` clears the span,
adds each voice into it and moves the sample clock (`Clock`, frames mixed) on by the
span's frame count. It hands the work to a few parts: `VoiceBank` holds the 64 voice
slots, `AmbienceBank` the 8 ambience players, `MixListening` the channel volumes, listener
and world rate (`Mixer.Listening`), and `MixFailures` the failure count (`Mixer.Failures`).
Each `Voice` reads its clip through a `VoiceSource`, which keeps a `VoiceBuffer` of source
frames and the cursor. It allocates nothing: voices live in 64 slots made up front, each
with its own read buffer, and a slot keeps the reader of the last decoded clip it played
and rebinds it for the next one. A streamed clip (over 10 s) opens a decoder when it
starts, which is the one allocation allowed, and disposes it when the voice ends or is
cut for a newer one. A decoder that throws as it is disposed is ignored, so it can't stop
the next sound starting. A looping clip goes back to its start with `Seek(0)`; nothing else seeks while mixing.
`Seek(0)` rewinds the decoder the voice already has rather than opening a new one, which
for an ogg costs about 800 KB of codebooks. NVorbis rewinds exactly unless all the audio
is in one Ogg page (a second or so, never a streamed clip), where it starts a packet late,
so the ogg reader reopens only then. An exact seek anywhere else decodes forward from the
start, because both decoders' own seeks land off. The decoders themselves allocate as they
decode (NVorbis about 10 bytes a frame, and about 25 KB per rewind; NLayer a few tens of KB
per pass), so a streamed compressed clip is the one place mixing still allocates.

**Gain.** A voice's gain is its volume × its fade × distance falloff × its channel × its
channel's ducking × Master (a voice on `Master` is scaled once). Volume and fade move per frame along
straight ramps, so a fade-in of 0.1 s is exactly 0.5 at 2400 frames. Channel volumes,
the listener and voice positions are read once per `Mix` call, and each voice's left and
right gain is worked out from them. A voice ramps those two gains in a straight line from
where the last block left them to this block's values, frame by frame, so a camera turn,
a moving source or a channel change never steps at a block edge (that would be zipper
noise). A voice's first block starts at its gains, so there is no fade from 0 beyond its
own fade-in. Once the gains are steady the ramp is flat and the output is exact.

**Ducking.** `Ducking` (`MixListening.Ducks`) holds a rule for every target and trigger
channel pair and one moment (`DuckFor`) per channel, in arrays made up front. Each has a
depth from 0 to 1 that moves in a straight line, by `frames / attack frames` per block
towards 1 while it's on and by `frames / release frames` towards 0 while it's off, and the
duck's decibels scale with the depth, so the level glides evenly in dB. At the start of
each `Mix`, after the ambiences start their voices, `VoiceBank.ChannelsPlaying` makes a
bit mask of the channels with an active voice that isn't stopping, `Ducking.Update` moves
every depth on by the block and keeps the deepest dB per channel as a gain, and
`ChannelGain` multiplies it in. So a rule is set off by any voice on its trigger, not by
its level, and the dip steps per block; the voice's gain ramp spreads each step over the
block. A moment is on while the clock is before its end, and once it is past its end and
back to depth 0 its dB is cleared, so the next `DuckFor` takes its own dB rather than the
deeper of the two. The default rules (Music −10 dB and Ambience −6 dB under Dialogue,
0.1 s attack, 0.8 s release) are set in the constructor.

**Pitch and rate.** Each output frame steps through the source by
`clip rate / 48000 × pitch × doppler`, times the world rate for voices that follow `Scale`, and
reads between source frames with linear interpolation. So a 44.1 kHz clip plays at its
own length and pitch. At a world rate of 0 a voice holds its place and is silent, then
carries on from the same frame. Fades still run while it's held. So a pause doesn't
click, the voice fades out over 5 ms (240 frames) while it keeps playing at its last
speed, and fades back in over 5 ms when it resumes.

**Doppler.** A placed voice carries a velocity and a Doppler amount (`VoiceStart.Doppler`,
0 for music, ambiences and anything else the mixer starts itself), and the listener carries a
velocity. `MixListening.Doppler` scales both velocities by the voice's amount times the global
`Audio.Doppler`, and `Spatial.Doppler` turns them into
`(c + v_listener·d) / (c + v_source·d)`, with `d` the unit vector from listener to source and
c = 343 m/s. The source's part is held to at least −c/2 so the divisor stays positive, and the
result is clamped to 0.5..2. It is worked out once per block, like the gains, so it steps at
block edges; the velocities it comes from are smoothed, so the steps are small. The mixer
never works out a speed: positions reach it at uneven times, so the game thread does that
(`HeardMotion`), from the drawn positions and `ViewClock.Now`, and sends the velocity with
each `Listener` and `MoveVoice` command. `HeardMotion` smooths exponentially with a 0.1 s
time constant, snaps below 0.01 m/s to still (so a stopped entity stops sending moves), and
treats a move faster than 100 m/s, or any move with no time passing, as a jump that resets
the velocity to 0. A one-shot voice has no velocity of its own.

**Placing.** A voice with a position is folded to mono, `(L + R) / 2`, then scaled by
the falloff and panned. A voice without one keeps its own stereo and isn't panned.

- Falloff is 1 up to `near`, 0 from `far` on, and `(near/d − near/far) / (1 − near/far)`
  in between: the inverse-distance curve, shifted and stretched to reach 0 exactly at
  `far`. With near 2 and far 50 that's 0.48 at 4 m and 0.17 at 10 m.
- Pan is the dot of the direction to the source with the listener's right,
  `normalize(cross(forward, up))`, from −1 (left) to 1 (right). It's 0 at the listener
  and when looking straight up or down.
- Equal-power panning: left `cos((pan + 1)·π/4)`, right `sin((pan + 1)·π/4)`, so the centre
  is 0.707 on each side and a sound keeps the same power as it moves across.

**Voice limit.** With all 64 slots taken, starting a voice drops the quietest voice
that isn't music or an ambience layer, judged by the volume it's heading for × falloff × channel (a stopping
voice counts at its current fade). If the new voice would be quieter than every
candidate, or every voice is protected, the new one is dropped instead and `Start` returns
`Mixer.Dropped` (−1). Music and ambience layers are never dropped, and starting one drops
the quietest other voice whatever its own volume. A dropped voice is cut at once, without a
fade, since its slot is needed now. A voice can carry a `Tag` (the game's id for it); when
the limit drops a tagged voice, refused at its start or cut for a newer one, the mixer calls
`OnDropped` with the tag. Voices that end or fail aren't reported.

**Voice ids.** An id is the slot in the low 8 bits and the slot's start count above
them. An id kept after its voice ended can't reach the next sound in that slot, and calls
on unknown, ended or dropped ids do nothing.

**Bad voices.** A voice whose reader throws while mixing (say a corrupt frame far into a
streamed ogg) is ended and the rest carry on. Only the clip's reader is guarded, so any
other exception still reaches the caller. `Mixer.Failures` (`Failed` and `LastMessage`)
counts these, skipped scattered sounds, and ambience layers that found no free voice
(`Tally`). The device's audio thread logs a line when the count grows; manual
mixing (headless, tests) logs nothing. Starting a voice opens its reader before the
slot is marked in use, so a clip that fails to open throws from `Start` and leaves the
slot free; a voice that was to be dropped for it keeps playing until the new one has begun.

**Ambience.** `StartAmbience(definition, volume, fadeSeconds)` makes the layers and
scattered timers of an `AmbienceDefinition` and returns an id (`NoAmbience`, −1, when
`MaxAmbiences`, 8, are already playing). `SetAmbienceVolume` and `StopAmbience` take that
id; stale or unknown ids do nothing. The mixer is built with a `RandomStream` (the game
gives it `new GameRandom(seed).Stream("audio")`, never its own), and everything random
below comes from it, so one seed gives the same ambience every run.

- Each layer is a looping voice on the Ambience channel at `layer volume × ambience volume`,
  fading in over `fadeSeconds`, starting at a random frame of its clip. A decoded clip
  just starts its cursor there; a streamed clip uses its decoder's own seek
  (`ISampleReader.SeekNear`) once, as the ambience starts. That is quick but lands a little
  off (a few dozen frames for an ogg, up to 1152 early for an mp3), which a random start
  doesn't mind. Decoding up to the frame, as an exact seek does, could take longer than the
  speakers' buffer.
- Each scattered entry waits a random `MinSeconds..MaxSeconds` of the sample clock, then
  plays a random one of its clips once, at a random volume within its range times the
  ambience volume as it is at that moment (it rises from 0 over `fadeSeconds` with the
  layers, so a scattered sound during the fade-in is quiet too), pitch `1 ± PitchVariation`, and a random flat pan in −0.8..0.8 (the
  balance law `Spatial.Balance`: both ears at 1 in the centre, the far ear turned down),
  and waits again. The next wait counts from the time it was due, not from when the block
  happened to start, so the gaps don't drift. A sound starts at the start of the block
  that it is due in, so it starts early, by less than one block.
- Ambience voices count against the 64 slots and show up in `Snapshot`. Layers are
  protected from the voice limit like music; scattered sounds are ordinary voices and can
  be dropped. If a layer can't start, the layers already started are stopped and the
  error reaches the caller of `StartAmbience`. A layer the limit refuses, which only
  happens when all 64 voices are music or layers, is counted in `Mixer.Failures` and the
  rest of the ambience plays. If a scattered sound can't start (say its
  clip fails to open), that one play is skipped and the next is timed as usual.
- `SetAmbienceVolume` fades the layers (and the volume new scattered sounds use) to the new
  level over the seconds given. A scattered sound already playing keeps the volume it began with.
- `StopAmbience` fades every layer out over the seconds given and starts no more
  scattered sounds. A scattered sound already playing plays to its end without a fade.
- Nothing allocates while mixing: the players are made when the mixer is built, and their
  layer and timer arrays only grow when an ambience starts, and every voice slot holds a
  decoded-clip reader from the moment the mixer is built. Streamed clips are the
  exception: one opens a decoder as it starts, and the decoders allocate as they decode
  (see the audio mixer section above).

A voice that isn't looping is removed when its clip runs out. `Stop` fades the voice to
0 over the seconds given (0 removes it at once) and removes it then.

## Audio service

`Audio` (in `src/Super/Audio`) is what games call. The game thread never touches the
`Mixer`: every change (starts, stops, volumes, positions, channel volumes, the
listener, the world rate, ambiences) becomes an `AudioCommand` pushed into
`AudioCommands`, and the mixer side applies them in order before it mixes. `Audio` keeps
the public calls (`Play`, `Music`, `Volume`) and the frame's `EndFrame` and `Advance`, and
hands the rest to its parts: `Audio.Loops` (`AudioLoops`: loops and music) and
`Audio.Ambiences` (`AudioAmbiences`) on the game thread, `Audio.Device` (`AudioDevice`: who
mixes, and the recording), and `Audio.Mixing` (`AudioMixing`: the mixer side, which owns the
`Mixer` and applies commands through `MixCommandApplier`).

**The command ring.** `AudioCommands` is a single-producer single-consumer ring of 4096
commands, made once. The producer's pushes stay hidden until `Publish`, so a frame's
changes arrive together. Its counters only grow, so full and empty can't be confused. A
push into a full ring drops the command and counts it (`Audio.Commands.Dropped`); the game
thread never waits. The size is far beyond any normal frame, and a dropped command is
recovered from where it matters. A dropped start frees its id again and returns −1; for
music, the next `Music` call with that track tries again. A dropped stop would leave a
loop, an ambience or a protected music track playing for ever. So when a start reaches a
mixer-side slot that still holds a game id, that id's stop must have been dropped, and the
old voice or ambience is stopped over 0.3 s before the slot is reused. Ids are freed and
taken last in, first out, so the next start usually lands in that slot soon after.
`TryPop` clears each slot it reads, so the ring doesn't keep an ambience definition alive.

**Ids.** `Loops.Start`, `Ambiences.Start` and `Music` pick ids on the game thread from
preallocated pools (`AudioIdPool`; 1024 voice ids, 64 ambience ids): a slot in the low 16 bits and the
slot's use count above, as in the mixer. They return at once, with no round trip.
Releasing an id frees it straight away, which is safe because the ring keeps order: the
stop reaches the mixer before any later start in that slot. The game side ignores calls
on ids it doesn't hold. The mixer side keeps, per slot (`MixIdMap`), the game id last started there and
the mixer voice or ambience id it got, `Mixer.Dropped` or `Mixer.NoAmbience` if the
mixer refused it. A command reaches a mixer voice only if its game id matches the one
stored, so a command whose start was dropped can't reach an older sound. One-shots have
no id and no mapping. A start whose clip fails to open is counted in the mixer's
`Failures` and mapped to `Dropped`, so one bad clip can't stop the mixer.

**Fades.** Loops fade in over 0.1 s, change volume over 0.1 s and fade out over 0.3 s.
Ambiences fade in, change and fade out over 2 s. Music cross-fades over `fadeSeconds`:
the old track's voice stops with that fade and the new one starts with it as its fade-in.
Music takes its ids from the same pool as loops.

**Sounds from entities.** `SoundSync` (in `src/Super/World/Audio`) is an `IDrawHook` that
`HostServices` registers for every game. After each frame's Draw it walks the entities with `Sound` and
with `Ambience` and compares them with what it sent last frame, keyed by `Entity` (id and
generation, so an id reused in the same tick is a new sound). Per entity it remembers the
loop's id and the clip, channel, near, far, volume, Doppler amount, world position and
velocity it last sent, and a `HeardMotion` that turns the drawn positions and
`ViewClock.Now` into a velocity. A new entity starts a loop, still, a changed
clip/channel/near/far/placement stops and restarts it, a changed position, velocity or
Doppler amount sends `Move` (an exact compare) and a changed volume sends
`ChangeVolume`; whatever wasn't seen is stopped. A still entity sends nothing, which
matters because draw hooks run every frame while the ring drains once a tick in manual
mode (`Audio.Commands.Written` is what the test reads). Two dictionaries swap roles each
frame so nothing allocates once warm. The position is `WorldFrame.WorldMatrix`, the
same transform, blend from `LastTick` and `Parent` chain the world draws models with. A start that
returned id -1 is tried again next frame. A loop the voice limit dropped is started again
(stopped, then started under a fresh id) once the mixer has a slot free. The mixer side
tags each loop's voice with its game id, and `OnDropped` writes that id into the
`VoiceDropReport` shared by both sides, per slot, with a volatile write; `Audio.Loops.WasDropped(id)`
compares it on the game thread, and taking an id clears its slot, so a stale entry can't match a
new id. After each `Render` the mixer side publishes how many slots are free and bumps a mix count;
`Audio.Loops.TryClaimVoice` lets the game claim each of those free slots once until the next mix.
So restarts follow free slots instead of retrying every frame against a full mixer. A
restarted loop usually lands in a free slot, but a one-shot sent in the same frame can take
it first, and then the loop cuts the quietest voice, which is reported and comes back in its turn.
A dropped `Move` or `ChangeVolume` is not resent until the
value changes again. Values are checked before `Audio` is called, so a bad one throws an
`ArgumentOutOfRangeException` naming the entity and field; a `finally` still completes the swap and
keeps entities not yet reached tracked as they were, so the next frame neither restarts nor leaks.

**Randomness.** `Audio` is built with an audio seed and makes `new GameRandom(seed)`
from it: the `"audio"` stream goes to the mixer (ambiences) and `"audio pitch"` stays on
the game thread for `Play`'s pitch variation. Two streams, because each is used by one
thread only. `GameHost` takes `int? audioSeed`; null is 1. `Game.Run`
passes `Random.Shared.Next()` for live play only, so screenshots, recordings, profiles,
headless runs and tests all sound the same each run.

**The game loop.** In `GameLoop.Draw`, through `LoopDraw`: `WorldFrame.Describe`, which draws the world's entities, then the game's optional `Draw`, then a playing cutscene's
camera, then every `IDrawHook.AfterDraw(view)`, then `Audio.EndFrame(View.Shot,
Time.Scale)`, which pushes the listener (the camera's position, facing `Target −
Position`) and the world rate and publishes the frame's commands. In manual mode
(`Audio.Device.Manual`: no device, or the device paused) `GameLoop.Tick`, through `LoopTick`, calls
`Audio.Advance(TickSeconds)` before `Update`. `Advance` publishes anything still queued, as
a frame would, so ticks with no `Draw` between them lose nothing; then `AudioMixing.MixFor`
drains the ring and mixes `round(seconds × 48000)` frames into a scratch buffer in blocks of up to 2048,
carrying the fraction of a frame to the next call so a long run doesn't drift. The mix
itself is thrown away. A sound started in `Update` is handed over at that tick's `Draw` and
first mixed by the next tick's `Advance`. `AudioMixing.Render(span)` drains then mixes one span; it's
the one call the audio thread makes.

**Reading it.** `Audio.Playing` (manual mode only, else `InvalidOperationException`)
drains what's been published, so it shows what the mixer has been told so far, and
copies `Mixer.Snapshot` into a new list. `HeadlessRun.Sounds` returns it.
`Audio.Mixing.Clock` is the mixer's sample clock (`Mixer.Clock`, a volatile field), the
one piece of mixer state any thread may read.

## Audio output

`DeviceOutput` (in `src/Super/Audio/DeviceOutput.cs`) plays the mix through the speakers.
`Game.Run` calls `Audio.Device.Open(Console.Error)` just before
`window.Run`, so only live play opens a device; screenshots, recordings and profiles
return earlier and stay manual. `Open` returns false and stays manual if the device
won't open, so the game loop keeps advancing the mixer per tick and voices still end on
time. It writes one line, `No sound device ({reason}); playing silently.`, where the
reason is the exception message from opening. Tests force this with `openOverride`, a
`Func<string?>` whose non-null result fails the open with that reason.

**The device.** `OpenAlSpeakers` opens the default device through OpenAL Soft
(`Silk.NET.OpenAL` with the `Silk.NET.OpenAL.Soft.Native` binaries, so nothing has to be
installed), asks for a 48 kHz context, needs `AL_EXT_float32` and queues
`AL_FORMAT_STEREO_FLOAT32` buffers on one source: 4 buffers of 512 frames, about 43 ms.
OpenAL only plays what Super mixed; none of its 3D features are used. It sits behind
`IAudioSink` (`Free`, `Queue`, `KeepPlaying`), so tests run the real audio thread into a
stand-in with no sound card.

**The audio thread.** `DeviceOutput` starts one background thread, "Super audio", above
normal priority. Each pass it asks the sink how many buffers have finished playing,
renders one 512-frame block through `AudioMixing.Render` for each (which drains the command
ring, then mixes) and queues it, then makes sure the source is playing. It then waits
up to 2 ms (often about 15 ms on Windows) on an event that `Resume` and `Dispose` set. If
it falls behind, every processed buffer is refilled in one pass, and a source that ran
dry and stopped is played again, so it never stays stopped. It allocates nothing per
pass. After each pass it compares `Mixer.Failures.Failed` with the count it last saw, and
when it grew writes `A sound failed and stopped ({count} so far): {LastMessage}` to the
log given to `Open`, a plain `WriteLine` inside a `try` (`AudioThreadLog`). Anything else that throws
on the thread is caught: it logs `Sound stopped: {message}` and stops rendering for good,
because the mixer may be half way through a change; the game carries on in silence. The
thread stays alive and keeps emptying the command ring with `AudioMixing.Discard()`, so the
game's commands don't pile up and count as dropped. `OpenAlSpeakers.Queue` checks
`alGetError` after queueing and throws on an error, which lands here, so a device error
gives exactly one line. If opening fails part way, `Open` deletes whatever source and
buffers it made before closing the context and device.

The pass itself is `SinkFill.Pass` (in the same file), which `PumpedOutput` shares: the block
buffer, the log and the broken flag live there, and `DeviceOutput` only adds the thread, the
lock and the wake event. Both are `IMixOutput` (`Pause`, `Resume`, `Dispose`), which
`AudioDevice` holds.

**Known limit.** The four buffers hold about 43 ms, and the thread wakes about every
15.6 ms (the Windows timer tick), so there is about 27 ms of margin before the speakers
run dry. A long pause, such as a big garbage collection, can use that up and cause an
audible gap. The thread recovers on its next pass.

**Handing the mixer over.** Each pass runs while holding a lock. `Pause` takes the same
lock and sets a flag, so when it returns the thread has finished its block and won't
touch the mixer until `Resume` clears it; the lock also makes each side's writes to the
mixer visible to the other. `Audio.Device.Pause()` pauses and makes `Manual` true, so
`Advance`, `Playing` and `Render` work on the calling thread and the game loop advances
the mixer per tick again. `Audio.Device.Resume()` hands it back. Both do nothing without
a device. Pausing is the one time the game thread waits on the audio thread, for at most
one block; it's there for recording sound from live play. The speakers run dry while paused, and the
first pass after `Resume` refills them and starts the source again.

A browser tab has one thread for sound and everything else, so `WebGame.Start` gives `UseOutput` a
`WebSpeakers`, an `IPumpedSink`, and that overload of `UseOutput` makes a `PumpedOutput` instead
of a `DeviceOutput`: no thread, and the state is `Playing` as with a device, so `Manual` is false.
`BrowserPlay.Frame` calls `Audio.Device.Pump(seconds)` after `Draw`, which hands over the
frame's sounds; `Pump` does nothing unless the state is `Playing` and the output is pumped, so
while paused the game loop mixes as usual. Each pump asks the sink how many frames it still
holds (`Queued`) and runs a `SinkFill.Pass` with the 512-frame blocks, rounded up, that bring it
to the lead. The lead is half again the slowest recent frame, between `LeastLead` (100 ms) and
`MostLead` (300 ms); the slowest frame is forgotten at 50 ms a second of play, and a frame counts
as 250 ms at most, so one stall doesn't hold the lead up for long. A machine whose frames come
120 ms apart, as headless Chrome's do for Forest without AOT, plays 180 ms behind instead of
breaking up. `WebSpeakers` gathers a pass's blocks and sends them in one `[JSImport]` call
as a `Span<byte>` memory view, which `audio.js` copies into a `Float32Array` and posts, with its
buffer transferred, to the `super-speakers` AudioWorklet in `audio-worklet.js`. The worklet
plays its queue of blocks in 128-frame quanta, writes silence when it runs out, and counts an
underrun each time it goes from playing to short. How far ahead the speakers are is worked out
on the page, not asked of the worklet: `audio.js` keeps the context time its last frame sent
will have played by, moved up to `currentTime` when the worklet ran dry, so `ahead()` is that
less `currentTime`, in frames. It returns -1 until the AudioContext runs, which browsers allow
only after a click or key (`audio.js` resumes it on the first `pointerdown` or `keydown`). The
sink's `Playing` is false then, and each pump mixes the frame's seconds, up to 0.25, and drops
them, as manual play does, so sounds keep time with the game. A shot (`BrowserPlay.Shot`)
pauses the device first, so its ticks mix by hand as a desktop shot does, and the page doesn't
make an AudioContext for one.

**Recording.** `Audio.Device.StartRecording(wavPath)` makes the audio manual (pausing a device
if there is one, which `Audio.Device.StopRecording()` resumes) and opens an `AudioRecording`, a
48 kHz stereo float WAV writer. `Advance` writes each block it mixes to it from the
scratch buffer it already uses, so nothing is allocated per tick, and the fractional
frames carried between ticks mean the file holds exactly the frames the clock mixed.
`StopRecording` goes back and fixes the header sizes. `GameCapture` starts it when the video gets its first frame
and stops it first in `StopRecording`, in a `finally` so the video is still finished; then `VideoFile.AddSound` runs
`ffmpeg -nostdin -y -i video -i wav -c:v copy -c:a aac -shortest` into a temp file beside the
video, moves it over the video and deletes the WAV. On any failure it deletes the temp
file, keeps both and writes the one-line message. Tests give it a stand-in for the
ffmpeg run.

**Closing.** `GameHost.Dispose` calls `Audio.Device.Close()` before the services go: it stops
the thread, joins it, closes the source, buffers, context and device, then
`Mixer.StopAll()` ends every ambience and voice, so streamed clips close their readers.
`Audio.Device.Close()` runs inside a `try`, so the services and the throwaway content folder are
still disposed if it throws.
`Mixer` itself isn't `IDisposable`; this is the only place voices still playing are
released.
