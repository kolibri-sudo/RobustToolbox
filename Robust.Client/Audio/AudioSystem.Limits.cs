using System.Collections.Generic;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Components;
using System.Runtime.InteropServices;
using Robust.Shared;
using Robust.Shared.GameObjects;

namespace Robust.Client.Audio;

public sealed partial class AudioSystem
{
    /*
     * Handles limiting concurrent sounds for audio to avoid blowing the source budget on one sound getting spammed.
     */

    private readonly Dictionary<string, int> _playingCount = new();

    private int _maxConcurrent;

    private void InitializeLimit()
    {
        Subs.CVar(CfgManager, CVars.AudioDefaultConcurrent, SetConcurrentLimit, true);
    }

    private void SetConcurrentLimit(int obj)
    {
        _maxConcurrent = obj;
    }

    private bool TryAudioLimit(Entity<AudioComponent> requesting, string sound)
    {
        if (string.IsNullOrEmpty(sound))
            return true;

        ref var count = ref CollectionsMarshal.GetValueRefOrAddDefault(_playingCount, sound, out _);

        if (count >= _maxConcurrent)
            return false;

        if (!TryReserveVoice(requesting))
            return false;

        count++;
        return true;
    }

    private bool TryReserveVoice(Entity<AudioComponent> requesting)
    {
        var activeVoices = 0;
        EntityUid? stealTarget = null;
        var stealPriority = float.MaxValue;
        var requestingPriority = GetVoicePriority(requesting.Comp.Params);
        var query = AllEntityQuery<AudioComponent>();

        while (query.MoveNext(out var uid, out var audio))
        {
            if (uid == requesting.Owner || audio.LifeStage >= ComponentLifeStage.Stopping)
                continue;

            if (audio.State != AudioState.Playing)
                continue;

            activeVoices++;
            var priority = GetVoicePriority(audio.Params);
            if (priority < stealPriority)
            {
                stealPriority = priority;
                stealTarget = uid;
            }
        }

        if (activeVoices < PsychoacousticAudioModel.MaxActiveVoices)
            return true;

        if (stealTarget == null || stealPriority > requestingPriority)
            return false;

        QueueDel(stealTarget.Value);
        return true;
    }

    private static float GetVoicePriority(AudioParams parameters)
    {
        if (parameters.BypassMasterCompressor)
            return 1.1f;

        return PsychoacousticAudioModel.EvaluateSource(
            parameters.PsychoacousticProfile,
            parameters.Bus,
            parameters.AcousticMaterial,
            parameters.FearIntensity,
            0f,
            parameters.ReferenceDistance,
            parameters.MaxDistance,
            parameters.RolloffFactor,
            0f,
            0f).Priority;
    }

    private void RemoveAudioLimit(string sound)
    {
        if (!_playingCount.TryGetValue(sound, out var count))
            return;

        count--;

        if (count <= 0)
        {
            _playingCount.Remove(sound);
            return;
        }

        _playingCount[sound] = count;
    }
}
