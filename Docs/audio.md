# Audio

Nova3D keeps MonoGame audio assets and playback types visible. The reusable
layer adds category mixing, fades, pause groups, bounded voice reuse with
per-voice handles, two-deck music crossfades, 3D playback, warm-up and focus
lifecycle; it does not replace `SoundEffect`, `SoundEffectInstance`, `Song`,
`AudioListener`, `AudioEmitter` or `MediaPlayer`.

## Setup and ownership

```csharp
using Nova3D.Production.Audio;

private readonly AudioSystem _audio = new();
private SoundEffectPool _checkpointPool = null!;

protected override void LoadContent()
{
    // ContentManager retains ownership of the asset.
    SoundEffect checkpoint = Content.Load<SoundEffect>("Audio/checkpoint");
    Song music = Content.Load<Song>("Audio/music");

    // AudioSystem owns and disposes every instance created by its pools.
    _checkpointPool = _audio.CreateSoundPool(checkpoint, capacity: 4);
    _audio.Music.Play(music, loop: true, fadeIn: TimeSpan.FromSeconds(1));

    // After every pool exists: keep the first busy moments allocation-free.
    _audio.WarmUp();
}

protected override void Update(GameTime gameTime)
{
    _audio.Update(gameTime.ElapsedGameTime);
    base.Update(gameTime);
}

protected override void UnloadContent()
{
    _audio.Dispose();
    base.UnloadContent();
}
```

One `AudioSystem` must be the exclusive `MusicChannel` controller because
MonoGame's `MediaPlayer` is process-global. Do not dispose assets returned by
`Content.Load`; do dispose `AudioSystem`, which owns the
`SoundEffectInstance`s its pools and crossfade players create. Dispose it
before unloading the `ContentManager` that owns their sounds.

## Buses, mute and fades

`Master`, `Music` and `Sfx` always exist. A child bus multiplies its gain by all
parents, so a master mute affects active music and effects after `Update`.

```csharp
_audio.Mixer.Master.Volume = settings.MasterVolume;
_audio.Mixer.Music.IsMuted = settings.MusicMuted;

AudioBus ui = _audio.Mixer.CreateBus("UI", _audio.Mixer.Sfx);
ui.FadeTo(0.4f, TimeSpan.FromMilliseconds(250));
```

Volumes are finite values from zero through one. Bus fades are linear and the
mixer update is allocation-free.

## Pause groups

Every bus is a pause group. `Pause` pauses each voice playing through the bus
and its child buses at once; buses outside that subtree keep playing, so a
pause menu can freeze gameplay while its own sounds play.

```csharp
AudioBus gameplay = _audio.Mixer.CreateBus("Gameplay", _audio.Mixer.Sfx);
AudioBus ui = _audio.Mixer.CreateBus("UI", _audio.Mixer.Sfx);

void OpenPauseMenu()
{
    gameplay.Pause();   // gameplay voices and child buses hold
    _music.Pause();     // CrossfadeMusicPlayer, or _audio.Music.Pause()
}

void ClosePauseMenu()
{
    gameplay.Resume();
    _music.Resume();
}
```

- `IsPaused` is the bus's own flag; `IsEffectivelyPaused` includes parents.
  A child bus that was paused by itself stays paused when its parent resumes.
- A play on a paused bus is *held*: the voice is reserved, started silently and
  paused at once, and its handle is valid with `State == Paused`. It resumes
  from (practically) its start at its real gain when the bus resumes. To drop
  gameplay sounds instead, check `IsEffectivelyPaused` before playing.
- Pause and resume act only on voices Nova3D paused. A voice that gameplay
  paused directly through its `SoundEffectInstance` is left alone.
- Pools and `CrossfadeMusicPlayer` follow their bus. The single-song
  `MusicChannel` (global `MediaPlayer`) does not; use its `Pause`/`Resume`.

## Sound pools and voice handles

```csharp
SoundEffectInstance? voice = _checkpointPool.Play(
    new SoundPlaybackOptions(Volume: 0.8f, Pitch: 0f, Pan: 0f));
```

Pool capacity is fixed at construction. `Reject` returns `null` when every
voice is busy. `StealOldest` immediately reuses the oldest voice. A loop is a
native `SoundEffectInstance.IsLooped` setting; stop the returned instance or
call `StopAll` when its gameplay lifetime ends.

`PlayVoice` and `PlayVoice3D` play the same way and return a `SoundVoice`: a
readonly struct handle (pool, slot, generation) that changes a voice while it
plays without allocating.

```csharp
SoundVoice rain = _rainPool.PlayVoice(
    new SoundPlaybackOptions(Volume: 0f, IsLooped: true));

// Every frame: the storm blend drives the voice gain.
rain.SetVolume(stormAmount);
rain.SetPitch(-0.1f);
rain.SetPan(0f);

rain.Stop();          // the handle is now stale
```

- The pool plays each voice at **voice gain x bus effective volume**. The
  per-frame bus re-apply keeps the voice gain, so `SetVolume` and bus volume,
  mute or fades compose instead of overwriting each other.
- A handle is stale once its voice stops (finished, `Stop`, `StopAll`), is
  stolen by `StealOldest`, or its pool is disposed. On a stale handle every
  command returns `false` and does nothing; queries report a stopped voice.
  `default(SoundVoice)` is stale, and a rejected `PlayVoice` returns it.
- Invalid arguments throw even on a stale handle: volume 0..1, pitch and pan
  -1..1, all finite.
- `SoundVoice.Instance` exposes the pooled `SoundEffectInstance` while the
  handle is valid. Do not keep it, and do not set its `Volume`: the pool
  rewrites it each frame from the voice gain.
- The legacy `Play` methods still return the instance and play at
  options-volume x bus volume.

For spatial playback, keep MonoGame listener/emitter objects updated and pass
them directly:

```csharp
_enginePool.PlayVoice3D(listener, emitter,
    new SoundPlaybackOptions(Volume: 0.7f, IsLooped: true));
```

The pool reapplies 3D values during `Update`, so moving emitters follow the
listener without allocating new instances. `SetPan` has no audible effect on a
3D voice: `Apply3D` sets its position.

## Music crossfades

`MusicChannel` plays one `Song` through the global `MediaPlayer`, which cannot
overlap two songs: it can only fade out, then fade in. For crossfades, create a
`CrossfadeMusicPlayer`. It plays content-pipeline `SoundEffect` tracks on two
looped `SoundEffectInstance` decks and overlaps them with an equal-power curve
(outgoing `cos(p·π/2)`, incoming `sin(p·π/2)`; their squares sum to one, so
the loudness holds through the overlap).

```csharp
// Content.mgcb: /importer:OggImporter /processor:SoundEffectProcessor
SoundEffect title = Content.Load<SoundEffect>("Audio/music/title");
SoundEffect stage = Content.Load<SoundEffect>("Audio/music/stage");

_music = _audio.CreateCrossfadeMusic();      // on Mixer.Music by default
_music.Prepare(title);                       // load time: no allocation later
_music.Prepare(stage);

_music.Play(title);                                          // cut in
_music.Play(stage, crossfade: TimeSpan.FromSeconds(1.5));    // overlap
_music.Play(stage, TimeSpan.FromSeconds(1), restart: true);  // from the top
_music.Pause();  _music.Resume();                            // freezes the fade
_music.Stop(TimeSpan.FromSeconds(1));
```

- `Play` of the track already playing keeps it (and fades it back in if it was
  fading out) unless `restart` is true. A change during a crossfade stops the
  oldest track at once and fades the current one out from its present gain.
- `Pause` freezes both decks and the fade. The player also follows its bus
  pause group and focus loss; a change requested while paused is held and
  crossfades after resume. `IsPaused` reflects only the explicit `Pause`.
- `CurrentTrack`, `State`, `IsPlaying`, `IsCrossfading`, `IncomingGain` and
  `OutgoingGain` report progress. `EqualPowerGains(progress, out outgoing, out
  incoming)` is the pure curve.
- Gain per deck is crossfade gain x track `volume` x bus effective volume.
- `Prepare` creates the instances a track needs on both decks. An unprepared
  track allocates one instance per deck on its first `Play`.
- Do not use `MusicChannel` and a crossfade player at the same time; pick one
  music path per game.

**Memory and format cost.** MonoGame decodes a `SoundEffect` completely into
memory; it is not streamed. A loaded track costs sample rate x channels x 2
bytes per second at 16-bit PCM: about 10.1 MiB per minute at 44.1 kHz stereo
(a 3-minute track is about 30 MiB), against a few MiB for the same `Song`,
which DesktopGL streams from its `.ogg`. Build music with `SoundEffectProcessor`
(`WavImporter`, `Mp3Importer` or `OggImporter`). Check the
size of the built `.xnb` and keep only the tracks a scene needs loaded, or keep
long, rarely changed music on `MusicChannel`. There are no loop points: a track
loops whole. Pitch and pan of music decks are fixed at zero.

## Warm-up

MonoGame DesktopGL keeps the OpenAL sources in use in a list that grows the
first time more voices play together than ever before: 56 B at 5 voices, 88 B
at 9, 152 B at 17 and 280 B at 33 (`AudioContractTests` measures 296 B for a
first 20-voice burst). Pausing, reading `State` and `Apply3D` also allocate on
their first call in the process. These land in the first busy gameplay frames.

Call `AudioSystem.WarmUp()` at load, after creating every pool and preparing
every music track. It plays every idle pooled voice plus one prepared instance
per music deck together at volume 0, pauses, resumes and applies 3D once, then
stops them, so later gameplay at up to that many simultaneous voices allocates
nothing in MonoGame. It returns the number of voices played together and
leaves playing voices alone. `SoundEffectPool.WarmUp()` warms one pool by
itself; because the source list is process-wide, prefer the system call that
warms all pools at once. The warm-up is silent and stops before returning.

## Focus lifecycle

Forward MonoGame activation events. Nova3D resumes only voices that it paused;
it does not resume a sound that gameplay had already paused.

```csharp
Activated += (_, _) => _audio.SetActive(true);
Deactivated += (_, _) => _audio.SetActive(false);
```

New pool playback is rejected while inactive (a stale handle from
`PlayVoice`). Music and active SFX pause on focus loss and resume on
activation. Focus and bus pause are independent reasons: a voice resumes only
when neither holds it, in any order of pause, focus loss, resume and focus
regain. Explicit `CrossfadeMusicPlayer.Pause` is a third reason.

## Limits and validation

- `MediaPlayer` is global; multiple `AudioSystem` music owners are unsupported.
- `MusicChannel` cannot crossfade; use `CrossfadeMusicPlayer` with
  `SoundEffect` tracks and accept their in-memory size.
- Pool size is fixed; choose it from measured simultaneous voices.
- Content loading never belongs in `Update`.
- The CPU contract test covers bus hierarchy, mute, fades, pause flags and the
  crossfade curve without a device. With an audio device it also checks pause
  groups with UI buses and focus in every order, held plays, handle
  generations, voice x bus volume composition, crossfade decks, warm-up and
  0 B over 600 warmed frames at 50 simultaneous voices. Without a device that
  part prints `SKIP device audio contracts` and the run still passes.
  Audible balance, device loss and platforms other than Windows DesktopGL
  still require an interactive test.

Run the focused contract:

```powershell
dotnet run --project Benchmarks/AudioContractTests/AudioContractTests.csproj -c Release
```
