using Microsoft.Xna.Framework.Audio;

namespace Nova3D.Production.Audio;

/// <summary>
/// Bounded owner of reusable <see cref="SoundEffectInstance"/> objects created
/// from one ContentManager-owned <see cref="SoundEffect"/>.
/// </summary>
/// <remarks>
/// Each voice plays at its own gain (set at play time or through a
/// <see cref="SoundVoice"/> handle) multiplied by the bus effective volume.
/// The pool follows its bus pause group and the owning system's focus
/// lifecycle, and resumes a voice only when neither still holds it.
/// </remarks>
public sealed class SoundEffectPool : IDisposable, IAudioBusPauseTarget
{
    private static readonly AudioListener WarmUpListener = new();
    private static readonly AudioEmitter WarmUpEmitter = new();

    private readonly Voice[] _voices;
    private long _playSequence;
    private bool _isActive = true;
    private bool _busPaused;
    private bool _disposed;

    public SoundEffectPool(
        SoundEffect soundEffect,
        AudioBus bus,
        int capacity = 8,
        AudioPoolOverflowPolicy overflowPolicy = AudioPoolOverflowPolicy.Reject)
    {
        ArgumentNullException.ThrowIfNull(soundEffect);
        ArgumentNullException.ThrowIfNull(bus);
        if (capacity <= 0) throw new ArgumentOutOfRangeException(nameof(capacity));

        SoundEffect = soundEffect;
        Bus = bus;
        OverflowPolicy = overflowPolicy;
        _voices = new Voice[capacity];
        for (int index = 0; index < capacity; index++)
            _voices[index] = new Voice(soundEffect.CreateInstance());
        _busPaused = bus.IsEffectivelyPaused;
        bus.AddPauseTarget(this);
    }

    public SoundEffect SoundEffect { get; }
    public AudioBus Bus { get; }
    public AudioPoolOverflowPolicy OverflowPolicy { get; }
    public int Capacity => _voices.Length;

    /// <summary>Voices that are playing, paused or held by a bus pause.</summary>
    public int ActiveCount
    {
        get
        {
            ThrowIfDisposed();
            int count = 0;
            for (int index = 0; index < _voices.Length; index++)
                if (_voices[index].Instance.State != SoundState.Stopped) count++;
            return count;
        }
    }

    public SoundEffectInstance? Play() => Play(new SoundPlaybackOptions());

    public SoundEffectInstance? Play(SoundPlaybackOptions options)
    {
        int slot = PlayCore(options, null, null);
        return slot < 0 ? null : _voices[slot].Instance;
    }

    public SoundEffectInstance? Play3D(AudioListener listener, AudioEmitter emitter) =>
        Play3D(listener, emitter, new SoundPlaybackOptions());

    public SoundEffectInstance? Play3D(
        AudioListener listener,
        AudioEmitter emitter,
        SoundPlaybackOptions options)
    {
        ArgumentNullException.ThrowIfNull(listener);
        ArgumentNullException.ThrowIfNull(emitter);
        int slot = PlayCore(options, listener, emitter);
        return slot < 0 ? null : _voices[slot].Instance;
    }

    /// <summary>
    /// Plays like <see cref="Play(SoundPlaybackOptions)"/> and returns a handle
    /// that can change volume, pitch and pan while the voice plays. A rejected
    /// play returns a stale (<c>default</c>) handle.
    /// </summary>
    public SoundVoice PlayVoice(SoundPlaybackOptions options) =>
        HandleFor(PlayCore(options, null, null));

    public SoundVoice PlayVoice() => PlayVoice(new SoundPlaybackOptions());

    /// <summary>3D variant of <see cref="PlayVoice(SoundPlaybackOptions)"/>.</summary>
    public SoundVoice PlayVoice3D(
        AudioListener listener,
        AudioEmitter emitter,
        SoundPlaybackOptions options)
    {
        ArgumentNullException.ThrowIfNull(listener);
        ArgumentNullException.ThrowIfNull(emitter);
        return HandleFor(PlayCore(options, listener, emitter));
    }

    public SoundVoice PlayVoice3D(AudioListener listener, AudioEmitter emitter) =>
        PlayVoice3D(listener, emitter, new SoundPlaybackOptions());

    public void Update()
    {
        ThrowIfDisposed();
        for (int index = 0; index < _voices.Length; index++)
        {
            Voice voice = _voices[index];
            if (voice.Instance.State == SoundState.Stopped) continue;
            ApplyVolumeAndSpatialization(voice);
        }
    }

    public void StopAll(bool immediate = true)
    {
        ThrowIfDisposed();
        for (int index = 0; index < _voices.Length; index++)
        {
            _voices[index].Instance.Stop(immediate);
            _voices[index].Reasons = AudioPauseReasons.None;
        }
    }

    /// <summary>
    /// Starts every idle voice silently, exercises pause, resume and 3D
    /// updates once, then stops them, so MonoGame's first-use allocations
    /// happen now instead of during gameplay. Prefer
    /// <see cref="AudioSystem.WarmUp"/>, which warms all pools together.
    /// </summary>
    /// <returns>The number of voices warmed.</returns>
    public int WarmUp()
    {
        int count = BeginWarmUp();
        EndWarmUp();
        return count;
    }

    public void Dispose()
    {
        if (_disposed) return;
        Bus.RemovePauseTarget(this);
        for (int index = 0; index < _voices.Length; index++)
        {
            _voices[index].Instance.Stop(true);
            _voices[index].Instance.Dispose();
        }
        _disposed = true;
    }

    internal void SetActive(bool active)
    {
        ThrowIfDisposed();
        if (_isActive == active) return;
        _isActive = active;

        for (int index = 0; index < _voices.Length; index++)
        {
            if (active) Release(_voices[index], AudioPauseReasons.Lifecycle);
            else Hold(_voices[index], AudioPauseReasons.Lifecycle);
        }
    }

    void IAudioBusPauseTarget.SyncBusPause()
    {
        if (_disposed) return;
        bool paused = Bus.IsEffectivelyPaused;
        if (paused == _busPaused) return;
        _busPaused = paused;

        for (int index = 0; index < _voices.Length; index++)
        {
            if (paused) Hold(_voices[index], AudioPauseReasons.Bus);
            else Release(_voices[index], AudioPauseReasons.Bus);
        }
    }

    internal int BeginWarmUp()
    {
        ThrowIfDisposed();
        int count = 0;
        for (int index = 0; index < _voices.Length; index++)
        {
            Voice voice = _voices[index];
            if (voice.Instance.State != SoundState.Stopped) continue;

            SoundEffectInstance instance = voice.Instance;
            instance.Volume = 0f;
            instance.IsLooped = true;
            instance.Play();
            instance.Pause();
            instance.Resume();
            _ = instance.State;
            instance.Apply3D(WarmUpListener, WarmUpEmitter);
            voice.WarmingUp = true;
            count++;
        }
        return count;
    }

    internal void EndWarmUp()
    {
        for (int index = 0; index < _voices.Length; index++)
        {
            Voice voice = _voices[index];
            if (!voice.WarmingUp) continue;
            voice.Instance.Stop(true);
            voice.Instance.IsLooped = false;
            voice.WarmingUp = false;
        }
    }

    internal bool IsCurrent(int slot, int generation)
    {
        if (_disposed) return false;
        Voice voice = _voices[slot];
        return voice.Generation == generation && voice.Instance.State != SoundState.Stopped;
    }

    internal SoundEffectInstance InstanceAt(int slot) => _voices[slot].Instance;

    internal float VoiceVolumeAt(int slot) => _voices[slot].BaseVolume;

    internal bool SetVoiceVolume(int slot, float volume)
    {
        Voice voice = _voices[slot];
        voice.BaseVolume = volume;
        voice.Instance.Volume = volume * Bus.EffectiveVolume;
        return true;
    }

    internal bool StopVoice(int slot, bool immediate)
    {
        Voice voice = _voices[slot];
        voice.Instance.Stop(immediate);
        voice.Reasons = AudioPauseReasons.None;
        voice.Generation++;
        return true;
    }

    private SoundVoice HandleFor(int slot) =>
        slot < 0 ? default : new SoundVoice(this, slot, _voices[slot].Generation);

    private int PlayCore(
        SoundPlaybackOptions options,
        AudioListener? listener,
        AudioEmitter? emitter)
    {
        ThrowIfDisposed();
        options.Validate();
        if (!_isActive) return -1;

        int slot = -1;
        for (int index = 0; index < _voices.Length; index++)
        {
            if (_voices[index].Instance.State == SoundState.Stopped)
            {
                slot = index;
                break;
            }
        }

        if (slot < 0 && OverflowPolicy == AudioPoolOverflowPolicy.StealOldest)
        {
            slot = 0;
            for (int index = 1; index < _voices.Length; index++)
                if (_voices[index].Sequence < _voices[slot].Sequence) slot = index;
            _voices[slot].Instance.Stop(true);
        }

        if (slot < 0) return -1;

        Voice voice = _voices[slot];
        voice.Generation++;
        voice.BaseVolume = options.Volume;
        voice.Listener = listener;
        voice.Emitter = emitter;
        voice.Sequence = ++_playSequence;
        voice.Reasons = AudioPauseReasons.None;
        voice.Instance.Pitch = options.Pitch;
        voice.Instance.Pan = options.Pan;
        voice.Instance.IsLooped = options.IsLooped;

        if (_busPaused)
        {
            // Held: reserve and start the voice silently, then pause it at once.
            // It resumes from its start, at its real gain, when the bus resumes.
            voice.Instance.Volume = 0f;
            voice.Instance.Play();
            voice.Instance.Pause();
            voice.Reasons = AudioPauseReasons.Bus;
            ApplyVolumeAndSpatialization(voice);
            return slot;
        }

        ApplyVolumeAndSpatialization(voice);
        voice.Instance.Play();
        // DesktopGL reserves the native source in Play; apply 3D again on it.
        if (listener is not null && emitter is not null)
            voice.Instance.Apply3D(listener, emitter);
        return slot;
    }

    private void Hold(Voice voice, AudioPauseReasons reason)
    {
        if (voice.Reasons != AudioPauseReasons.None)
        {
            // Already held by Nova3D (paused or held start): add the reason.
            if (voice.Instance.State != SoundState.Stopped) voice.Reasons |= reason;
            else voice.Reasons = AudioPauseReasons.None;
            return;
        }

        if (voice.Instance.State != SoundState.Playing) return;
        voice.Instance.Pause();
        voice.Reasons = reason;
    }

    private void Release(Voice voice, AudioPauseReasons reason)
    {
        if ((voice.Reasons & reason) == 0) return;
        voice.Reasons &= ~reason;
        if (voice.Reasons != AudioPauseReasons.None) return;
        if (voice.Instance.State != SoundState.Paused) return;

        ApplyVolumeAndSpatialization(voice);
        voice.Instance.Resume();
    }

    private void ApplyVolumeAndSpatialization(Voice voice)
    {
        voice.Instance.Volume = voice.BaseVolume * Bus.EffectiveVolume;
        if (voice.Listener is not null && voice.Emitter is not null)
            voice.Instance.Apply3D(voice.Listener, voice.Emitter);
    }

    private void ThrowIfDisposed() =>
        ObjectDisposedException.ThrowIf(_disposed, this);

    private sealed class Voice(SoundEffectInstance instance)
    {
        public SoundEffectInstance Instance { get; } = instance;
        public float BaseVolume { get; set; }
        public long Sequence { get; set; }
        public int Generation { get; set; }
        public AudioPauseReasons Reasons { get; set; }
        public bool WarmingUp { get; set; }
        public AudioListener? Listener { get; set; }
        public AudioEmitter? Emitter { get; set; }
    }
}
