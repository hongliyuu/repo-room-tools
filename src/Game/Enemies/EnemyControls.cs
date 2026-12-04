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
    private static readonly FieldInfo? CurrentHealth = AccessTools.Field(typeof(EnemyHealth), "healthCurrent");
    private static readonly FieldInfo? Dying = AccessTools.Field(typeof(EnemyHealth), "deadImpulse");
    private static readonly FieldInfo? Dead = AccessTools.Field(typeof(EnemyHealth), "dead");
    private static readonly MethodInfo? Death = AccessTools.DeclaredMethod(typeof(EnemyHealth), "Death", new[] { typeof(Vector3) });
    private static readonly ConditionalWeakTable<EnemyHealth, object> Protected = new();
    private static readonly ConditionalWeakTable<EnemyParent, object> MenuKills = new();
    private static readonly FieldInfo? Body = AccessTools.Field(typeof(EnemyParent), "Enemy");
    private static readonly AccessTools.FieldRef<EnemyParent, bool> SpawnedState =
        AccessTools.FieldRefAccess<EnemyParent, bool>("Spawned");
    private static readonly FieldInfo? StunState = AccessTools.Field(typeof(Enemy), "StateStunned");
    private static readonly FieldInfo? Navigation = AccessTools.Field(typeof(Enemy), "NavMeshAgent");
    private static readonly FieldInfo? NavigationStopTimer = AccessTools.Field(typeof(EnemyNavMeshAgent), "StopTimer");
    private static readonly Dictionary<Enemy, (EnemyParent Parent, EnemyHealth? Health)> Frozen = new();
    private const float FreezeDuration = 1.25f;
    private static float nextFreezeRefresh;
    private static bool freezeAvailable;

    internal static ConfigEntry<int>? SpawnMultiplier { get; set; }
    internal static bool ProtectionAvailable { get; private set; }
    internal static bool KillAvailable => CurrentHealth != null && Dying != null && Dead != null && Death != null;
    internal static bool CanConfigure => (GameManager.instance && SemiFunc.IsMasterClientOrSingleplayer()
        && (!GameManager.Multiplayer() || PhotonNetwork.InRoom)) || RoomAdmins.CanAdminRequest;
    internal static bool CanKillInLevel => CanConfigure && RoundControls.CanGoToShop;

    internal static void InstallFreeze(Harmony harmony)
    {
        harmony.PatchAll(typeof(FrozenDamage));
        harmony.PatchAll(typeof(ForgetOnDespawn));
        freezeAvailable = Body != null && StunState != null && Navigation != null && NavigationStopTimer != null;
    }

    internal static bool CanFreeze(EnemyParent? parent, Enemy? enemy, EnemyHealth? health)
        => freezeAvailable && parent && parent.isActiveAndEnabled && EnemyHealthSync.IsSpawned(parent)
            && enemy && enemy.isActiveAndEnabled && !IsDyingOrDead(health)
            && (!GameManager.Multiplayer() || enemy.photonView && enemy.photonView.ViewID > 0);

    internal static bool IsFrozen(Enemy? enemy) => enemy && Frozen.ContainsKey(enemy);

    internal static bool SetFrozen(EnemyParent? parent, Enemy? enemy, EnemyHealth? health, bool enabled)
    {
        if (!CanKillInLevel || !CanFreeze(parent, enemy, health))
            return false;
        if (!enabled)
            return Frozen.Remove(enemy!);
        HoldFrozen(parent!, enemy!);
        Frozen[enemy!] = (parent!, health);
        return true;
    }

    // 定时维持仍可冻结的怪物，清除死亡、失效或离开当前关卡的记录。
    internal static void RefreshFreezes(float now)
    {
        if (Frozen.Count == 0)
            return;
        if (!CanKillInLevel)
        {
            ResetFreezes();
            return;
        }
        if (now < nextFreezeRefresh)
            return;
        nextFreezeRefresh = now + 0.75f;
        foreach (var entry in Frozen.ToArray())
        {
            var (parent, health) = entry.Value;
            if (CanFreeze(parent, entry.Key, health))
                HoldFrozen(parent, entry.Key);
            else
                Frozen.Remove(entry.Key);
        }
    }

    internal static void ResetFreezes()
    {
        Frozen.Clear();
        nextFreezeRefresh = 0f;
    }

    internal static void UninstallFreeze()
    {
        freezeAvailable = false;
        ResetFreezes();
    }

    private static void HoldFrozen(EnemyParent parent, Enemy enemy)
    {
        // Use expiring game timers so a reload or host change cannot leave an enemy frozen.
        if (enemy.FreezeTimer < FreezeDuration)
            enemy.Freeze(FreezeDuration);
        if (StunState!.GetValue(enemy) is EnemyStateStunned stunned && stunned)
            stunned.Set(FreezeDuration);
        if (Navigation!.GetValue(enemy) is EnemyNavMeshAgent navigation && navigation
            && NavigationStopTimer!.GetValue(navigation) is float stop && stop < FreezeDuration)
            navigation.Stop(FreezeDuration);
        parent.SpawnedTimerPause(FreezeDuration);
    }

    [HarmonyPatch(typeof(HurtCollider), "CanHit")]
    private static class FrozenDamage
    {
        private static bool Prefix(HurtCollider __instance) => !IsFrozen(__instance.enemyHost);
    }

    [HarmonyPatch(typeof(EnemyParent), nameof(EnemyParent.Despawn))]
    private static class ForgetOnDespawn
    {
        private static void Prefix(EnemyParent __instance)
        {
            if (Frozen.Count > 0 && Body?.GetValue(__instance) is Enemy enemy && enemy)
                Frozen.Remove(enemy);
        }
    }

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

    internal static void PreventRespawnAfterMenuKill(EnemyParent target)
    {
        MenuKills.GetOrCreateValue(target);
        // 清掉已排队的重生时间，并阻止 Spawn/SpawnRPC 再次激活这个母体。
        SpawnedState(target) = false;
        target.DespawnedTimer = float.MaxValue;
    }

    internal static void ResetMenuKills() => MenuKills.Clear();

    [HarmonyPatch(typeof(EnemyParent), "Spawn")]
    internal static class MenuKillRespawn
    {
        private static bool Prefix(EnemyParent __instance) => !MenuKills.TryGetValue(__instance, out _);
    }

    [HarmonyPatch(typeof(EnemyParent), "SpawnRPC")]
    internal static class MenuKillRespawnRpc
    {
        private static bool Prefix(EnemyParent __instance) => !MenuKills.TryGetValue(__instance, out _);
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
