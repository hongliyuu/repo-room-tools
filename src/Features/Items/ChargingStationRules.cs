using BepInEx.Configuration;
using HarmonyLib;
using RoomTools.Features.Players;
using RoomTools.Game;
using UnityEngine;

namespace RoomTools.Features.Items;

internal sealed class ChargingStationRules
{
    internal const int MinimumHealingPerSecond = 1;
    internal const int MaximumHealingPerSecond = 100;
    private static ChargingStationRules? instance;
    private ChargingStation? healingStation;
    private double nextHealingAt;

    internal ConfigEntry<bool> FreeCharging { get; }
    internal ConfigEntry<bool> StationHealing { get; }
    internal ConfigEntry<int> HealingPerSecond { get; }
    internal bool Available => instance == this;
    internal bool CanConfigure => Available && (RoomControls.CurrentRoom == null || RoomControls.HostRoom != null
        || RoomAdmins.CanAdminRequest);
    private static ChargingStationRules? HostRules => GameManager.instance && SemiFunc.IsMasterClientOrSingleplayer() ? instance : null;

    internal ChargingStationRules(ConfigFile config)
    {
        FreeCharging = config.Bind("ChargingStation", "FreeCharging", false, "Recharge items without spending station charge.");
        StationHealing = config.Bind("ChargingStation", "HealPlayers", false, "Heal players in the charging area.");
        HealingPerSecond = config.Bind("ChargingStation", "HealingPerSecond", 10,
            new ConfigDescription("Health restored per second to each player in the charging area.",
                new AcceptableValueRange<int>(MinimumHealingPerSecond, MaximumHealingPerSecond)));
    }

    // 充电和回血共用原版充电区域检测，由房主执行。
    internal void Install(Harmony harmony)
    {
        harmony.PatchAll(typeof(Station));
        harmony.PatchAll(typeof(StationUpdate));
        instance = this;
    }

    internal void Uninstall() => instance = null;

    private void HealAtStation(ChargingStation station, Transform area)
    {
        if (station != ChargingStation.instance)
            return;

        var healArea = area && area.gameObject ? area : station.transform;
        if (!StationHealing.Value || !healArea || (!RoundControls.CanEdit && !SemiFunc.RunIsShop()))
        {
            healingStation = null;
            return;
        }

        double now = Time.timeAsDouble;
        if (healingStation != station)
        {
            healingStation = station;
            nextHealingAt = now + 1d;
        }
        if (now < nextHealingAt)
            return;
        nextHealingAt = now + 1d;

        Vector3 size = healArea == station.transform
            ? new Vector3(2.4f, 2.4f, 2.4f) : healArea.lossyScale;
        var bounds = new Bounds(Vector3.zero, new Vector3(Mathf.Abs(size.x), Mathf.Abs(size.y), Mathf.Abs(size.z)));
        Quaternion inverse = Quaternion.Inverse(healArea.rotation);
        Vector3 up = inverse * Vector3.up;
        int rate = HealingPerSecond.Value;
        foreach (var player in SemiFunc.PlayerGetAll())
        {
            if (!player)
                continue;

            // Test the player's body above their feet against the raised charging volume.
            Vector3 feet = inverse * (player.transform.position - healArea.position);
            bool inArea = bounds.Contains(feet)
                || (bounds.IntersectRay(new Ray(feet, up), out float height) && height <= 1.2f);
            if (!inArea || PlayerRoster.GetLife(player) != PlayerLife.Alive
                || PlayerRoster.TryReadHealth(player) is not { } health || health.Current <= 0 || health.Current >= health.Max)
                continue;

            player.playerHealth.HealOther(Mathf.Min(rate, health.Max - health.Current), true);
        }
    }

    [HarmonyPatch(typeof(ChargingStation), "Update")]
    private static class StationUpdate
    {
        private static void Postfix(ChargingStation __instance, Transform ___chargeArea) =>
            HostRules?.HealAtStation(__instance, ___chargeArea);
    }

    [HarmonyPatch(typeof(ChargingStation), "ChargeAreaCheck")]
    private static class Station
    {
        private static void Prefix(ref float ___chargeFloat, ref float ___batteryChargeCost,
            out (float Charge, float Cost)? __state)
        {
            __state = null;
            if (HostRules?.FreeCharging.Value != true)
                return;

            __state = (___chargeFloat, ___batteryChargeCost);
            // ChargeItems uses the reserve as its lower bound before computing the charge.
            ___chargeFloat = Mathf.Max(___chargeFloat, 0.0001f);
            ___batteryChargeCost = 0f;
        }

        private static void Finalizer(ref float ___chargeFloat, ref float ___batteryChargeCost,
            (float Charge, float Cost)? __state)
        {
            if (__state is { } original)
                (___chargeFloat, ___batteryChargeCost) = original;
        }
    }
}
