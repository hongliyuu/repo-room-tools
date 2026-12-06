using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace RoomTools.Game;

internal readonly struct HaulProgress
{
    internal HaulProgress(int collected, int total, int lost)
    {
        Collected = collected;
        Total = total;
        Lost = lost;
    }

    internal int Collected { get; }
    internal int Total { get; }
    internal int Lost { get; }
}

// 本关货值账本：卡车安全 + 已提取算已收集，损毁/掉价单独累计，总额保持本关生成总值。
internal static class RunHaul
{
    private const int OnMap = 0;
    private const int Truck = 1;
    private const int Pending = 2;

    private sealed class Entry
    {
        internal int Value;
        internal int State;
    }

    private static readonly AccessTools.FieldRef<RoundDirector, int> MaxField =
        AccessTools.FieldRefAccess<RoundDirector, int>("haulGoalMax");

    private static readonly AccessTools.FieldRef<RoundDirector, int> GoalField =
        AccessTools.FieldRefAccess<RoundDirector, int>("haulGoal");

    private static readonly AccessTools.FieldRef<ValuableObject, float> ValueField =
        AccessTools.FieldRefAccess<ValuableObject, float>("dollarValueCurrent");

    private static readonly AccessTools.FieldRef<ValuableObject, RoomVolumeCheck> VolumeField =
        AccessTools.FieldRefAccess<ValuableObject, RoomVolumeCheck>("roomVolumeCheck");

    private static readonly Dictionary<int, Entry> entries = new();
    private static string? levelKey;
    private static int totalMax;
    private static int collectedMax;
    private static int extracted;
    private static int lost;
    private static int lastCargoValue;

    internal static HaulProgress Read()
    {
        var round = RoundDirector.instance;
        if (!round)
            return default;

        var scene = SceneManager.GetActiveScene();
        string key = $"{scene.handle}:{scene.name}:{GoalField(round)}";
        if (key != levelKey)
        {
            levelKey = key;
            entries.Clear();
            totalMax = 0;
            collectedMax = 0;
            extracted = 0;
            lost = 0;
            lastCargoValue = 0;
        }

        var seen = new HashSet<int>();
        var safe = new HashSet<int>();
        int safeValue = 0;
        foreach (var valuable in Object.FindObjectsByType<ValuableObject>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (!valuable)
                continue;
            int id = valuable.GetInstanceID();
            seen.Add(id);
            int value = (int)ValueField(valuable);
            if (!entries.TryGetValue(id, out var entry))
                entries[id] = entry = new Entry { Value = value };
            else if (value < entry.Value)
                lost += entry.Value - value;
            entry.Value = value;

            var check = VolumeField(valuable);
            entry.State = check?.CurrentRooms.Any(room => room && room.Truck) == true ? Truck
                : check?.CurrentRooms.Any(room => room && room.Extraction) == true ? Pending
                : OnMap;
            if (entry.State == Truck && safe.Add(id))
                safeValue += value;
        }

        // 推车里的贵重物也算安全；和卡车内的对象按实例去重。
        foreach (var item in SceneItems.ReadCartContents())
        {
            if (!item || !item.TryGetComponent<ValuableObject>(out var valuable))
                continue;
            int id = valuable.GetInstanceID();
            if (safe.Add(id))
                safeValue += (int)ValueField(valuable);
        }

        // 载货车/货舱会把贵重物吸成货舱价值；这部分不再以 ValuableObject 存在。
        int cargoValue = 0;
        foreach (var box in Object.FindObjectsByType<ItemValuableBox>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            if (box && !box.InExtractionPoint)
                cargoValue += (int)box.CurrentValue;
        int cargoGain = Mathf.Max(0, cargoValue - lastCargoValue);
        lastCargoValue = cargoValue;

        foreach (int id in entries.Keys.Where(id => !seen.Contains(id)).ToArray())
        {
            var entry = entries[id];
            // 提取点里的对象消失视为已提取；被货舱吸收的算安全；其他消失才算损毁。
            if (entry.State == Pending)
                extracted += entry.Value;
            else if (cargoGain >= entry.Value)
                cargoGain -= entry.Value;
            else
                lost += entry.Value;
            entries.Remove(id);
        }

        int alive = entries.Values.Sum(entry => entry.Value);
        int total = MaxField(round);
        if (total <= 0)
            total = alive + extracted + lost + cargoValue;
        totalMax = Mathf.Max(totalMax, total);
        // 已收集取本关最高值，推车扫描短暂漏检或物品移位时进度不会往下掉。
        int collected = Mathf.Max(collectedMax, extracted + safeValue + cargoValue);
        collectedMax = collected;
        // 损毁从可完成总额里扣掉，剩余全部收齐时进度能到 100%。
        return new HaulProgress(collected, Mathf.Max(0, totalMax - lost), lost);
    }
}
