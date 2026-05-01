using System;
using Robust.Shared.Console;

namespace Robust.Shared.Audio;

internal sealed class PsychoacousticAudioBusesCommand : LocalizedCommands
{
    public override string Command => "audio_buses";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        foreach (AudioBus bus in Enum.GetValues<AudioBus>())
        {
            var definition = PsychoacousticAudioModel.GetBusDefinition(bus);
            shell.WriteLine($"{definition.Bus}: gain={definition.GainDb:0.0}dB compressor={definition.Dsp.CompressorThresholdDb:0.0}dB/{definition.Dsp.CompressorRatio:0.0}:1 reverb={definition.Dsp.ReverbSend:0.00} convolution={definition.Dsp.ConvolutionSend:0.00}");
        }
    }
}

internal sealed class PsychoacousticAudioProfilesCommand : LocalizedCommands
{
    public override string Command => "audio_profiles";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        foreach (PsychoacousticProfile profile in Enum.GetValues<PsychoacousticProfile>())
        {
            var mix = PsychoacousticAudioModel.EvaluateSource(
                profile,
                AudioBus.Sfx,
                AcousticMaterialProfile.Concrete,
                0.75f,
                3f,
                1f,
                15f,
                1f,
                0.25f,
                1.25f);

            shell.WriteLine($"{profile}: gain={mix.Gain:0.000} pitch={mix.Pitch:0.000} occlusion={mix.Occlusion:0.000} priority={mix.Priority:0.000}");
        }
    }
}
