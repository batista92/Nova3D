using Microsoft.Xna.Framework.Audio;

namespace Nova3D.Production.Audio;

/// <summary>
/// Allocation-free, generation-checked handle to one voice started by
/// <see cref="SoundEffectPool.PlayVoice(SoundPlaybackOptions)"/>.
/// </summary>
/// <remarks>
/// The handle stays valid while its voice plays, is paused or is held by a bus
/// pause. Once the voice stops, is stolen for another play, or its pool is
/// disposed, the handle is stale: queries report a stopped voice and every
/// command is a no-op that returns <see langword="false"/>. <c>default</c> is a
/// stale handle (a rejected play returns it).
/// </remarks>
public readonly struct SoundVoice : IEquatable<SoundVoice>
{
    private readonly SoundEffectPool? _pool;
    private readonly int _slot;
    private readonly int _generation;

    internal SoundVoice(SoundEffectPool pool, int slot, int generation)
    {
        _pool = pool;
        _slot = slot;
        _generation = generation;
    }

    /// <summary>The pool that started the voice; null for <c>default</c>.</summary>
    public SoundEffectPool? Pool => _pool;

    /// <summary>True while the handle still refers to the voice it started.</summary>
    public bool IsValid => _pool is not null && _pool.IsCurrent(_slot, _generation);

    /// <summary>Native state of the voice, or <see cref="SoundState.Stopped"/> when stale.</summary>
    public SoundState State => IsValid ? _pool!.InstanceAt(_slot).State : SoundState.Stopped;

    /// <summary>
    /// The pooled MonoGame instance, or null when stale. Do not keep it: the pool
    /// reuses it for later plays. Its <c>Volume</c> is rewritten by the pool;
    /// use <see cref="SetVolume"/> instead.
    /// </summary>
    public SoundEffectInstance? Instance => IsValid ? _pool!.InstanceAt(_slot) : null;

    /// <summary>The voice gain before bus gain (0..1), or 0 when stale.</summary>
    public float Volume => IsValid ? _pool!.VoiceVolumeAt(_slot) : 0f;

    /// <summary>Native pitch (-1..1), or 0 when stale.</summary>
    public float Pitch => IsValid ? _pool!.InstanceAt(_slot).Pitch : 0f;

    /// <summary>Native pan (-1..1), or 0 when stale.</summary>
    public float Pan => IsValid ? _pool!.InstanceAt(_slot).Pan : 0f;

    /// <summary>
    /// Sets the voice gain (0..1). The pool plays it at voice gain x bus
    /// effective volume and keeps the voice gain across bus changes.
    /// </summary>
    public bool SetVolume(float volume)
    {
        AudioBus.ValidateVolume(volume, nameof(volume));
        return IsValid && _pool!.SetVoiceVolume(_slot, volume);
    }

    /// <summary>Sets native pitch in octaves (-1..1).</summary>
    public bool SetPitch(float pitch)
    {
        SoundPlaybackOptions.ValidatePitch(pitch, nameof(pitch));
        if (!IsValid) return false;
        _pool!.InstanceAt(_slot).Pitch = pitch;
        return true;
    }

    /// <summary>Sets native pan (-1..1). 3D voices take their position from Apply3D instead.</summary>
    public bool SetPan(float pan)
    {
        SoundPlaybackOptions.ValidatePan(pan, nameof(pan));
        if (!IsValid) return false;
        _pool!.InstanceAt(_slot).Pan = pan;
        return true;
    }

    /// <summary>Stops the voice and makes this handle stale.</summary>
    public bool Stop(bool immediate = true) =>
        IsValid && _pool!.StopVoice(_slot, immediate);

    public bool Equals(SoundVoice other) =>
        ReferenceEquals(_pool, other._pool) && _slot == other._slot && _generation == other._generation;

    public override bool Equals(object? obj) => obj is SoundVoice other && Equals(other);

    public override int GetHashCode() =>
        HashCode.Combine(_pool is null ? 0 : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(_pool), _slot, _generation);

    public static bool operator ==(SoundVoice left, SoundVoice right) => left.Equals(right);

    public static bool operator !=(SoundVoice left, SoundVoice right) => !left.Equals(right);
}
