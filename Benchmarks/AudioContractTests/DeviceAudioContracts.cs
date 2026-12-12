using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Audio;
using Nova3D.Production.Audio;

/// <summary>
/// Contracts that need MonoGame's OpenAL device: pause groups, voice handles,
/// volume composition, crossfade decks and warm-up allocation. Every sound is
/// generated silent PCM, so the run is inaudible. Without an audio device the
/// section is skipped with a message and the run still passes.
/// </summary>
internal static class DeviceAudioContracts
{
    private const float Frame = 1f / 60f;

    public static string Run()
    {
        SoundEffect mono;
        try
        {
            mono = Silent(seconds: 2f, AudioChannels.Mono);
            using SoundEffectInstance probe = mono.CreateInstance();
            probe.Volume = 0f;
            probe.Play();
            probe.Stop(true);
        }
        catch (Exception exception) when (
            exception is NoAudioHardwareException or DllNotFoundException or TypeInitializationException)
        {
            string message = $"SKIP device audio contracts: no usable audio device ({exception.GetType().Name}: {exception.Message})";
            Console.WriteLine(message);
            return "device contracts SKIPPED (no audio device)";
        }

        SoundEffect stereo = Silent(seconds: 2f, AudioChannels.Stereo);
        SoundEffect blip = Silent(seconds: 0.05f, AudioChannels.Mono);
        SoundEffect trackA = Silent(seconds: 3f, AudioChannels.Stereo);
        SoundEffect trackB = Silent(seconds: 3f, AudioChannels.Stereo);

        long coldBurst = MeasureColdBurst(mono);
        long warmed = WarmedSteadyState(mono, stereo, trackA, trackB, out int warmedVoices);
        PauseGroups(mono);
        FocusInteraction(mono);
        VoiceHandles(mono, blip);
        VolumeComposition(mono);
        Crossfade(mono, trackA, trackB);

        return $"device contracts PASS | cold 20-voice burst {coldBurst} B (MonoGame source list) | " +
            $"warmed {warmedVoices} voices, steady state {warmed} B";
    }

    // F24 evidence: before any warm-up, the first 20 simultaneous voices grow
    // OpenALSoundController's in-use source list (4 -> 8 -> 16 -> 32). The value
    // is reported, not asserted: it is MonoGame behaviour.
    private static long MeasureColdBurst(SoundEffect mono)
    {
        using var system = new AudioSystem();
        SoundEffectPool pool = system.CreateSoundPool(mono, 20);
        var looped = new SoundPlaybackOptions(0f, IsLooped: true);
        pool.PlayVoice(looped).Stop();
        pool.Play(looped)?.Stop();
        system.Update(TimeSpan.Zero);

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int index = 0; index < 20; index++) pool.PlayVoice(looped);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Require(pool.ActiveCount == 20, "cold burst plays 20 voices");
        pool.StopAll();
        FrameworkDispatcher.Update();
        Console.WriteLine($"F24 evidence: first 20-voice burst without warm-up allocated {allocated} B");
        return allocated;
    }

    // F24 regression: 48 pooled voices plus two crossfade decks exceed the 32
    // sources the cold burst reached, so without WarmUp the measured frames
    // would grow MonoGame's list to 64 (280 B). With WarmUp they allocate 0 B.
    private static long WarmedSteadyState(
        SoundEffect mono, SoundEffect stereo, SoundEffect trackA, SoundEffect trackB, out int warmedVoices)
    {
        using var system = new AudioSystem();
        AudioBus gameplay = system.Mixer.CreateBus("Gameplay", system.Mixer.Sfx);
        AudioBus ui = system.Mixer.CreateBus("UI", system.Mixer.Sfx);
        var pools = new[]
        {
            system.CreateSoundPool(mono, 16, gameplay, AudioPoolOverflowPolicy.StealOldest),
            system.CreateSoundPool(stereo, 16, gameplay, AudioPoolOverflowPolicy.StealOldest),
            system.CreateSoundPool(mono, 12, gameplay, AudioPoolOverflowPolicy.StealOldest),
            system.CreateSoundPool(mono, 4, ui, AudioPoolOverflowPolicy.StealOldest)
        };
        CrossfadeMusicPlayer music = system.CreateCrossfadeMusic();
        music.Prepare(trackA);
        music.Prepare(trackB);

        warmedVoices = system.WarmUp();
        Require(warmedVoices == 50, $"warm-up plays 48 pooled voices and 2 decks together (got {warmedVoices})");
        for (int index = 0; index < pools.Length; index++)
            Require(pools[index].ActiveCount == 0, "warm-up leaves every voice stopped");
        Require(!music.IsPlaying, "warm-up leaves music stopped");

        var listener = new AudioListener();
        var emitter = new AudioEmitter();
        // Exercise every path with few voices first (JIT and first-call costs).
        // Stop after each frame so no more than ~10 voices are ever active here.
        for (int frame = 0; frame < 300; frame++)
        {
            RunFrame(system, pools, music, gameplay, trackA, trackB, listener, emitter, frame, burst: 1);
            for (int index = 0; index < pools.Length; index++) pools[index].StopAll();
            if (frame % 90 == 89) music.Stop();
        }
        music.Stop();
        system.Update(TimeSpan.Zero);
        FrameworkDispatcher.Update();

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int frame = 0; frame < 600; frame++) RunFrame(system, pools, music, gameplay, trackA, trackB, listener, emitter, frame, burst: 16);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Require(allocated == 0, $"warmed audio frames allocated {allocated} B over 600 frames");
        return allocated;
    }

    private static void RunFrame(
        AudioSystem system,
        SoundEffectPool[] pools,
        CrossfadeMusicPlayer music,
        AudioBus gameplay,
        SoundEffect trackA,
        SoundEffect trackB,
        AudioListener listener,
        AudioEmitter emitter,
        int frame,
        int burst)
    {
        var looped = new SoundPlaybackOptions(0.5f, 0.1f, 0f, IsLooped: true);
        for (int index = 0; index < pools.Length; index++)
        {
            SoundEffectPool pool = pools[index];
            int count = Math.Min(burst, pool.Capacity);
            for (int voice = 0; voice < count; voice++)
            {
                SoundVoice handle = (voice & 3) == 0
                    ? pool.PlayVoice3D(listener, emitter, looped)
                    : pool.PlayVoice(looped);
                handle.SetVolume(0.25f);
                handle.SetPitch(-0.2f);
                if ((voice & 3) != 0) handle.SetPan(0.3f);
                _ = handle.State;
            }
            pool.Play(looped);
            _ = pool.ActiveCount;
        }

        if (frame % 90 == 0) music.Play((frame / 90 & 1) == 0 ? trackA : trackB, TimeSpan.FromSeconds(0.5), restart: frame % 270 == 0);
        if (frame % 40 == 10) gameplay.Pause();
        if (frame % 40 == 20) gameplay.Resume();
        if (frame % 100 == 50) music.Pause();
        if (frame % 100 == 60) music.Resume();
        if (frame % 150 == 70) system.SetActive(false);
        if (frame % 150 == 75) system.SetActive(true);
        system.Update(TimeSpan.FromSeconds(Frame));
        FrameworkDispatcher.Update();
    }

    private static void PauseGroups(SoundEffect mono)
    {
        using var system = new AudioSystem();
        AudioBus gameplay = system.Mixer.CreateBus("Gameplay", system.Mixer.Sfx);
        AudioBus rainBus = system.Mixer.CreateBus("Rain", gameplay);
        AudioBus ui = system.Mixer.CreateBus("UI", system.Mixer.Sfx);
        SoundEffectPool shots = system.CreateSoundPool(mono, 4, gameplay);
        SoundEffectPool rain = system.CreateSoundPool(mono, 1, rainBus);
        SoundEffectPool menu = system.CreateSoundPool(mono, 2, ui);
        var looped = new SoundPlaybackOptions(0.5f, IsLooped: true);

        SoundVoice shot = shots.PlayVoice(looped);
        SoundVoice rainVoice = rain.PlayVoice(looped);
        SoundVoice gameplayPaused = shots.PlayVoice(looped);
        gameplayPaused.Instance!.Pause();

        gameplay.Pause();
        Require(shot.State == SoundState.Paused, "bus pause pauses its voices");
        Require(rainVoice.State == SoundState.Paused, "bus pause pauses child-bus voices");
        SoundVoice click = menu.PlayVoice(looped);
        Require(click.State == SoundState.Playing, "UI bus keeps playing during a gameplay pause");
        SoundVoice held = shots.PlayVoice(looped);
        Require(held.IsValid && held.State == SoundState.Paused, "a play on a paused bus is held");
        Require(shot.IsValid && held.IsValid, "held and paused voices keep valid handles");

        system.Update(TimeSpan.FromSeconds(Frame));
        Require(shot.State == SoundState.Paused, "Update does not resume a bus-paused voice");

        gameplay.Resume();
        Require(shot.State == SoundState.Playing && rainVoice.State == SoundState.Playing,
            "bus resume resumes the voices it paused");
        Require(held.State == SoundState.Playing, "held play starts when the bus resumes");
        Require(gameplayPaused.State == SoundState.Paused, "bus resume does not resume a voice gameplay paused");
        Require(Near(held.Instance!.Volume, 0.5f), "held play resumes at its real gain");

        rainBus.Pause();
        gameplay.Pause();
        gameplay.Resume();
        Require(rainVoice.State == SoundState.Paused && shot.State == SoundState.Playing,
            "a child bus's own pause survives the parent resume");
        rainBus.Resume();
        Require(rainVoice.State == SoundState.Playing, "child bus resume");
    }

    private static void FocusInteraction(SoundEffect mono)
    {
        using var system = new AudioSystem();
        AudioBus gameplay = system.Mixer.CreateBus("Gameplay", system.Mixer.Sfx);
        AudioBus ui = system.Mixer.CreateBus("UI", system.Mixer.Sfx);
        SoundEffectPool shots = system.CreateSoundPool(mono, 2, gameplay);
        SoundEffectPool menu = system.CreateSoundPool(mono, 2, ui);
        var looped = new SoundPlaybackOptions(0.5f, IsLooped: true);
        SoundVoice shot = shots.PlayVoice(looped);
        SoundVoice click = menu.PlayVoice(looped);

        // Bus pause, then focus loss and regain: the bus still holds gameplay.
        gameplay.Pause();
        system.SetActive(false);
        Require(click.State == SoundState.Paused && shot.State == SoundState.Paused, "focus loss pauses everything");
        Require(!shots.PlayVoice(looped).IsValid && !menu.PlayVoice(looped).IsValid,
            "inactive system still rejects new plays (0.4 behaviour)");
        system.SetActive(true);
        Require(click.State == SoundState.Playing, "focus regain resumes UI");
        Require(shot.State == SoundState.Paused, "focus regain does not resume a bus-paused voice");
        gameplay.Resume();
        Require(shot.State == SoundState.Playing, "bus resume after focus regain");

        // Focus loss, then bus pause, then focus regain.
        system.SetActive(false);
        gameplay.Pause();
        system.SetActive(true);
        Require(shot.State == SoundState.Paused && click.State == SoundState.Playing,
            "bus pause made during focus loss holds after regain");
        gameplay.Resume();
        Require(shot.State == SoundState.Playing, "bus resume");

        // Bus pause, focus loss, bus resume while inactive, focus regain.
        gameplay.Pause();
        system.SetActive(false);
        gameplay.Resume();
        Require(shot.State == SoundState.Paused, "bus resume while inactive waits for focus");
        system.SetActive(true);
        Require(shot.State == SoundState.Playing && click.State == SoundState.Playing,
            "focus regain resumes once no reason remains");
    }

    private static void VoiceHandles(SoundEffect mono, SoundEffect blip)
    {
        using var system = new AudioSystem();
        var looped = new SoundPlaybackOptions(0.6f, IsLooped: true);
        SoundEffectPool steal = system.CreateSoundPool(mono, 1, overflowPolicy: AudioPoolOverflowPolicy.StealOldest);

        SoundVoice first = steal.PlayVoice(looped);
        SoundVoice copy = first;
        Require(first.IsValid && copy == first && ReferenceEquals(first.Pool, steal), "fresh handle is valid");
        SoundVoice second = steal.PlayVoice(looped);
        Require(!first.IsValid && second.IsValid && first != second, "stealing the voice makes the old handle stale");
        Require(!first.SetVolume(0.1f) && Near(second.Volume, 0.6f), "stale SetVolume is a no-op");
        Require(!first.SetPitch(0.5f) && !first.SetPan(0.5f) && second.Instance!.Pitch == 0f,
            "stale pitch and pan are no-ops");
        Require(!first.Stop() && second.State == SoundState.Playing, "stale Stop does not stop the new voice");
        Require(first.Instance is null && first.State == SoundState.Stopped && first.Volume == 0f,
            "stale handle reports a stopped voice");
        Expect<ArgumentOutOfRangeException>(() => first.SetVolume(1.5f), "invalid volume on a stale handle");
        Expect<ArgumentOutOfRangeException>(() => second.SetPitch(float.NaN), "invalid pitch");
        Require(second.Stop() && !second.IsValid, "Stop makes the handle stale");
        SoundVoice third = steal.PlayVoice(looped);
        Require(!second.IsValid && third.IsValid, "a replay of the same slot gets a new generation");

        SoundEffectPool reject = system.CreateSoundPool(mono, 1);
        Require(reject.PlayVoice(looped).IsValid && !reject.PlayVoice(looped).IsValid,
            "a rejected play returns a stale handle");

        SoundEffectPool shortPool = system.CreateSoundPool(blip, 1);
        SoundVoice ending = shortPool.PlayVoice(new SoundPlaybackOptions(0f));
        for (int wait = 0; wait < 40 && ending.IsValid; wait++) Thread.Sleep(25);
        Require(!ending.IsValid && !ending.SetVolume(1f), "a voice that finished makes its handle stale");

        var direct = new SoundEffectPool(mono, system.Mixer.Sfx, 1);
        SoundVoice orphan = direct.PlayVoice(looped);
        direct.Dispose();
        Require(!orphan.IsValid && !orphan.Stop(), "disposing the pool makes its handles stale");
    }

    private static void VolumeComposition(SoundEffect mono)
    {
        using var system = new AudioSystem();
        AudioBus rainBus = system.Mixer.CreateBus("Rain", system.Mixer.Sfx);
        rainBus.Volume = 0.5f;
        SoundEffectPool pool = system.CreateSoundPool(mono, 2, rainBus);
        SoundVoice rain = pool.PlayVoice(new SoundPlaybackOptions(0.8f, IsLooped: true));
        system.Update(TimeSpan.FromSeconds(Frame));
        Require(Near(rain.Instance!.Volume, 0.4f), "voice x bus at play");

        Require(rain.SetVolume(0.5f) && Near(rain.Instance.Volume, 0.25f), "SetVolume applies voice x bus at once");
        system.Update(TimeSpan.FromSeconds(Frame));
        Require(Near(rain.Volume, 0.5f) && Near(rain.Instance.Volume, 0.25f),
            "per-frame bus re-apply keeps the voice gain");
        rainBus.Volume = 1f;
        system.Mixer.Master.Volume = 0.5f;
        system.Update(TimeSpan.FromSeconds(Frame));
        Require(Near(rain.Instance.Volume, 0.25f), "bus change composes with the voice gain");
        rainBus.FadeTo(0f, TimeSpan.FromSeconds(1));
        system.Update(TimeSpan.FromSeconds(0.5));
        Require(Near(rain.Instance.Volume, 0.125f) && Near(rain.Volume, 0.5f), "bus fade composes with the voice gain");

        Require(rain.SetPitch(0.25f) && rain.SetPan(-0.5f), "pitch and pan on a playing voice");
        system.Update(TimeSpan.FromSeconds(Frame));
        Require(Near(rain.Pitch, 0.25f) && Near(rain.Pan, -0.5f), "Update keeps voice pitch and pan");

        rainBus.Volume = 0.5f;
        SoundEffectInstance legacy = pool.Play(new SoundPlaybackOptions(0.4f, IsLooped: true))!;
        system.Update(TimeSpan.FromSeconds(Frame));
        Require(Near(legacy.Volume, 0.4f * 0.5f * 0.5f), "legacy Play still returns the instance at options x bus");
    }

    private static void Crossfade(SoundEffect mono, SoundEffect trackA, SoundEffect trackB)
    {
        using var system = new AudioSystem();
        CrossfadeMusicPlayer music = system.CreateCrossfadeMusic();
        music.Prepare(trackA);
        music.Prepare(trackB);

        music.Play(trackA);
        Require(ReferenceEquals(music.CurrentTrack, trackA) && music.State == SoundState.Playing &&
            music.IncomingGain == 1f && !music.IsCrossfading, "zero-duration play starts at full gain");

        music.Play(trackB, TimeSpan.FromSeconds(2));
        Require(music.IsCrossfading && music.IncomingGain == 0f && music.OutgoingGain == 1f,
            "crossfade starts with both decks");
        system.Update(TimeSpan.FromSeconds(1));
        Require(Near(music.OutgoingGain, MathF.Sqrt(0.5f)) && Near(music.IncomingGain, MathF.Sqrt(0.5f)),
            "crossfade midpoint is equal power");

        music.Pause();
        Require(music.IsPaused && music.State == SoundState.Paused, "pause holds both decks");
        system.Update(TimeSpan.FromSeconds(5));
        Require(music.IsCrossfading && Near(music.IncomingGain, MathF.Sqrt(0.5f)), "pause freezes the crossfade");
        music.Resume();
        Require(music.State == SoundState.Playing, "resume");
        system.Update(TimeSpan.FromSeconds(1));
        Require(!music.IsCrossfading && music.IncomingGain == 1f && ReferenceEquals(music.CurrentTrack, trackB),
            "crossfade completes and stops the old deck");

        music.Play(trackB, TimeSpan.FromSeconds(1));
        Require(!music.IsCrossfading, "playing the current track keeps it");
        music.Play(trackB, TimeSpan.FromSeconds(1), restart: true);
        Require(music.IsCrossfading && ReferenceEquals(music.CurrentTrack, trackB),
            "restart crossfades into a fresh copy of the same track");
        system.Update(TimeSpan.FromSeconds(1));

        music.Play(trackA, TimeSpan.FromSeconds(2));
        system.Update(TimeSpan.FromSeconds(0.5));
        CrossfadeMusicPlayer.EqualPowerGains(0.25f, out _, out float quarterIn);
        music.Play(trackB, TimeSpan.FromSeconds(2));
        Require(music.IsCrossfading && Near(music.OutgoingGain, quarterIn) && music.IncomingGain == 0f,
            "a change mid-crossfade cuts the oldest track and fades from the current gain");
        system.Update(TimeSpan.FromSeconds(2));

        system.SetActive(false);
        Require(music.State == SoundState.Paused, "focus loss pauses music");
        system.SetActive(true);
        Require(music.State == SoundState.Playing, "focus regain resumes music");
        music.Pause();
        system.SetActive(false);
        system.SetActive(true);
        Require(music.State == SoundState.Paused, "focus regain keeps an explicit music pause");
        music.Resume();

        system.Mixer.Music.Pause();
        Require(music.State == SoundState.Paused, "music bus pause pauses the decks");
        music.Play(trackA, TimeSpan.FromSeconds(1));
        Require(music.IsPlaying && music.State == SoundState.Paused, "a change during a bus pause is held");
        system.Update(TimeSpan.FromSeconds(3));
        Require(music.IsCrossfading, "held crossfade does not advance");
        system.Mixer.Music.Resume();
        system.Update(TimeSpan.FromSeconds(1));
        Require(music.State == SoundState.Playing && !music.IsCrossfading && ReferenceEquals(music.CurrentTrack, trackA),
            "held crossfade completes after the bus resumes");

        music.Stop(TimeSpan.FromSeconds(1));
        Require(music.CurrentTrack is null && music.IsPlaying, "stop fades out");
        system.Update(TimeSpan.FromSeconds(0.5));
        CrossfadeMusicPlayer.EqualPowerGains(0.5f, out float halfOut, out _);
        Require(Near(music.OutgoingGain + music.IncomingGain, halfOut), "fade-out follows the cosine curve");
        system.Update(TimeSpan.FromSeconds(0.5));
        Require(!music.IsPlaying && music.State == SoundState.Stopped, "fade-out stops the music");

        Expect<ArgumentOutOfRangeException>(() => music.Play(trackA, TimeSpan.FromSeconds(-1)), "negative crossfade");
        Expect<ArgumentOutOfRangeException>(() => music.Play(trackA, volume: 2f), "invalid track volume");
        _ = mono;
    }

    private static SoundEffect Silent(float seconds, AudioChannels channels)
    {
        const int sampleRate = 22050;
        int bytes = (int)(sampleRate * seconds) * 2 * (int)channels;
        return new SoundEffect(new byte[bytes], sampleRate, channels);
    }

    private static bool Near(float left, float right) => MathF.Abs(left - right) < 0.0001f;

    private static void Require(bool condition, string description)
    {
        if (!condition) throw new InvalidOperationException($"FAIL: {description}");
    }

    private static void Expect<TException>(Action action, string description)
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
}
