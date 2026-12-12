namespace Nova3D.Production.Audio;

/// <summary>
/// A named volume category with optional parent gain, allocation-free linear
/// fades and a pause group that holds every voice playing through it.
/// </summary>
public sealed class AudioBus
{
    private readonly List<AudioBus> _children = [];
    private readonly List<IAudioBusPauseTarget> _pauseTargets = [];
    private float _volume = 1f;
    private float _fadeStart = 1f;
    private float _fadeTarget = 1f;
    private float _fadeDuration;
    private float _fadeElapsed;

    internal AudioBus(string name, AudioBus? parent)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Audio bus name cannot be empty.", nameof(name));

        Name = name;
        Parent = parent;
        parent?._children.Add(this);
    }

    public string Name { get; }
    public AudioBus? Parent { get; }

    public float Volume
    {
        get => _volume;
        set
        {
            ValidateVolume(value, nameof(value));
            _volume = value;
            _fadeDuration = 0f;
            _fadeElapsed = 0f;
            _fadeStart = value;
            _fadeTarget = value;
        }
    }

    public bool IsMuted { get; set; }
    public bool IsFading => _fadeDuration > 0f;
    public float EffectiveVolume => IsMuted ? 0f : _volume * (Parent?.EffectiveVolume ?? 1f);

    /// <summary>True after <see cref="Pause"/> on this bus itself.</summary>
    public bool IsPaused { get; private set; }

    /// <summary>True when this bus or any parent is paused.</summary>
    public bool IsEffectivelyPaused => IsPaused || (Parent?.IsEffectivelyPaused ?? false);

    /// <summary>
    /// Pauses every voice playing through this bus and its child buses, and
    /// holds new plays on them until <see cref="Resume"/>. Other buses keep
    /// playing. Voices that gameplay paused itself are not touched.
    /// </summary>
    public void Pause()
    {
        if (IsPaused) return;
        IsPaused = true;
        NotifyPauseChanged();
    }

    /// <summary>
    /// Resumes the voices this bus pause held, unless a parent bus is still
    /// paused or the audio system is inactive (window focus lost).
    /// </summary>
    public void Resume()
    {
        if (!IsPaused) return;
        IsPaused = false;
        NotifyPauseChanged();
    }

    public void FadeTo(float volume, TimeSpan duration)
    {
        ValidateVolume(volume, nameof(volume));
        if (duration < TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(duration), "Fade duration cannot be negative.");

        float seconds = (float)duration.TotalSeconds;
        if (seconds == 0f)
        {
            Volume = volume;
            return;
        }

        _fadeStart = _volume;
        _fadeTarget = volume;
        _fadeDuration = seconds;
        _fadeElapsed = 0f;
    }

    internal void Update(float elapsedSeconds)
    {
        if (_fadeDuration <= 0f) return;

        _fadeElapsed = MathF.Min(_fadeElapsed + elapsedSeconds, _fadeDuration);
        float amount = _fadeElapsed / _fadeDuration;
        _volume = _fadeStart + ((_fadeTarget - _fadeStart) * amount);
        if (_fadeElapsed >= _fadeDuration)
        {
            _volume = _fadeTarget;
            _fadeDuration = 0f;
        }
    }

    internal void AddPauseTarget(IAudioBusPauseTarget target) => _pauseTargets.Add(target);

    internal void RemovePauseTarget(IAudioBusPauseTarget target) => _pauseTargets.Remove(target);

    internal static void ValidateVolume(float value, string parameterName)
    {
        if (!float.IsFinite(value) || value < 0f || value > 1f)
            throw new ArgumentOutOfRangeException(parameterName, "Volume must be finite and between 0 and 1.");
    }

    private void NotifyPauseChanged()
    {
        for (int index = 0; index < _pauseTargets.Count; index++)
            _pauseTargets[index].SyncBusPause();
        for (int index = 0; index < _children.Count; index++)
            _children[index].NotifyPauseChanged();
    }
}

/// <summary>Playback owner that follows <see cref="AudioBus.IsEffectivelyPaused"/>.</summary>
internal interface IAudioBusPauseTarget
{
    /// <summary>Re-reads the bus pause state and pauses or resumes; idempotent.</summary>
    void SyncBusPause();
}

/// <summary>Why Nova3D holds a voice paused; it resumes only when no reason remains.</summary>
[Flags]
internal enum AudioPauseReasons : byte
{
    None = 0,
    Lifecycle = 1,
    Bus = 2,
    Caller = 4
}
