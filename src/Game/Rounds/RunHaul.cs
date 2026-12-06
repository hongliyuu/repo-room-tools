using HarmonyLib;
using UnityEngine;

namespace RoomTools.Game;

// 读取本关已收集价值和全图贵重物总价值。currentHaul 由原版同步；全图总值在客机本地汇总。
internal static class RunHaul
{
    private static readonly AccessTools.FieldRef<RoundDirector, int> CollectedField =
        AccessTools.FieldRefAccess<RoundDirector, int>("currentHaul");

    private static readonly AccessTools.FieldRef<RoundDirector, int> MaxField =
        AccessTools.FieldRefAccess<RoundDirector, int>("haulGoalMax");

    private static readonly AccessTools.FieldRef<ValuableObject, float> ValueField =
        AccessTools.FieldRefAccess<ValuableObject, float>("dollarValueCurrent");

    internal static int Collected => RoundDirector.instance ? CollectedField(RoundDirector.instance) : 0;

    internal static int FullMapValue()
    {
        if (RoundDirector.instance is { } round && MaxField(round) > 0)
            return MaxField(round);
        int total = 0;
        foreach (var valuable in Object.FindObjectsByType<ValuableObject>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            if (valuable)
                total += (int)ValueField(valuable);
        return total;
    }
}

