namespace Nova3D.Rendering.Water;

/// <summary>
/// Integrates the water wave phase on the CPU: the phase advances at the current
/// <see cref="WaterAppearance.WaveSpeed"/> between two observations, so a speed
/// change only changes the rate and never moves the waves (0.5.0-rc.1 computed
/// <c>time * speed</c> in the shader, which raced during a ramp and ran backwards
/// when the speed dropped).
/// </summary>
/// <remarks>
/// The phase is piecewise linear in the clock: <c>anchorPhase + (time - anchorTime) * speed</c>,
/// re-anchored at the previous observation whenever the speed changes. Until the
/// first change it is <c>time * speed</c> exactly, so a constant speed of 1 gives
/// <c>phase == time</c> bit for bit (the 0.4 water). Anchors are kept in double
/// precision; no state grows and nothing allocates.
/// </remarks>
internal struct WaterWavePhase
{
    private double _anchorPhase;
    private double _anchorTime;
    private float _anchorSpeed;
    private float _lastTime;
    private bool _started;

    /// <summary>Phase bound by the last <see cref="Advance"/>.</summary>
    public float Phase { get; private set; }

    /// <summary>Observes the clock and the current speed and returns the phase.</summary>
    public float Advance(float time, float speed)
    {
        if (!_started)
        {
            _started = true;
            _anchorPhase = 0d;
            _anchorTime = 0d;
            _anchorSpeed = speed;
        }
        else if (speed != _anchorSpeed)
        {
            // The old speed held up to the previous observation; the new one from there.
            _anchorPhase += ((double)_lastTime - _anchorTime) * _anchorSpeed;
            _anchorTime = _lastTime;
            _anchorSpeed = speed;
        }
        _lastTime = time;
        Phase = (float)(_anchorPhase + ((double)time - _anchorTime) * _anchorSpeed);
        return Phase;
    }

    /// <summary>Forgets the speed history: the next phase is <c>time * speed</c>.</summary>
    public void Reset() => this = default;
}
