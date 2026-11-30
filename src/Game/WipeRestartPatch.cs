using System;
using HarmonyLib;

namespace RoomTools.Game;

[HarmonyPatch(typeof(RunManager), nameof(RunManager.ChangeLevel))]
internal static class WipeRestartPatch
{
    internal static Func<bool>? PollAutomaticRevival;
    internal static Action<RunManager>? RestoreCheckpoint;
    internal static bool RestartingAfterWipe { get; private set; }

    private static bool Prefix(RunManager __instance, bool _completedLevel, ref bool _levelFailed,
        RunManager.ChangeLevelType _changeLevelType, out bool __state)
    {
        __state = false;
        if (_completedLevel || !_levelFailed || _changeLevelType != RunManager.ChangeLevelType.Normal
            || !RoundControls.CanReviveInLevel)
            return true;

        if (PollAutomaticRevival?.Invoke() == true)
            return false;

        RestoreCheckpoint?.Invoke(__instance);
        // Normal without the failure flag reloads the current map through the native scene handoff.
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
