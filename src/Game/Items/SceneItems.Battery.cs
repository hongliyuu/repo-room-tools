using System;
using HarmonyLib;
using Photon.Pun;

namespace RoomTools.Game;

internal static partial class SceneItems
{
    internal static string? RechargeBlockReason(PhysGrabObject? obj, out ItemBattery? battery)
    {
        battery = null;
        if (!CanRead || (!RoundControls.CanEdit && RoomAdmins.Instance?.CanRequest != true))
            return "sceneItemMoveUnavailable";
        if (obj == null || obj.dead || !obj.isActiveAndEnabled)
            return "sceneItemGone";
        if (!obj.TryGetComponent<ItemBattery>(out battery)
            || !obj.TryGetComponent<ItemAttributes>(out var attributes))
            return "sceneItemBatteryUnavailable";
        if (SemiFunc.RunIsShop() && ForSale?.GetValue(attributes) is not false)
            return "sceneItemForSale";
        if (GameManager.Multiplayer() && (!obj.TryGetComponent<PhotonView>(out var view) || view.ViewID == 0))
            return "sceneItemMoveUnavailable";
        return battery.batteryLife >= 100f ? "sceneItemRecharged" : null;
    }

    internal static string? TryRecharge(PhysGrabObject obj)
    {
        if (RechargeBlockReason(obj, out var battery) is { } reason)
            return reason;
        RefillBattery(battery!);
        return null;
    }

    // 手动充电和无限电量共用原版同步入口。
    internal static void RefillBattery(ItemBattery battery)
    {
        battery.batteryLife = 100f;
        BatterySync.SetFull(battery, battery.batteryBars, false, false);
    }

    private static class BatterySync
    {
        internal static readonly Action<ItemBattery, int, bool, bool> SetFull =
            AccessTools.MethodDelegate<Action<ItemBattery, int, bool, bool>>(
                AccessTools.DeclaredMethod(typeof(ItemBattery), "BatteryFullPercentChange"));
    }
}
