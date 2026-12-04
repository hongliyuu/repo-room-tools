using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace RoomTools.Game;

internal sealed partial class ManualExtraction
{
    [HarmonyPatch(typeof(ExtractionPoint), "HaulChecker")]
    private static class HaulCheck
    {
        private static void Prefix(ExtractionPoint __instance, ref float ___successDelay, out PlayerAvatar? __state)
        {
            __state = null;
            if (instance is not { } manual || !manual.Enabled.Value || !manual.button || manual.button.dead
                || manual.point != __instance || !RoundControls.CanPressExtraction(__instance))
                return;

            // Keep the game's quota and event checks in charge of starting the countdown.
            __state = manual.confirmRequestedBy;
            ___successDelay = __state ? 0f : 1.5f;
            manual.confirmRequestedBy = null;
        }

        private static void Postfix(ExtractionPoint __instance, ExtractionPoint.State ___stateSetTo,
            ExtractionPoint.State ___currentState, PlayerAvatar? __state)
        {
            if (__state)
                instance?.RecordPress("manualExtraction", __instance, __state,
                    ___stateSetTo == ExtractionPoint.State.Success || ___currentState == ExtractionPoint.State.Success);
        }
    }

    [HarmonyPatch(typeof(ExtractionPoint), "StateExtracting")]
    private static class FinishPendingCancellation
    {
        private static bool Prefix(ExtractionPoint __instance, ExtractionPoint.State ___currentState,
            ExtractionPoint.State ___stateSetTo, bool ___tubeHit)
        {
            // The game applies the queued state after updating the current animation.
            if (___currentState != ExtractionPoint.State.Extracting || ___stateSetTo != ExtractionPoint.State.Cancel || ___tubeHit)
                return true;

            if (__instance.hurtColliders)
                __instance.hurtColliders.SetActive(false);
            return false;
        }
    }

    [HarmonyPatch(typeof(CosmeticWorldObject), "HealthLogic")]
    private static class ButtonProgress
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> source)
        {
            var instructions = source.ToList();
            var healthMax = AccessTools.Field(typeof(NotValuableObject), nameof(NotValuableObject.healthMax));
            int index = instructions.FindIndex(instruction => instruction.LoadsField(healthMax));
            if (index < 0 || index + 3 >= instructions.Count
                || instructions[index + 1].opcode != OpCodes.Conv_R4 || instructions[index + 2].opcode != OpCodes.Div
                || instructions[index + 3].opcode != OpCodes.Stloc_0)
                throw new InvalidOperationException("Could not locate the cosmetic box display ratio.");

            // The original code animates the meter and sends changes to vanilla clients.
            instructions.Insert(index + 3, new CodeInstruction(OpCodes.Ldarg_0));
            instructions.Insert(index + 4, CodeInstruction.Call(typeof(ButtonProgress), nameof(DisplayRatio)));
            return instructions;
        }

        private static float DisplayRatio(float health, CosmeticWorldObject target) =>
            instance is { } manual && manual.box == target && manual.point is { } extraction && extraction
                ? RoundControls.DeliveryProgress(extraction) : health;
    }

    [HarmonyPatch(typeof(CosmeticWorldObject), nameof(CosmeticWorldObject.Extract))]
    private static class ButtonExtraction
    {
        private static bool Prefix(CosmeticWorldObject __instance) => !IsButton(__instance);
    }

    [HarmonyPatch(typeof(HurtCollider), "CanHit")]
    private static class ButtonCrushProtection
    {
        // A crushing collider can destroy an object directly, bypassing impact protection.
        private static bool Prefix(GameObject hitObject, HurtCollider.HitType hitType) =>
            hitType != HurtCollider.HitType.PhysObject || instance is not { } manual
            || !manual.button || hitObject != manual.button.gameObject;
    }
}
