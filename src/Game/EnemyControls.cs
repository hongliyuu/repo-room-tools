using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using HarmonyLib;
using Photon.Pun;
using UnityEngine;

namespace RoomTools.Game;

internal static class EnemyControls
{
    internal const int MaximumMultiplier = 5;
    private const float MinimumMenuRespawnSeconds = 15f;
    private static readonly FieldInfo? CurrentHealth = AccessTools.Field(typeof(EnemyHealth), "healthCurrent");
    private static readonly FieldInfo? Dying = AccessTools.Field(typeof(EnemyHealth), "deadImpulse");
    private static readonly FieldInfo? Dead = AccessTools.Field(typeof(EnemyHealth), "dead");
    private static readonly MethodInfo? Death = AccessTools.DeclaredMethod(typeof(EnemyHealth), "Death", new[] { typeof(Vector3) });
    private static readonly ConditionalWeakTable<EnemyHealth, object> Protected = new();
    private static readonly ConditionalWeakTable<EnemyParent, RespawnDelay> MenuKills = new();

    private sealed class RespawnDelay
    {
        internal float Until;
    }

    internal static ConfigEntry<int>? SpawnMultiplier { get; set; }
    internal static bool ProtectionAvailable { get; private set; }
    internal static bool KillAvailable => CurrentHealth != null && Dying != null && Dead != null && Death != null;
    internal static bool CanConfigure => GameManager.instance && SemiFunc.IsMasterClientOrSingleplayer()
        && (!GameManager.Multiplayer() || PhotonNetwork.InRoom);
    internal static bool CanKillInLevel => CanConfigure && RoundControls.CanGoToShop;

    internal static bool IsDyingOrDead(EnemyHealth? health) => health
        && (Dying?.GetValue(health) is true || Dead?.GetValue(health) is true);

    private static bool IsLive(EnemyHealth? health) => health && health.isActiveAndEnabled
        && !IsDyingOrDead(health) && CurrentHealth?.GetValue(health) is int current && current > 0
        && (!GameManager.Multiplayer() || health.TryGetComponent<PhotonView>(out var view) && view.ViewID > 0);

    internal static bool CanKill(EnemyHealth? health) => KillAvailable && IsLive(health) && !IsProtected(health);

    internal static bool CanProtect(EnemyHealth? health) => ProtectionAvailable && IsLive(health);

    internal static bool IsProtected(EnemyHealth? health) => health && Protected.TryGetValue(health, out _);

    internal static bool SetProtected(EnemyHealth? health, bool enabled)
    {
        if (!CanKillInLevel || !CanProtect(health))
            return false;
        if (enabled)
            Protected.GetOrCreateValue(health!);
        else
            Protected.Remove(health!);
        return true;
    }

    internal static void InstallProtection(Harmony harmony)
    {
        harmony.PatchAll(typeof(Damage));
        ProtectionAvailable = true;
    }

    internal static void ResetProtection() => Protected.Clear();

    internal static void DelayRespawnAfterMenuKill(EnemyParent target) =>
        MenuKills.GetOrCreateValue(target).Until = Time.time + MinimumMenuRespawnSeconds;

    internal static void ResetRespawnDelays() => MenuKills.Clear();

    [HarmonyPatch(typeof(EnemyParent), "Spawn")]
    internal static class MenuRespawnDelay
    {
        private static bool Prefix(EnemyParent __instance)
        {
            if (!MenuKills.TryGetValue(__instance, out var delay))
                return true;
            if (Time.time < delay.Until)
                return false;
            MenuKills.Remove(__instance);
            return true;
        }
    }

    internal static void UninstallProtection()
    {
        ProtectionAvailable = false;
        ResetProtection();
    }

    [HarmonyPatch(typeof(EnemyHealth), nameof(EnemyHealth.Hurt))]
    private static class Damage
    {
        private static bool Prefix(EnemyHealth __instance) => !IsProtected(__instance);
    }

    internal static bool TryKill(EnemyHealth? health)
    {
        if (!CanConfigure || !CanKill(health))
            return false;

        var target = health!;
        int previous = (int)CurrentHealth!.GetValue(target);
        CurrentHealth.SetValue(target, 0);
        try
        {
            Death!.Invoke(target, new object[] { Vector3.up });
            return true;
        }
        catch
        {
            if (target && !IsDyingOrDead(target))
                CurrentHealth.SetValue(target, previous);
            throw;
        }
    }

    [HarmonyPatch(typeof(EnemyDirector), "AmountSetup")]
    internal static class SpawnCounts
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> source)
        {
            var instructions = source.ToList();
            var counts = new[] { "amountCurve1Value", "amountCurve2Value", "amountCurve3Value" }
                .Select(name => AccessTools.DeclaredField(typeof(EnemyDirector), name)).ToArray();
            if (counts.Any(field => field == null || instructions.Count(instruction => instruction.StoresField(field)) != 2))
                throw new InvalidOperationException("Could not locate both assignments for each enemy difficulty count.");

            // Scale the tier counts before the director picks enemies and computes its total.
            foreach (var instruction in instructions)
            {
                if (counts.Any(instruction.StoresField))
                    yield return CodeInstruction.Call(typeof(SpawnCounts), nameof(Scale)).MoveLabelsFrom(instruction);
                yield return instruction;
            }
        }

        private static int Scale(int count) => CanConfigure && SpawnMultiplier is { Value: > 1 } multiplier
            ? count * multiplier.Value : count;
    }
}
