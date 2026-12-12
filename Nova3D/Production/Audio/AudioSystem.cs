using Microsoft.Xna.Framework.Audio;

namespace Nova3D.Production.Audio;

/// <summary>
/// Game-owned coordinator for audio buses, music and bounded SFX pools.
/// </summary>
public sealed class AudioSystem : IDisposable
{
    private readonly List<SoundEffectPool> _pools = [];
    private readonly List<CrossfadeMusicPlayer> _musicPlayers = [];
    private bool _isActive = true;
    private bool _disposed;

    public AudioSystem()
    {
        Mixer = new AudioMixer();
        Music = new MusicChannel(Mixer.Music);
    }

    public AudioMixer Mixer { get; }

    /// <summary>Single-song music over the global <c>MediaPlayer</c> (no crossfade).</summary>
    public MusicChannel Music { get; }

    public bool IsActive => _isActive;

    public SoundEffectPool CreateSoundPool(
        SoundEffect soundEffect,
        int capacity = 8,
        AudioBus? bus = null,
        AudioPoolOverflowPolicy overflowPolicy = AudioPoolOverflowPolicy.Reject)
    {
        ThrowIfDisposed();
        var pool = new SoundEffectPool(soundEffect, bus ?? Mixer.Sfx, capacity, overflowPolicy);
        pool.SetActive(_isActive);
        _pools.Add(pool);
        return pool;
    }

    /// <summary>
    /// Creates a two-deck <see cref="CrossfadeMusicPlayer"/> on
    /// <paramref name="bus"/> (default <see cref="AudioMixer.Music"/>). The
    /// system updates, pauses for focus loss and disposes it. Use it instead
    /// of <see cref="Music"/> for crossfades; do not play both at once.
    /// </summary>
    public CrossfadeMusicPlayer CreateCrossfadeMusic(AudioBus? bus = null)
    {
        ThrowIfDisposed();
        var player = new CrossfadeMusicPlayer(bus ?? Mixer.Music);
        player.SetActive(_isActive);
        _musicPlayers.Add(player);
        return player;
    }

    public void Update(TimeSpan elapsed)
    {
        ThrowIfDisposed();
        if (elapsed < TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(elapsed));
        float seconds = (float)elapsed.TotalSeconds;
        Mixer.Update(seconds);
        Music.Update(seconds);
        for (int index = 0; index < _musicPlayers.Count; index++) _musicPlayers[index].Update(seconds);
        for (int index = 0; index < _pools.Count; index++) _pools[index].Update();
    }

    /// <summary>Pause/resume only playback that this system paused due to focus loss.</summary>
    public void SetActive(bool active)
    {
        ThrowIfDisposed();
        if (_isActive == active) return;
        _isActive = active;
        Music.SetActive(active);
        for (int index = 0; index < _musicPlayers.Count; index++) _musicPlayers[index].SetActive(active);
        for (int index = 0; index < _pools.Count; index++) _pools[index].SetActive(active);
    }

    /// <summary>
    /// Plays every idle pooled voice and one prepared instance per music deck
    /// together, silently, exercises pause/resume/3D once, then stops them.
    /// MonoGame DesktopGL grows its in-use OpenAL source list the first time
    /// that many voices play at once (56-280 B per growth), so call this at
    /// load, after creating every pool and preparing music, to keep the first
    /// busy gameplay moments at 0 B. Voices already playing are left alone.
    /// </summary>
    /// <returns>The number of voices played together.</returns>
    public int WarmUp()
    {
        ThrowIfDisposed();
        int count = 0;
        try
        {
            for (int index = 0; index < _pools.Count; index++) count += _pools[index].BeginWarmUp();
            for (int index = 0; index < _musicPlayers.Count; index++) count += _musicPlayers[index].BeginWarmUp();
        }
        finally
        {
            for (int index = 0; index < _pools.Count; index++) _pools[index].EndWarmUp();
            for (int index = 0; index < _musicPlayers.Count; index++) _musicPlayers[index].EndWarmUp();
        }
        return count;
    }

    public void Dispose()
    {
        if (_disposed) return;
        for (int index = _pools.Count - 1; index >= 0; index--) _pools[index].Dispose();
        _pools.Clear();
        for (int index = _musicPlayers.Count - 1; index >= 0; index--) _musicPlayers[index].Dispose();
        _musicPlayers.Clear();
        Music.Dispose();
        _disposed = true;
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);
}
