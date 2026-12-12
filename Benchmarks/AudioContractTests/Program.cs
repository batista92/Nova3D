using Nova3D.Production.Audio;

var mixer = new AudioMixer();
Require(mixer.Master.Parent is null, "master is the root bus");
Require(ReferenceEquals(mixer.Music.Parent, mixer.Master), "music belongs to master");
Require(ReferenceEquals(mixer.Sfx.Parent, mixer.Master), "SFX belongs to master");
Require(mixer.TryGetBus("music", out var music) && ReferenceEquals(music, mixer.Music),
    "bus lookup is case insensitive");

var ui = mixer.CreateBus("UI", mixer.Sfx);
mixer.Master.Volume = 0.5f;
mixer.Sfx.Volume = 0.8f;
ui.Volume = 0.25f;
Require(Near(ui.EffectiveVolume, 0.1f), "nested effective volume");
mixer.Sfx.IsMuted = true;
Require(ui.EffectiveVolume == 0f, "parent mute propagates");
mixer.Sfx.IsMuted = false;

ui.FadeTo(0.75f, TimeSpan.FromSeconds(2));
mixer.Update(1f);
Require(ui.IsFading && Near(ui.Volume, 0.5f), "linear fade midpoint");
mixer.Update(1f);
Require(!ui.IsFading && Near(ui.Volume, 0.75f), "linear fade completes exactly");
ui.FadeTo(0.2f, TimeSpan.Zero);
Require(!ui.IsFading && Near(ui.Volume, 0.2f), "zero duration fade is immediate");

Expect<InvalidOperationException>(() => mixer.CreateBus("ui"), "duplicate bus name");
Expect<ArgumentException>(() => mixer.CreateBus(" "), "empty bus name");
Expect<ArgumentException>(() => mixer.CreateBus("foreign-child", new AudioMixer().Master),
    "foreign parent bus");
Expect<ArgumentOutOfRangeException>(() => ui.Volume = float.NaN, "non-finite volume");
Expect<ArgumentOutOfRangeException>(() => ui.Volume = -0.1f, "negative volume");
Expect<ArgumentOutOfRangeException>(
    () => ui.FadeTo(1f, TimeSpan.FromSeconds(-1)), "negative fade duration");

for (int index = 0; index < 1000; index++) mixer.Update(1f / 60f);
long before = GC.GetAllocatedBytesForCurrentThread();
for (int index = 0; index < 10000; index++) mixer.Update(1f / 60f);
long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
Require(allocated == 0, $"mixer update allocated {allocated} bytes in 10k updates");

using (var system = new AudioSystem())
{
    system.Mixer.Master.FadeTo(0.5f, TimeSpan.FromSeconds(1));
    system.Update(TimeSpan.FromSeconds(0.5));
    Require(Near(system.Mixer.Master.Volume, 0.75f), "system advances mixer fades");
    system.SetActive(false);
    Require(!system.IsActive, "system records focus loss without initialized music");
    system.SetActive(true);
}

// F21 pause groups: flags follow the bus hierarchy; sibling buses are unaffected.
var pauseMixer = new AudioMixer();
var gameplay = pauseMixer.CreateBus("Gameplay", pauseMixer.Sfx);
var rain = pauseMixer.CreateBus("Rain", gameplay);
var menu = pauseMixer.CreateBus("Menu", pauseMixer.Sfx);
gameplay.Pause();
Require(gameplay.IsPaused && gameplay.IsEffectivelyPaused, "paused bus reports pause");
Require(!rain.IsPaused && rain.IsEffectivelyPaused, "child bus inherits parent pause");
Require(!menu.IsEffectivelyPaused && !pauseMixer.Sfx.IsEffectivelyPaused, "sibling and parent buses keep playing");
gameplay.Pause();
rain.Pause();
gameplay.Resume();
Require(rain.IsEffectivelyPaused, "child's own pause survives parent resume");
rain.Resume();
Require(!rain.IsEffectivelyPaused && !gameplay.IsPaused, "resume clears pause");

// F22 equal-power crossfade curve (pure math, no device).
CrossfadeMusicPlayer.EqualPowerGains(0f, out float out0, out float in0);
CrossfadeMusicPlayer.EqualPowerGains(1f, out float out1, out float in1);
Require(out0 == 1f && in0 == 0f && out1 == 0f && in1 == 1f, "crossfade endpoints are exact");
CrossfadeMusicPlayer.EqualPowerGains(0.5f, out float outHalf, out float inHalf);
Require(Near(outHalf, MathF.Sqrt(0.5f)) && Near(inHalf, MathF.Sqrt(0.5f)),
    "crossfade midpoint is -3 dB on both tracks");
float previousOut = 1f, previousIn = 0f;
for (int step = 0; step <= 100; step++)
{
    CrossfadeMusicPlayer.EqualPowerGains(step / 100f, out float o, out float i);
    Require(MathF.Abs((o * o) + (i * i) - 1f) < 1e-6f, $"crossfade power is constant at {step}%");
    Require(o <= previousOut && i >= previousIn, $"crossfade gains are monotonic at {step}%");
    previousOut = o;
    previousIn = i;
}
CrossfadeMusicPlayer.EqualPowerGains(-2f, out float outLow, out _);
CrossfadeMusicPlayer.EqualPowerGains(7f, out _, out float inHigh);
Require(outLow == 1f && inHigh == 1f, "crossfade progress is clamped");
Expect<ArgumentOutOfRangeException>(
    () => CrossfadeMusicPlayer.EqualPowerGains(float.NaN, out _, out _), "non-finite crossfade progress");
Require(default(SoundVoice).IsValid == false && default(SoundVoice).Stop() == false &&
    default(SoundVoice).SetVolume(0.5f) == false, "default voice handle is a stale no-op");

before = GC.GetAllocatedBytesForCurrentThread();
for (int index = 0; index < 10000; index++)
{
    CrossfadeMusicPlayer.EqualPowerGains(index / 10000f, out _, out _);
    if ((index & 63) == 0) gameplay.Pause();
    if ((index & 63) == 32) gameplay.Resume();
    pauseMixer.Update(1f / 60f);
}
long pureAllocated = GC.GetAllocatedBytesForCurrentThread() - before;
Require(pureAllocated == 0, $"pause/crossfade math allocated {pureAllocated} bytes");

string deviceSummary = DeviceAudioContracts.Run();

Console.WriteLine($"Audio contracts PASS | buses {mixer.Buses.Count} | allocations/update {allocated} | {deviceSummary}");

static bool Near(float left, float right) => MathF.Abs(left - right) < 0.00001f;

static void Require(bool condition, string description)
{
    if (!condition) throw new InvalidOperationException($"FAIL: {description}");
}

static void Expect<TException>(Action action, string description)
    where TException : Exception
{
    try
    {
        action();
    }
    catch (TException)
    {
        return;
    }

    throw new InvalidOperationException($"FAIL: {description} did not throw {typeof(TException).Name}");
}
