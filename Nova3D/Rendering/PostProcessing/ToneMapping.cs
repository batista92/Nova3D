namespace Nova3D.Rendering.PostProcessing;

/// <summary>Tone curve of the <see cref="HdrPostProcessPipeline"/> composite.</summary>
public enum ToneMapping
{
    /// <summary>
    /// Default (the 0.4 composite): decode the scene, scale by
    /// <see cref="HdrPostProcessPipeline.Exposure"/> and the grade exposure, apply
    /// the ACES curve, then grade and encode. Nova3D's forward shaders already
    /// tone-map, so this compresses them a second time (white ends near 0.86).
    /// </summary>
    Aces = 0,

    /// <summary>
    /// No tone curve, for a scene that is already display colour: decode, add
    /// bloom, scale by the grade exposure only, clamp to [0, 1], then grade and
    /// encode. With an identity grade, zero bloom and FXAA off the output equals
    /// the scene within 1/255. <see cref="HdrPostProcessPipeline.Exposure"/> is not used.
    /// </summary>
    None = 1
}
