using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using Photon.Voice.Unity;
using UnityEngine;

namespace RoomTools.Game;

internal sealed class MicrophoneMusicMode
{
    private static MicrophoneMusicMode? instance;
    private readonly ConfigEntry<bool> enabled;
    private readonly HashSet<WebRtcAudioDsp> changed = new();

    internal MicrophoneMusicMode(ConfigEntry<bool> enabled)
    {
        this.enabled = enabled;
    }

    internal void Install(Harmony harmony)
    {
        harmony.Patch(AccessTools.DeclaredMethod(typeof(WebRtcAudioDsp), "Awake"),
            postfix: new HarmonyMethod(typeof(MicrophoneMusicMode), nameof(OnDspAwake)));
        instance = this;
        enabled.SettingChanged += OnSettingChanged;
        ApplySetting();
    }

    internal void Dispose()
    {
        enabled.SettingChanged -= OnSettingChanged;
        if (instance == this)
            instance = null;
        Restore();
    }

    private void OnSettingChanged(object sender, System.EventArgs args) => ApplySetting();

    private void ApplySetting()
    {
        if (!enabled.Value)
        {
            Restore();
            return;
        }

        foreach (var dsp in Object.FindObjectsByType<WebRtcAudioDsp>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            BypassProcessing(dsp);
    }

    private void Restore()
    {
        foreach (var dsp in changed)
        {
            if (dsp)
                dsp.Bypass = false;
        }
        changed.Clear();
    }

    private static void OnDspAwake(WebRtcAudioDsp __instance)
    {
        if (instance is { } current && current.enabled.Value)
        {
            current.changed.RemoveWhere(dsp => !dsp);
            current.BypassProcessing(__instance);
        }
    }

    private void BypassProcessing(WebRtcAudioDsp dsp)
    {
        if (!dsp.Bypass)
        {
            changed.Add(dsp);
            dsp.Bypass = true;
        }
    }
}
