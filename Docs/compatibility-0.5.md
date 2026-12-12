# Nova3D 0.5 compatibility and migration

This page covers the 0.5 source/GitHub release. Publication on nuget.org is
still deferred, so keep all five Nova3D local-feed packages on the same
version. To upgrade from 0.3, apply [compatibility-0.4.md](compatibility-0.4.md)
first.

0.5 fills the gaps the anchor game, Tracer Coast, found: instancing of static
glTF models, particles and a transparent pass, fog and colour grading, an IBL
factory and IBL intensity, water parameters, and audio pause groups,
crossfading and voice handles. The [CHANGELOG](../CHANGELOG.md) lists every
change.

## Upgrade from 0.4.x

1. Update `Nova3D`, `Nova3D.Physics.Bepu`, `Nova3D.UI.Gum` and the
   `Nova3D.Cli` tool to `0.5.0` together.
2. The C# API is additive. Existing calls keep their 0.4 behaviour, with two
   exceptions:
   - `ImageBasedLighting` is now `IDisposable`. Instances made with the
     constructor still borrow their textures, so disposing them frees
     nothing. Instances made with `CreateGradient`/`CreateUniform` own their
     textures and must be disposed.
   - `SoundEffectPool.Play3D` applies 3D right after the voice starts. A 3D
     voice therefore no longer plays its first frame at its pan position.
     See [audio](#audio).
3. **Refresh the game's own `Shaders/` copies.** A generated game owns them,
   and updating the packages does not change them. Copy these files from the
   0.5.0 template, or from the package's `Shaders/` folder:
   - `PBR.fx`
   - `InstancedShadow.fx`
   - `Terrain.fx`
   - `LargeTerrain.fx`
   - `Vegetation.fx`
   - `Water.fx`
   - `PostProcess.fx`
   - the new `Particles.fx`

   Then add `Particles.fx` to `Content.mgcb`. Shader copies from 0.4 still
   render exactly as before, but they ignore fog, IBL `Intensity`/`Tint` and
   `WaterMaterial.Appearance`. `InstancedGltfModelBatch` throws and names the
   missing technique. A non-identity `Grading` throws with an old
   `PostProcess.fx`. If the game still has the 0.4.0 shadow remap, apply the
   [0.4.1 shadow fix](compatibility-0.4.md#shadow-depth-fix-for-existing-games)
   first. See the
   [migration note in shaders.md](shaders.md#migration-note-for-game-owned-shader-copies).
4. Adopt the new features only where the game needs them. Each one is opt-in:
   - static scenery: `SceneModelBatchSet` or `InstancedGltfModelBatch`
     ([rendering.md](rendering.md));
   - blended effects and flashes: `TransparentPass`, `ParticleEmitter`,
     `ParticleRenderer` and `ScreenOverlay` ([particles.md](particles.md));
   - atmosphere: `RenderContext.Fog`, `HdrPostProcessPipeline.Grading`,
     `ImageBasedLighting.CreateGradient` with `Intensity`/`Tint`, and
     `WaterMaterial.Appearance` ([materials.md](materials.md));
   - audio: `AudioBus.Pause`, `SoundVoice`, `CrossfadeMusicPlayer` and
     `AudioSystem.WarmUp` ([audio.md](audio.md)).
5. Rebuild, then run the game's own Release, resize and visual checks. This
   is a source-migration statement, not a binary compatibility guarantee.

## Audio

The 0.4 page records the [details of the audio behaviour](compatibility-0.4.md#audio-pause-groups-voice-handles-crossfade-and-warm-up-unreleased):
- `SetActive(false)` still pauses everything;
- `MusicChannel` does not follow bus pause;
- a play on a paused bus is held, not rejected.

`CrossfadeMusicPlayer` keeps every track decoded in memory, about 10 MiB per
minute at 44.1 kHz stereo. Use `SoundEffectProcessor` for those tracks, and
keep `MusicChannel` for long streamed music.

## Persisted and automation formats

Every format in the [0.4 table](compatibility-0.4.md#persisted-and-automation-formats)
stays at version `1`. 0.5 adds one format:

| Format | Version field | Contract and compatibility rule |
|---|---|---|
| `nova3d.particle-effect` | `version: 1` | Field table in [particles.md](particles.md#json-effect-format). No JSON schema file yet. Unknown versions are rejected. |

## Release verification

These are unchanged from 0.4; see
[compatibility-0.4.md](compatibility-0.4.md#release-verification) and
[RELEASE_0.5.0.md](RELEASE_0.5.0.md).
