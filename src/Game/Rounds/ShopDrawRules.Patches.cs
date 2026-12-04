using HarmonyLib;
using RoomTools.Features.Players;
using UnityEngine;

namespace RoomTools.Game;

internal sealed partial class ShopDrawRules
{
    [HarmonyPrefix]
    [HarmonyPatch(typeof(CosmeticShopMachine), "StateIdle")]
    // 抽奖机空闲且可交互时接管交互键，客机免费抽奖先向房主请求批准。
    private static bool TryCustomInteraction(CosmeticShopMachine __instance, ref float ___stateTimer, bool ___stateImpulse)
    {
        if (Active is not { } rules || ___stateImpulse)
            return true;

        ___stateTimer -= Time.deltaTime;
        var trigger = Trigger(__instance);
        if (___stateTimer > 0f || !trigger || !TriggerActive(trigger) || !rules.acceptsInput()
            || !SemiFunc.InputDown(InputKey.Interact) || !PlayerController.instance
            || PlayerRoster.GetLife(SemiFunc.PlayerGetLocal()) != PlayerLife.Alive)
            return false;

        ___stateTimer = 1f;
        if (RoomStateSync.IsGuest)
            rules.RequestFreeDraw(__instance);
        else
            rules.AwardDraw(rules.Quantity.Value, rules.Unlimited.Value);
        return false;
    }

    [HarmonyPrefix]
    [HarmonyPatch(typeof(CosmeticShopMachine), "InfoTextTriggerLogic")]
    private static bool KeepPromptVisible(CosmeticShopMachine __instance) =>
        Active == null || State(__instance) != CosmeticShopMachine.State.Idle;

    [HarmonyPrefix]
    [HarmonyPatch(typeof(InfoTextTrigger), "Update")]
    private static void ShowPrice(InfoTextTrigger __instance, ref string ___infoTextLocalized,
        ref bool ___localizedAssetFetched, ref bool ___inputDisplayReplaceTagsFetched,
        out (string Text, bool Localized)? __state)
    {
        __state = null;
        var machine = CosmeticShopMachine.instance;
        if (!TriggerActive(__instance) || !machine || Trigger(machine) != __instance
            || State(machine) != CosmeticShopMachine.State.Idle || Active is not { } rules)
            return;

        __state = (___infoTextLocalized, ___localizedAssetFetched);
        var text = rules.getText();
        string price = rules.UnlimitedForLocal ? text["shopDrawFree"]
            : rules.Payment.Value == Currency.TeamFunds ? text.Format("shopBalanceAmount", TeamFundsPrice)
            : text.Format("shopDrawTokenCost", 1);
        if (!rules.UnlimitedForLocal && rules.Payment.Value == Currency.Tokens && rules.Token.Value != TokenType.Latest)
            price = text.Format("shopDrawTypedPrice", price, TokenName(text, rules.Token.Value));
        int quantity = rules.CanConfigure ? rules.Quantity.Value : rules.SharedFreeQuantity;
        ___infoTextLocalized = text.Format("shopDrawPrompt", price, quantity);
        ___localizedAssetFetched = true;
        ___inputDisplayReplaceTagsFetched = false;
    }

    [HarmonyFinalizer]
    [HarmonyPatch(typeof(InfoTextTrigger), "Update")]
    private static void RestorePrompt(ref string ___infoTextLocalized, ref bool ___localizedAssetFetched,
        ref bool ___inputDisplayReplaceTagsFetched, (string Text, bool Localized)? __state)
    {
        if (__state is { } original)
            (___infoTextLocalized, ___localizedAssetFetched, ___inputDisplayReplaceTagsFetched) =
                (original.Text, original.Localized, false);
    }
}
