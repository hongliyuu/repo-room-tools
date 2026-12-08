using System.Collections.Generic;
using HarmonyLib;

namespace RoomTools.Game;

// 原版按 Item.maxAmount 截断重建数量，枪械等 maxAmount=1，模组刷出的多份同款买下后只会留一份。
[HarmonyPatch(typeof(ItemManager), "GetPurchasedItems")]
internal static class PurchasedItemCarry
{
    private static void Postfix(ItemManager __instance)
    {
        var stats = StatsManager.instance;
        if (!stats || stats.itemDictionary == null)
            return;

        var carried = new Dictionary<string, int>();
        foreach (var item in __instance.purchasedItems)
            carried[item.name] = carried.GetValueOrDefault(item.name) + 1;

        foreach (var (name, bought) in stats.itemsPurchased)
        {
            if (!stats.itemDictionary.TryGetValue(name, out var item) || item.disabled)
                continue;
            // 沿用原版的类型过滤：水晶只在大厅、推车只在基地。
            if (item.itemType == SemiFunc.itemType.power_crystal && !SemiFunc.RunIsLobby())
                continue;
            if (item.itemType == SemiFunc.itemType.cart && SemiFunc.RunIsLobby())
                continue;
            int missing = bought - carried.GetValueOrDefault(name);
            for (int index = 0; index < missing; index++)
                __instance.purchasedItems.Add(item);
        }
    }
}
