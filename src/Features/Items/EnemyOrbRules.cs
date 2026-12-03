using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using RoomTools.Game;
using Photon.Pun;
using UnityEngine;

namespace RoomTools.Features.Items;

internal sealed class EnemyOrbRules
{
    private const string MergePlugin = "REPOJP.EnemyOrbMerge";
    private const string DropCapPlugin = "RavenMother.OrbCap";
    private static readonly FieldInfo? CurrentValue = AccessTools.Field(typeof(ValuableObject), "dollarValueCurrent");
    private static readonly FieldInfo? Committed = AccessTools.Field(typeof(ValuableObject), "committedToExtraction");
    private static EnemyOrbRules? instance;

    internal ConfigEntry<bool> Merge { get; }
    internal ConfigEntry<bool> RemoveDropCap { get; }
    private bool mergeInstalled;
    private bool dropCapInstalled;

    internal EnemyOrbRules(ConfigFile config)
    {
        Merge = config.Bind("Items", "MergeEnemyOrbs", false, "Merge touching enemy drop orbs.");
        RemoveDropCap = config.Bind("Items", "RemoveEnemyOrbDropCap", false, "Remove each enemy's orb drop limit.");
    }

    // 合并与解除掉落上限使用不同补丁，安装结果分别用于对应开关。
    internal void Install(Harmony harmony, ManualLogSource logger)
    {
        mergeInstalled = CurrentValue?.FieldType == typeof(float) && Committed?.FieldType == typeof(bool)
            && TryInstall(typeof(OrbCollision));
        dropCapInstalled = TryInstall(typeof(OrbDropCap));
        instance = this;

        bool TryInstall(Type patch)
        {
            try
            {
                harmony.PatchAll(patch);
                return true;
            }
            catch (Exception error)
            {
                logger.LogWarning($"Could not install {patch.Name}: {error}");
                return false;
            }
        }
    }

    internal void Uninstall()
    {
        if (instance == this)
            instance = null;
    }

    internal string? BlockReason(ConfigEntry<bool> setting)
    {
        if (RoomControls.CurrentRoom != null && RoomControls.HostRoom == null)
            return "midRunHostOnly";
        if (setting == Merge)
            return Chainloader.PluginInfos.ContainsKey(MergePlugin) ? "orbMergeExternal"
                : mergeInstalled ? null : "orbRuleUnavailable";
        return Chainloader.PluginInfos.ContainsKey(DropCapPlugin) ? "orbDropCapExternal"
            : dropCapInstalled ? null : "orbRuleUnavailable";
    }

    [HarmonyPatch(typeof(EnemyParent), nameof(EnemyParent.Despawn))]
    private static class OrbDropCap
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> source)
        {
            var instructions = new List<CodeInstruction>(source);
            var cap = AccessTools.Field(typeof(EnemyHealth), nameof(EnemyHealth.spawnValuableMax));
            int readCap = instructions.FindIndex(instruction => instruction.LoadsField(cap));
            if (readCap < 0 || instructions.FindLastIndex(instruction => instruction.LoadsField(cap)) != readCap)
                throw new InvalidOperationException("Expected one enemy orb drop limit in Despawn.");

            // Override the comparison only so disabling the setting immediately restores the original cap.
            instructions.Insert(readCap + 1, CodeInstruction.Call(typeof(OrbDropCap), nameof(EffectiveCap)));
            return instructions;
        }

        private static int EffectiveCap(int original) => instance is { dropCapInstalled: true } rules
            && rules.RemoveDropCap.Value && !Chainloader.PluginInfos.ContainsKey(DropCapPlugin)
            ? int.MaxValue : original;
    }

    [HarmonyPatch(typeof(PhysGrabObjectImpactDetector), "OnCollisionStay")]
    private static class OrbCollision
    {
        private const string ImpactEffectRpc = "ImpactEffectRPC";
        private static readonly bool HasImpactEffectRpc = AccessTools.DeclaredMethod(typeof(PhysGrabObjectImpactDetector),
            ImpactEffectRpc, new[] { typeof(Vector3), typeof(PhotonMessageInfo) })?.IsDefined(typeof(PunRPC), false) == true;

        private static bool Prefix(PhysGrabObjectImpactDetector __instance, Collision __0,
            PhysGrabObject ___physGrabObject, ValuableObject ___valuableObject)
        {
            if (instance is not { mergeInstalled: true } rules || !rules.Merge.Value
                || !GameManager.instance || !SemiFunc.IsMasterClientOrSingleplayer()
                || Chainloader.PluginInfos.ContainsKey(MergePlugin)
                || !___valuableObject || !___physGrabObject || !__instance.TryGetComponent<EnemyValuable>(out _))
                return true;

            var collider = __0.collider;
            if (!collider)
                return true;
            var other = collider.GetComponentInParent<PhysGrabObject>();
            if (!other || other == ___physGrabObject || !other.TryGetComponent<EnemyValuable>(out _)
                || !other.TryGetComponent<ValuableObject>(out var otherValuable))
                return true;

            if (___physGrabObject.dead || other.dead)
                return false;

            return !TryMerge(___physGrabObject, ___valuableObject, other, otherValuable, __0);
        }

        private static bool TryMerge(PhysGrabObject first, ValuableObject firstValuable,
            PhysGrabObject second, ValuableObject secondValuable, Collision contact)
        {
            if (!first.isActiveAndEnabled || !second.isActiveAndEnabled
                || Committed?.GetValue(firstValuable) is not false || Committed?.GetValue(secondValuable) is not false
                || CurrentValue?.GetValue(firstValuable) is not float firstValue || !(firstValue > 0f)
                || CurrentValue?.GetValue(secondValuable) is not float secondValue || !(secondValue > 0f))
                return false;

            bool firstHeld = SceneItems.IsHeld(first);
            bool secondHeld = SceneItems.IsHeld(second);
            // 一只手拿着珠子也要参与合并：单手持有时保留手持珠子；两边都手持时保留货值更高的一颗。
            bool preferSecond = firstHeld != secondHeld ? secondHeld : secondValue > firstValue;
            if (preferSecond)
            {
                (first, second) = (second, first);
                firstValuable = secondValuable;
            }

            float total = firstValue + secondValue;
            if (float.IsInfinity(total))
                return false;

            bool online = GameManager.Multiplayer();
            PhotonView? survivor = null;
            PhotonView? removed = null;
            if (online)
            {
                if (!first.TryGetComponent(out survivor) || survivor == null || survivor.ViewID == 0
                    || !second.TryGetComponent(out removed) || removed == null || !removed.IsRoomView || !removed.IsMine
                    || removed.InstantiationId == 0 || !PhotonNetwork.InRoom)
                    return false;

                survivor.RPC(nameof(ValuableObject.DollarValueSetRPC), RpcTarget.AllBuffered, total);
            }
            else
            {
                firstValuable.DollarValueSetRPC(total, default);
            }

            var impactPoint = contact.contactCount > 0 ? contact.GetContact(0).point
                : (first.transform.position + second.transform.position) * 0.5f;
            second.dead = true;
            if (RoundDirector.instance)
                RoundDirector.instance.dollarHaulList.Remove(second.gameObject);
            if (online)
                PhotonNetwork.Destroy(removed);
            else
                UnityEngine.Object.Destroy(second.gameObject);

            if (AssetManager.instance)
            {
                if (!online)
                    AssetManager.instance.PhysImpactEffect(impactPoint);
                else if (HasImpactEffectRpc)
                    survivor!.RPC(ImpactEffectRpc, RpcTarget.All, impactPoint);
            }
            return true;
        }
    }
}
