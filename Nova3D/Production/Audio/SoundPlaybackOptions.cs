namespace Nova3D.Production.Audio;

public enum AudioPoolOverflowPolicy
{
    Reject,
    StealOldest
}

/// <summary>Native MonoGame playback values plus loop intent.</summary>
public readonly record struct SoundPlaybackOptions(
    float Volume = 1f,
    float Pitch = 0f,
    float Pan = 0f,
    bool IsLooped = false)
{
    internal void Validate()
    {
        AudioBus.ValidateVolume(Volume, nameof(Volume));
        ValidatePitch(Pitch, nameof(Pitch));
        ValidatePan(Pan, nameof(Pan));
    }

    internal static void ValidatePitch(float pitch, string parameterName)
    {
        if (!float.IsFinite(pitch) || pitch < -1f || pitch > 1f)
            throw new ArgumentOutOfRangeException(parameterName, "Pitch must be between -1 and 1.");
    }

    internal static void ValidatePan(float pan, string parameterName)
    {
        if (!float.IsFinite(pan) || pan < -1f || pan > 1f)
            throw new ArgumentOutOfRangeException(parameterName, "Pan must be between -1 and 1.");
    }
}
