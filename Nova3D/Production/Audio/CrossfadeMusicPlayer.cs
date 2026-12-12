using Microsoft.Xna.Framework.Audio;

namespace Nova3D.Production.Audio;

/// <summary>
/// Two-deck music player that overlaps tracks with an equal-power crossfade.
/// Tracks are ContentManager-owned <see cref="SoundEffect"/>s (MGCB
/// <c>SoundEffectProcessor</c>), not <c>Song</c>s, because MonoGame's
/// <c>MediaPlayer</c> plays one song at a time.
/// </summary>
/// <remarks>
/// A <see cref="SoundEffect"/> is decoded in memory: music costs
/// sample rate x channels x 2 bytes per second while loaded (about 10 MB per
/// minute of 44.1 kHz stereo). The player owns the instances it creates and
/// borrows the tracks; dispose it (through <see cref="AudioSystem"/>) before
/// unloading the content that owns them.
/// </remarks>
public sealed class CrossfadeMusicPlayer : IDisposable, IAudioBusPauseTarget
{
    private const float HalfPi = MathF.PI / 2f;

    private readonly Deck[] _decks = [new Deck(), new Deck()];
    private int _incoming;
    private AudioPauseReasons _reasons;
    private bool _disposed;

    internal CrossfadeMusicPlayer(AudioBus bus)
    {
        Bus = bus;
        if (bus.IsEffectivelyPaused) _reasons = AudioPauseReasons.Bus;
        bus.AddPauseTarget(this);
    }

    public AudioBus Bus { get; }

    /// <summary>The track playing or fading in, or null when stopped or fading out.</summary>
    public SoundEffect? CurrentTrack
    {
        get
        {
            Deck deck = _decks[_incoming];
            return deck.IsActive && !deck.StopAtEnd ? deck.Track : null;
        }
    }

    /// <summary>True while any deck plays, is paused or fades.</summary>
    public bool IsPlaying => _decks[0].IsActive || _decks[1].IsActive;

    public bool IsCrossfading => _decks[0].IsActive && _decks[1].IsActive;

    /// <summary>Native state of the current deck (Paused while paused or held).</summary>
    public SoundState State => _decks[_incoming].Instance?.State ?? SoundState.Stopped;

    /// <summary>True after <see cref="Pause"/> until <see cref="Resume"/>.</summary>
    public bool IsPaused => (_reasons & AudioPauseReasons.Caller) != 0;

    /// <summary>Crossfade gain (0..1) of the current deck, before track volume and bus.</summary>
    public float IncomingGain => _decks[_incoming].IsActive ? _decks[_incoming].Gain : 0f;

    /// <summary>Crossfade gain (0..1) of the deck fading out, or 0.</summary>
    public float OutgoingGain => _decks[1 - _incoming].IsActive ? _decks[1 - _incoming].Gain : 0f;

    /// <summary>
    /// Equal-power crossfade curve: <paramref name="outgoing"/> = cos(p·π/2) and
    /// <paramref name="incoming"/> = sin(p·π/2), so outgoing² + incoming² = 1
    /// and the summed power of two uncorrelated tracks stays constant.
    /// </summary>
    /// <param name="progress">Crossfade progress, clamped to 0..1.</param>
    public static void EqualPowerGains(float progress, out float outgoing, out float incoming)
    {
        if (!float.IsFinite(progress))
            throw new ArgumentOutOfRangeException(nameof(progress), "Progress must be finite.");

        if (progress <= 0f)
        {
            outgoing = 1f;
            incoming = 0f;
            return;
        }

        if (progress >= 1f)
        {
            outgoing = 0f;
            incoming = 1f;
            return;
        }

        float angle = progress * HalfPi;
        outgoing = MathF.Cos(angle);
        incoming = MathF.Sin(angle);
    }

    /// <summary>
    /// Creates the instances a track needs on both decks now (load time), so a
    /// later <see cref="Play"/> of it allocates nothing.
    /// </summary>
    public void Prepare(SoundEffect track)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(track);
        _decks[0].InstanceFor(track);
        _decks[1].InstanceFor(track);
    }

    /// <summary>
    /// Crossfades from the current track to <paramref name="track"/>. A zero
    /// duration cuts. Playing the current track again keeps it playing (and
    /// fades it back in if it was fading out) unless <paramref name="restart"/>
    /// is true, which crossfades into a fresh copy from its start. A change
    /// during a crossfade stops the oldest track at once.
    /// </summary>
    public void Play(
        SoundEffect track,
        TimeSpan crossfade = default,
        bool loop = true,
        float volume = 1f,
        bool restart = false)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(track);
        if (crossfade < TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(crossfade));
        AudioBus.ValidateVolume(volume, nameof(volume));
        float seconds = (float)crossfade.TotalSeconds;

        Deck current = _decks[_incoming];
        if (!restart && current.IsActive && ReferenceEquals(current.Track, track))
        {
            current.TrackVolume = volume;
            current.Instance!.IsLooped = loop;
            current.BeginFade(1f, seconds, stopAtEnd: false);
            Apply(current);
            return;
        }

        Deck outgoing = _decks[1 - _incoming];
        if (outgoing.IsActive) outgoing.StopNow();

        if (current.IsActive)
        {
            if (seconds == 0f) current.StopNow();
            else current.BeginFade(0f, seconds, stopAtEnd: true);
        }

        _incoming = 1 - _incoming;
        Deck next = _decks[_incoming];
        next.Start(track, loop, volume);
        next.Gain = seconds == 0f ? 1f : 0f;
        next.BeginFade(1f, seconds, stopAtEnd: false);

        SoundEffectInstance instance = next.Instance!;
        if (_reasons != AudioPauseReasons.None)
        {
            // Held while paused: start silently, pause at once, resume later.
            instance.Volume = 0f;
            instance.Play();
            instance.Pause();
            next.PausedByPlayer = true;
            return;
        }

        Apply(next);
        instance.Play();
    }

    /// <summary>Fades every deck out over <paramref name="fadeOut"/>, then stops.</summary>
    public void Stop(TimeSpan fadeOut = default)
    {
        ThrowIfDisposed();
        if (fadeOut < TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(fadeOut));
        float seconds = (float)fadeOut.TotalSeconds;

        for (int index = 0; index < _decks.Length; index++)
        {
            Deck deck = _decks[index];
            if (!deck.IsActive) continue;
            if (seconds == 0f) deck.StopNow();
            else if (!deck.StopAtEnd) deck.BeginFade(0f, seconds, stopAtEnd: true);
        }
    }

    /// <summary>Pauses both decks and freezes any crossfade until <see cref="Resume"/>.</summary>
    public void Pause()
    {
        ThrowIfDisposed();
        AddReason(AudioPauseReasons.Caller);
    }

    /// <summary>
    /// Resumes what <see cref="Pause"/> held, unless the bus is paused or the
    /// system is inactive.
    /// </summary>
    public void Resume()
    {
        ThrowIfDisposed();
        RemoveReason(AudioPauseReasons.Caller);
    }

    public void Dispose()
    {
        if (_disposed) return;
        Bus.RemovePauseTarget(this);
        _decks[0].Dispose();
        _decks[1].Dispose();
        _disposed = true;
    }

    internal void Update(float elapsedSeconds)
    {
        if (_disposed) return;
        for (int index = 0; index < _decks.Length; index++)
        {
            Deck deck = _decks[index];
            if (deck.Instance is null) continue;
            if (!deck.IsActive)
            {
                deck.Clear();
                continue;
            }

            if (_reasons == AudioPauseReasons.None && deck.Advance(elapsedSeconds))
            {
                deck.StopNow();
                continue;
            }

            Apply(deck);
        }
    }

    internal void SetActive(bool active)
    {
        if (_disposed) return;
        if (active) RemoveReason(AudioPauseReasons.Lifecycle);
        else AddReason(AudioPauseReasons.Lifecycle);
    }

    void IAudioBusPauseTarget.SyncBusPause()
    {
        if (_disposed) return;
        if (Bus.IsEffectivelyPaused) AddReason(AudioPauseReasons.Bus);
        else RemoveReason(AudioPauseReasons.Bus);
    }

    internal int BeginWarmUp()
    {
        int count = 0;
        for (int index = 0; index < _decks.Length; index++)
            if (_decks[index].BeginWarmUp()) count++;
        return count;
    }

    internal void EndWarmUp()
    {
        _decks[0].EndWarmUp();
        _decks[1].EndWarmUp();
    }

    private void AddReason(AudioPauseReasons reason)
    {
        bool wasHeld = _reasons != AudioPauseReasons.None;
        _reasons |= reason;
        if (wasHeld) return;

        for (int index = 0; index < _decks.Length; index++)
        {
            Deck deck = _decks[index];
            if (deck.Instance is null || deck.Instance.State != SoundState.Playing) continue;
            deck.Instance.Pause();
            deck.PausedByPlayer = true;
        }
    }

    private void RemoveReason(AudioPauseReasons reason)
    {
        if ((_reasons & reason) == 0) return;
        _reasons &= ~reason;
        if (_reasons != AudioPauseReasons.None) return;

        for (int index = 0; index < _decks.Length; index++)
        {
            Deck deck = _decks[index];
            if (!deck.PausedByPlayer) continue;
            deck.PausedByPlayer = false;
            if (deck.Instance is null || deck.Instance.State != SoundState.Paused) continue;
            Apply(deck);
            deck.Instance.Resume();
        }
    }

    private void Apply(Deck deck)
    {
        if (deck.Instance is null) return;
        float volume = deck.Gain * deck.TrackVolume * Bus.EffectiveVolume;
        deck.Instance.Volume = Math.Clamp(volume, 0f, 1f);
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    private sealed class Deck : IDisposable
    {
        private readonly Dictionary<SoundEffect, SoundEffectInstance> _instances =
            new(ReferenceEqualityComparer.Instance);
        private SoundEffectInstance? _warming;
        private float _fadeFrom;
        private float _fadeTo = 1f;
        private float _fadeElapsed;
        private float _fadeDuration;

        public SoundEffect? Track { get; private set; }
        public SoundEffectInstance? Instance { get; private set; }
        public float TrackVolume { get; set; } = 1f;
        public float Gain { get; set; }
        public bool StopAtEnd { get; private set; }
        public bool PausedByPlayer { get; set; }
        public bool IsActive => Instance is not null && Instance.State != SoundState.Stopped;

        public SoundEffectInstance InstanceFor(SoundEffect track)
        {
            if (!_instances.TryGetValue(track, out SoundEffectInstance? instance))
            {
                instance = track.CreateInstance();
                _instances.Add(track, instance);
            }
            return instance;
        }

        public void Start(SoundEffect track, bool loop, float volume)
        {
            Track = track;
            Instance = InstanceFor(track);
            Instance.Stop(true);
            Instance.IsLooped = loop;
            Instance.Pitch = 0f;
            Instance.Pan = 0f;
            TrackVolume = volume;
            PausedByPlayer = false;
        }

        public void BeginFade(float target, float seconds, bool stopAtEnd)
        {
            StopAtEnd = stopAtEnd;
            _fadeFrom = Gain;
            _fadeTo = target;
            _fadeElapsed = 0f;
            _fadeDuration = seconds;
            if (seconds == 0f) Gain = target;
        }

        /// <summary>Advances the fade; true when a fade-out has finished.</summary>
        public bool Advance(float elapsedSeconds)
        {
            if (_fadeDuration <= 0f) return StopAtEnd && Gain <= 0f;

            _fadeElapsed = MathF.Min(_fadeElapsed + elapsedSeconds, _fadeDuration);
            EqualPowerGains(_fadeElapsed / _fadeDuration, out float fall, out float rise);
            Gain = _fadeTo > _fadeFrom
                ? _fadeFrom + ((_fadeTo - _fadeFrom) * rise)
                : _fadeTo + ((_fadeFrom - _fadeTo) * fall);

            if (_fadeElapsed < _fadeDuration) return false;
            Gain = _fadeTo;
            _fadeDuration = 0f;
            return StopAtEnd;
        }

        public void StopNow()
        {
            Instance?.Stop(true);
            Clear();
        }

        public void Clear()
        {
            Track = null;
            Instance = null;
            Gain = 0f;
            StopAtEnd = false;
            PausedByPlayer = false;
            _fadeDuration = 0f;
        }

        public bool BeginWarmUp()
        {
            foreach (SoundEffectInstance instance in _instances.Values)
            {
                if (ReferenceEquals(instance, Instance) || instance.State != SoundState.Stopped) continue;
                instance.Volume = 0f;
                instance.IsLooped = true;
                instance.Play();
                instance.Pause();
                instance.Resume();
                _warming = instance;
                return true;
            }
            return false;
        }

        public void EndWarmUp()
        {
            if (_warming is null) return;
            _warming.Stop(true);
            _warming.IsLooped = false;
            _warming = null;
        }

        public void Dispose()
        {
            foreach (SoundEffectInstance instance in _instances.Values)
            {
                instance.Stop(true);
                instance.Dispose();
            }
            _instances.Clear();
            Clear();
        }
    }
}
