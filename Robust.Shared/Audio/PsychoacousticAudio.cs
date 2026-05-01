using System;
using System.Diagnostics.Contracts;
using Robust.Shared.Serialization;

namespace Robust.Shared.Audio;

/// <summary>
/// Logical mixer buses used by the horror audio pipeline.
/// </summary>
[Serializable, NetSerializable]
public enum AudioBus : byte
{
    Master,
    Ambience,
    Music,
    Sfx,
    Voice,
    Ui,
    FearLayer,
}

/// <summary>
/// First-class psychoacoustic processing profiles applied after ordinary audio parameters.
/// </summary>
[Serializable, NetSerializable]
public enum PsychoacousticProfile : byte
{
    Neutral,
    NonlinearVocalization,
    InfrasoundCarrier,
    RoughnessStinger,
    LoomingThreat,
    StartleBurst,
    WhisperOccluded,
    BreathCough,
    SuppressedWeapon,
    BallisticCrack,
    StructuralTransmission,
    VentResonance,
    ProceduralMusic,
}

/// <summary>
/// Material families used by distance attenuation, occlusion, and reverb selection.
/// </summary>
[Serializable, NetSerializable]
public enum AcousticMaterialProfile : byte
{
    Anechoic,
    Carpet,
    Concrete,
    OpenField,
    Wood,
    Metal,
    Glass,
    Flesh,
    Tile,
}

/// <summary>
/// Parameters for a lightweight, source-local DSP chain.
/// </summary>
[Serializable, NetSerializable]
public readonly record struct AudioDspChain(
    float CompressorThresholdDb,
    float CompressorRatio,
    float EqLowShelfDb,
    float EqPresenceDb,
    float EqHighShelfDb,
    float Saturation,
    float ReverbSend,
    float ConvolutionSend);

/// <summary>
/// Static bus definition. Runtime code keeps these immutable and applies only scalar gains on the hot path.
/// </summary>
[Serializable, NetSerializable]
public readonly record struct AudioBusDefinition(AudioBus Bus, float GainDb, AudioDspChain Dsp);

/// <summary>
/// Output of the psychoacoustic model for a single source update.
/// </summary>
public readonly record struct PsychoacousticSourceMix(float Gain, float Pitch, float Occlusion, float Priority);

/// <summary>
/// Deterministic psychoacoustic formulas used by both client audio and content-side classification.
/// The values are deliberately bounded: fear design should bias perception without causing clipping,
/// zipper noise, or unpredictable source allocation.
/// </summary>
public static class PsychoacousticAudioModel
{
    public const int MaxActiveVoices = 128;
    public const float NearFieldRadius = 0.3f;
    public const float SpeedOfSound = 343f;

    /// <summary>
    /// Returns a static bus definition. The DSP chain describes the intended processing order:
    /// compressor, equalizer, saturation, and spatial send. OpenAL EFX maps the chain to source
    /// gain, low-pass, and auxiliary sends; future backends can map it to a full sample DSP graph.
    /// </summary>
    [Pure]
    public static AudioBusDefinition GetBusDefinition(AudioBus bus)
    {
        return bus switch
        {
            AudioBus.Ambience => new(bus, -3f, new(-18f, 2.0f, 1.5f, -1.0f, -2.0f, 0.08f, 0.58f, 0.42f)),
            AudioBus.Music => new(bus, -4f, new(-16f, 2.2f, 0.5f, 0.0f, -1.5f, 0.06f, 0.28f, 0.24f)),
            AudioBus.Sfx => new(bus, 0f, new(-10f, 3.5f, 0.0f, 1.0f, 0.0f, 0.03f, 0.18f, 0.12f)),
            AudioBus.Voice => new(bus, 0f, new(-14f, 2.6f, -1.5f, 2.0f, 1.0f, 0.02f, 0.12f, 0.10f)),
            AudioBus.Ui => new(bus, -6f, new(-12f, 2.0f, 0.0f, 1.0f, 0.0f, 0.0f, 0.0f, 0.0f)),
            AudioBus.FearLayer => new(bus, -36f, new(-24f, 1.4f, 3.0f, -3.0f, -5.0f, 0.18f, 0.72f, 0.65f)),
            _ => new(AudioBus.Master, 0f, new(-8f, 2.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f)),
        };
    }

    /// <summary>
    /// Physically grounded distance gain: inverse-square energy with perceptual log compression.
    /// A bounded near-field term reinforces intimate sounds inside 30 cm without exploding to infinity.
    /// </summary>
    [Pure]
    public static float EvaluateDistanceGain(float distance, float referenceDistance, float maxDistance, float rolloff)
    {
        if (rolloff <= 0f)
            return 1f;

        if (distance >= maxDistance)
            return 0f;

        var safeReference = MathF.Max(referenceDistance, 0.05f);
        var safeDistance = MathF.Max(distance, safeReference);
        var inverseSquare = safeReference * safeReference / (safeDistance * safeDistance);
        var perceptual = MathF.Pow(inverseSquare, 0.38f * MathF.Max(rolloff, 0.01f));

        if (distance < NearFieldRadius)
        {
            var near = 1f - distance / NearFieldRadius;
            perceptual *= 1f + near * near * 0.75f;
        }

        return Math.Clamp(perceptual, 0f, 2f);
    }

    /// <summary>
    /// Material absorption is encoded as a scalar because the OpenAL hot path exposes a low-pass filter,
    /// not arbitrary FIR convolution. The table follows the same ordering a full convolution backend would use.
    /// </summary>
    [Pure]
    public static float MaterialAbsorption(AcousticMaterialProfile material)
    {
        return material switch
        {
            AcousticMaterialProfile.Anechoic => 0.96f,
            AcousticMaterialProfile.Carpet => 0.72f,
            AcousticMaterialProfile.OpenField => 0.46f,
            AcousticMaterialProfile.Flesh => 0.42f,
            AcousticMaterialProfile.Wood => 0.34f,
            AcousticMaterialProfile.Tile => 0.22f,
            AcousticMaterialProfile.Glass => 0.16f,
            AcousticMaterialProfile.Concrete => 0.12f,
            AcousticMaterialProfile.Metal => 0.08f,
            _ => 0.24f,
        };
    }

    /// <summary>
    /// Smooth occlusion curve: each wall hit contributes a 6 dB/octave low-pass perceptually,
    /// represented here as a continuous OpenAL low-pass intensity.
    /// </summary>
    [Pure]
    public static float EvaluateOcclusion(float rayOcclusion, AcousticMaterialProfile material)
    {
        var materialWeight = 1f + MaterialAbsorption(material);
        return Math.Clamp(rayOcclusion * materialWeight, 0f, 8f);
    }

    /// <summary>
    /// Computes source-local gain, pitch and priority modifiers for psychoacoustic fear cues.
    /// </summary>
    [Pure]
    public static PsychoacousticSourceMix EvaluateSource(
        PsychoacousticProfile profile,
        AudioBus bus,
        AcousticMaterialProfile material,
        float fearIntensity,
        float distance,
        float referenceDistance,
        float maxDistance,
        float rolloffFactor,
        float rawOcclusion,
        float seconds)
    {
        var safeFear = Math.Clamp(fearIntensity, 0f, 1f);
        var gain = EvaluateDistanceGain(distance, referenceDistance, maxDistance, rolloffFactor);

        var pitch = 1f;
        var priority = bus switch
        {
            AudioBus.Voice => 0.82f,
            AudioBus.Sfx => 0.72f,
            AudioBus.FearLayer => 0.68f + safeFear * 0.22f,
            AudioBus.Ambience => 0.34f,
            AudioBus.Music => 0.28f,
            AudioBus.Ui => 0.64f,
            _ => 0.5f,
        };

        switch (profile)
        {
            case PsychoacousticProfile.NonlinearVocalization:
                gain *= 1f + 0.20f * safeFear;
                pitch *= 1f + 0.035f * MathF.Sin(seconds * 91f + safeFear * 13f);
                priority += 0.10f;
                break;
            case PsychoacousticProfile.InfrasoundCarrier:
                gain *= Systems.SharedAudioSystem.VolumeToGain(-40f + 4f * safeFear);
                pitch *= 0.5f;
                priority += 0.06f;
                break;
            case PsychoacousticProfile.RoughnessStinger:
                gain *= 1f + 0.33f * safeFear;
                pitch *= 1f + 0.018f * MathF.Sin(seconds * 38f);
                priority += 0.18f;
                break;
            case PsychoacousticProfile.LoomingThreat:
                gain *= 1f + MathF.Pow(safeFear, 1.7f) * 0.55f;
                pitch *= 1f + safeFear * 0.08f;
                priority += 0.20f;
                break;
            case PsychoacousticProfile.StartleBurst:
                gain *= 1.85f;
                priority = 1f;
                break;
            case PsychoacousticProfile.WhisperOccluded:
                gain *= 0.72f + safeFear * 0.18f;
                pitch *= 0.98f;
                rawOcclusion += 0.7f;
                priority += 0.08f;
                break;
            case PsychoacousticProfile.BreathCough:
                gain *= distance < NearFieldRadius ? 1.35f : 1.05f;
                priority += 0.12f;
                break;
            case PsychoacousticProfile.SuppressedWeapon:
                gain *= 0.58f;
                pitch *= 0.96f;
                rawOcclusion += 0.35f;
                priority += 0.16f;
                break;
            case PsychoacousticProfile.BallisticCrack:
                gain *= 1.2f;
                pitch *= 1.04f;
                priority += 0.14f;
                break;
            case PsychoacousticProfile.StructuralTransmission:
                gain *= 0.48f;
                rawOcclusion += 1.2f;
                priority += 0.04f;
                break;
            case PsychoacousticProfile.VentResonance:
                gain *= 0.72f;
                pitch *= 1f + 0.02f * MathF.Sin(seconds * SpeedOfSound / 8f);
                rawOcclusion += 0.45f;
                priority += 0.05f;
                break;
            case PsychoacousticProfile.ProceduralMusic:
                gain *= 0.88f + safeFear * 0.20f;
                pitch *= 1f - safeFear * 0.015f;
                priority += 0.02f;
                break;
        }

        var occlusion = EvaluateOcclusion(rawOcclusion, material);
        return new PsychoacousticSourceMix(Math.Clamp(gain, 0f, 2.5f), Math.Clamp(pitch, 0.5f, 2f), occlusion, Math.Clamp(priority, 0f, 1f));
    }
}
