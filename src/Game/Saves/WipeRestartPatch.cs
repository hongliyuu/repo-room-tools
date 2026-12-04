using System;
using BepInEx.Configuration;
using HarmonyLib;

namespace RoomTools.Game;

[HarmonyPatch(typeof(RunManager), nameof(RunManager.ChangeLevel))]
internal static class WipeRestartPatch
{
    internal static Func<bool>? PollAutomaticRevival;
    internal static Action<RunManager>? RestoreCheckpoint;
    internal static ConfigEntry<bool>? RestartAfterWipe;
    internal static bool Available => RestartAfterWipe != null;
    internal static bool RestartingAfterWipe { get; private set; }

    // 团灭时先等仍有机会触发的自动复活，否则尝试读档并让原版重开本关。
    private static bool Prefix(RunManager __instance, bool _completedLevel, ref bool _levelFailed,
        RunManager.ChangeLevelType _changeLevelType, out bool __state)
    {
        __state = false;
        if (_completedLevel || !_levelFailed || _changeLevelType != RunManager.ChangeLevelType.Normal
            || !RoundControls.CanReviveInLevel)
            return true;

        if (PollAutomaticRevival?.Invoke() == true)
            return false;

        if (RestartAfterWipe?.Value != true)
            return true;

        RestoreCheckpoint?.Invoke(__instance);
        // 清掉失败标记，让原版通过正常切场景流程重新载入当前地图。
        _levelFailed = false;
        __state = RestartingAfterWipe = true;
        return true;
    }

    private static void Finalizer(bool __state)
    {
        if (__state)
            RestartingAfterWipe = false;
    }
}
