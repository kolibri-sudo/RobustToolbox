using System;
using System.Diagnostics.Contracts;
using Robust.Shared.Serialization;
using Robust.Shared.Serialization.Manager.Attributes;

namespace Robust.Shared.Audio;

[Serializable, NetSerializable]
public enum AudioBus : byte
{
    Master,
    Sfx,
    Voice,
    Music,
}

[Serializable, NetSerializable]
public enum PsychoacousticProfile : byte
{
    Neutral,
    NonlinearVocalization,
    BreathCough,
    BallisticCrack,
    SuppressedWeapon,
    ProceduralMusic,
    WhisperOccluded,
}

[Serializable, NetSerializable]
public enum AcousticMaterialProfile : byte
{
    Neutral,
    Metal,
    Flesh,
    OpenField,
}

public partial struct AudioParams
{
    [DataField]
    public AudioBus Bus { get; set; } = AudioBus.Master;

    [DataField]
    public PsychoacousticProfile PsychoacousticProfile { get; set; } = PsychoacousticProfile.Neutral;

    [DataField]
    public float FearIntensity { get; set; } = 0f;

    [DataField]
    public AcousticMaterialProfile AcousticMaterial { get; set; } = AcousticMaterialProfile.Neutral;

    [DataField]
    public bool BypassMasterCompressor { get; set; } = false;

    [Pure]
    public readonly AudioParams WithBus(AudioBus bus)
    {
        var me = this;
        me.Bus = bus;
        return me;
    }

    [Pure]
    public readonly AudioParams WithPsychoacousticProfile(PsychoacousticProfile profile, float fearIntensity = 0f)
    {
        var me = this;
        me.PsychoacousticProfile = profile;
        me.FearIntensity = fearIntensity;
        return me;
    }

    [Pure]
    public readonly AudioParams WithFearIntensity(float fearIntensity)
    {
        var me = this;
        me.FearIntensity = fearIntensity;
        return me;
    }

    [Pure]
    public readonly AudioParams WithAcousticMaterial(AcousticMaterialProfile material)
    {
        var me = this;
        me.AcousticMaterial = material;
        return me;
    }

    [Pure]
    public readonly AudioParams WithBypassMasterCompressor(bool bypass = true)
    {
        var me = this;
        me.BypassMasterCompressor = bypass;
        return me;
    }
}
