using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using BepInEx.Configuration;
using ExitGames.Client.Photon;
using HarmonyLib;
using Photon.Pun;
using Photon.Realtime;
using RoomTools.Features.Players;
using RoomTools.Localization;
using UnityEngine;

namespace RoomTools.Game;

[HarmonyPatch]
internal sealed class ShopDrawRules
{
    internal enum Currency { Tokens, TeamFunds }
    internal enum TokenType
    {
        Latest = -1,
        Common = (int)SemiFunc.Rarity.Common,
        Uncommon = (int)SemiFunc.Rarity.Uncommon,
        Rare = (int)SemiFunc.Rarity.Rare,
        UltraRare = (int)SemiFunc.Rarity.UltraRare
    }

    internal const int MaximumCost = 100;
    private const string PendingKey = "hongliyuu.roomtools.shopDraw.2";
    private const string Protocol = "hongliyuu.roomtools.shopDraw.1";
    private const byte EventCode = 175;
    private const byte Policy = 1;
    private const byte Request = 2;
    private const byte Approval = 3;
    private const float PolicyInterval = 2f;
    private const float RequestTimeout = 4f;
    private static readonly AccessTools.FieldRef<MetaManager, List<int>> Tokens =
        AccessTools.FieldRefAccess<MetaManager, List<int>>("cosmeticTokens");
    private static readonly AccessTools.FieldRef<CosmeticShopMachine, InfoTextTrigger> Trigger =
        AccessTools.FieldRefAccess<CosmeticShopMachine, InfoTextTrigger>("infoTextTrigger");
    private static readonly AccessTools.FieldRef<CosmeticShopMachine, CosmeticShopMachine.State> State =
        AccessTools.FieldRefAccess<CosmeticShopMachine, CosmeticShopMachine.State>("stateCurrent");
    private static readonly AccessTools.FieldRef<CosmeticShopMachine, PlayerAvatar> InteractingPlayer =
        AccessTools.FieldRefAccess<CosmeticShopMachine, PlayerAvatar>("interactingPlayer");
    private static readonly AccessTools.FieldRef<InfoTextTrigger, bool> TriggerActive =
        AccessTools.FieldRefAccess<InfoTextTrigger, bool>("active");
    private static readonly Action<CosmeticShopMachine, PlayerAvatar, int> StartDraw =
        AccessTools.MethodDelegate<Action<CosmeticShopMachine, PlayerAvatar, int>>(
            AccessTools.DeclaredMethod(typeof(CosmeticShopMachine), "InteractSet"));

    private static ShopDrawRules? instance;
    // The machine can finish the same draw after a Script Engine reload.
    private static (CosmeticShopMachine Machine, PlayerAvatar Player, int Rarity, int TokenCost, int Funds, CosmeticAsset? Candidate)? Pending
    {
        get => AppDomain.CurrentDomain.GetData(PendingKey) is ValueTuple<CosmeticShopMachine, PlayerAvatar, int, int, int, CosmeticAsset> value
            && value.Item1 ? value : null;
        set => AppDomain.CurrentDomain.SetData(PendingKey, value);
    }

    private readonly Func<UiText> getText;
    private readonly Action<string, bool> notify;
    private readonly Func<bool> acceptsInput;
    private readonly LoadBalancingClient client = PhotonNetwork.NetworkingClient;
    private (Room Room, int Host, float Expires)? remotePolicy;
    private (Room Room, int Host, CosmeticShopMachine Machine, CosmeticAsset Candidate, int Id, float Expires)? request;
    private Room? publishedRoom;
    private bool publishedUnlimited;
    private float nextPublish;
    private int nextRequest;
    internal ConfigEntry<Currency> Payment { get; }
    internal ConfigEntry<TokenType> Token { get; }
    internal ConfigEntry<int> Cost { get; }
    internal ConfigEntry<bool> Unlimited { get; }

    internal ShopDrawRules(ConfigFile config, Func<UiText> getText, Action<string, bool> notify, Func<bool> acceptsInput)
    {
        this.getText = getText;
        this.notify = notify;
        this.acceptsInput = acceptsInput;
        Payment = config.Bind("ShopDraw", "Currency", Currency.Tokens, "Currency for the host's cosmetic draws.");
        Token = config.Bind("ShopDraw", "TokenType", TokenType.Latest, "Rarity of the cosmetic tokens to spend per draw.");
        Cost = config.Bind("ShopDraw", "Cost", 1, new ConfigDescription("Tokens or thousands of team currency per draw.",
            new AcceptableValueRange<int>(1, MaximumCost)));
        Unlimited = config.Bind("ShopDraw", "Unlimited", false, "Allow free draws from the common cosmetic pool.");
    }

    internal void Install(Harmony harmony)
    {
        harmony.PatchAll(typeof(ShopDrawRules));
        client.EventReceived += Receive;
        instance = this;
    }

    internal void Uninstall()
    {
        client.EventReceived -= Receive;
        instance = null;
    }

    internal bool CanConfigure => instance == this && (RoomControls.CurrentRoom == null || RoomControls.HostRoom != null);

    internal bool UnlimitedForLocal => CanConfigure ? Unlimited.Value
        : remotePolicy is { } policy && policy.Room == RoomControls.CurrentRoom
            && policy.Room.MasterClientId == policy.Host && Time.unscaledTime < policy.Expires;

    private static ShopDrawRules? Active => instance is { } rules
        && GameManager.instance && SemiFunc.RunIsShop() && MetaManager.instance
        && (rules.UnlimitedForLocal || (SemiFunc.IsMasterClientOrSingleplayer()
            && (rules.Payment.Value != Currency.Tokens || rules.Cost.Value != 1 || rules.Token.Value != TokenType.Latest)))
        ? rules : null;

    internal string Price(UiText text) => UnlimitedForLocal ? text["shopDrawFree"]
        : !CanConfigure ? text.Format("shopDrawTokenCost", 1)
        : text.Format(Payment.Value == Currency.Tokens ? "shopDrawTokenCost" : "shopBalanceAmount", Cost.Value);

    internal static string TokenName(UiText text, TokenType token) => text[token switch
    {
        TokenType.Common => "shopDrawTokenCommon",
        TokenType.Uncommon => "shopDrawTokenUncommon",
        TokenType.Rare => "shopDrawTokenRare",
        TokenType.UltraRare => "shopDrawTokenUltraRare",
        _ => "shopDrawTokenLatest"
    }];

    internal void RefreshRoom()
    {
        if (instance != this)
            return;
        float now = Time.unscaledTime;
        if (request is { } waiting && (now >= waiting.Expires || waiting.Room != RoomControls.CurrentRoom
            || waiting.Host != waiting.Room.MasterClientId || !waiting.Machine))
            request = null;

        var room = RoomControls.HostRoom;
        bool enabled = Unlimited.Value;
        if (room == null)
        {
            publishedRoom = null;
            return;
        }
        if (room == publishedRoom && enabled == publishedUnlimited && (!enabled || now < nextPublish))
            return;
        if (Send(new object[] { Protocol, Policy, enabled }, new RaiseEventOptions { Receivers = ReceiverGroup.Others }))
        {
            publishedRoom = room;
            publishedUnlimited = enabled;
            nextPublish = now + PolicyInterval;
        }
    }

    private static bool Send(object[] payload, RaiseEventOptions options) =>
        PhotonNetwork.RaiseEvent(EventCode, payload, options, SendOptions.SendReliable);

    private void Receive(EventData data)
    {
        if (data.Code != EventCode || data.CustomData is not object[] message || message.Length < 2
            || message[0] is not string protocol || protocol != Protocol || message[1] is not byte kind
            || RoomControls.CurrentRoom is not { } room
            || room.GetPlayer(data.Sender, false) is not { IsInactive: false, IsLocal: false })
            return;

        if (kind == Policy && message.Length == 3 && message[2] is bool enabled && data.Sender == room.MasterClientId)
        {
            remotePolicy = enabled ? (room, data.Sender, Time.unscaledTime + PolicyInterval * 3f) : null;
            return;
        }
        if (message.Length != 4 || message[2] is not int viewId || viewId <= 0 || message[3] is not int id
            || CosmeticShopMachine.instance is not { } machine || !machine
            || !machine.TryGetComponent<PhotonView>(out var view) || view.ViewID != viewId)
            return;

        if (kind == Request && room == RoomControls.HostRoom)
            AcceptFreeDraw(machine, data.Sender, viewId, id);
        else if (kind == Approval && data.Sender == room.MasterClientId && SemiFunc.RunIsShop()
            && SemiFunc.PlayerGetLocal() is { } player && player
            && (State(machine) == CosmeticShopMachine.State.Idle
                || (State(machine) == CosmeticShopMachine.State.Interact && InteractingPlayer(machine) == player)))
        {
            // Keep approved draws free even if the local request timed out or was reset by a reload.
            var candidate = request is { } waiting && waiting.Id == id && waiting.Room == room
                && waiting.Host == data.Sender && waiting.Machine == machine ? waiting.Candidate : null;
            request = null;
            Pending = (machine, player, (int)SemiFunc.Rarity.Common, 0, 0, candidate);
        }
    }

    private void AcceptFreeDraw(CosmeticShopMachine machine, int actor, int viewId, int id)
    {
        if (!Unlimited.Value || !RoundControls.CanSetShopCurrency || State(machine) != CosmeticShopMachine.State.Idle)
            return;
        var trigger = Trigger(machine);
        if (!trigger || trigger.maxDistance <= 0f)
            return;
        float reach = trigger.maxDistance + 0.75f;
        foreach (var player in SemiFunc.PlayerGetList())
        {
            if (!player || !player.photonView || player.photonView.OwnerActorNr != actor
                || PlayerRoster.GetLife(player) != PlayerLife.Alive
                || (player.transform.position - trigger.transform.position).sqrMagnitude > reach * reach)
                continue;
            if (!Send(new object[] { Protocol, Approval, viewId, id }, new RaiseEventOptions { TargetActors = new[] { actor } }))
                return;
            BeginDraw(machine, player, (int)SemiFunc.Rarity.Common, 0, 0, null);
            return;
        }
    }

    [HarmonyPrefix]
    [HarmonyPatch(typeof(CosmeticShopMachine), "Interact")]
    private static bool OverrideInteraction(CosmeticShopMachine __instance)
    {
        if (Active is not { } rules)
            return true;
        rules.TryStart(__instance);
        return false;
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(CosmeticShopMachine), "StateIdle")]
    private static void InteractWithNoTokens(CosmeticShopMachine __instance, InfoTextTrigger ___infoTextTrigger,
        ref float ___stateTimer)
    {
        if (Active is not { } rules || Tokens(MetaManager.instance).Count != 0 || ___stateTimer > 0f
            || !___infoTextTrigger || !TriggerActive(___infoTextTrigger) || !rules.acceptsInput()
            || !SemiFunc.InputDown(InputKey.Interact))
            return;
        ___stateTimer = 1f;
        rules.TryStart(__instance);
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
        string price = rules.Price(text);
        if (rules.CanConfigure && !rules.UnlimitedForLocal && rules.Payment.Value == Currency.Tokens
            && rules.Token.Value != TokenType.Latest)
            price = text.Format("shopDrawTypedPrice", price, TokenName(text, rules.Token.Value));
        ___infoTextLocalized = text.Format("shopDrawPrompt", price);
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

    private void TryStart(CosmeticShopMachine machine)
    {
        var player = SemiFunc.PlayerGetLocal();
        if (!acceptsInput() || PlayerRoster.GetLife(player) != PlayerLife.Alive
            || State(machine) != CosmeticShopMachine.State.Idle)
            return;

        if (RoomControls.CurrentRoom is { } room && room != RoomControls.HostRoom)
        {
            RequestFreeDraw(machine, room);
            return;
        }
        if (!RoundControls.CanSetShopCurrency)
            return;

        var meta = MetaManager.instance;
        var tokens = Tokens(meta);
        bool payTokens = !Unlimited.Value && Payment.Value == Currency.Tokens;
        int tokenCost = payTokens ? Cost.Value : 0;
        int funds = !Unlimited.Value && Payment.Value == Currency.TeamFunds ? Cost.Value : 0;
        int rarity = payTokens ? ResolveTokenRarity(Token.Value, tokens) : (int)SemiFunc.Rarity.Common;
        if ((tokenCost > 0 && CountTokens(tokens, rarity) < tokenCost)
            || (funds > 0 && funds > SemiFunc.StatGetRunCurrency()))
        {
            notify(getText()["shopDrawInsufficient"], false);
            return;
        }
        var candidate = payTokens ? null : meta.CosmeticLockedGet(SemiFunc.Rarity.Common);
        if (!payTokens && !candidate)
        {
            notify(getText()["shopDrawPoolEmpty"], false);
            return;
        }

        BeginDraw(machine, player, rarity, tokenCost, funds, candidate);
    }

    private void RequestFreeDraw(CosmeticShopMachine machine, Room room)
    {
        if (!UnlimitedForLocal || !machine.TryGetComponent<PhotonView>(out var view) || view.ViewID <= 0)
            return;
        if (request is { } waiting && waiting.Machine == machine && waiting.Room == room
            && waiting.Host == room.MasterClientId && Time.unscaledTime < waiting.Expires)
            return;

        var candidate = MetaManager.instance.CosmeticLockedGet(SemiFunc.Rarity.Common);
        if (!candidate)
        {
            notify(getText()["shopDrawPoolEmpty"], false);
            return;
        }
        int id = unchecked(++nextRequest);
        int host = room.MasterClientId;
        if (Send(new object[] { Protocol, Request, view.ViewID, id }, new RaiseEventOptions { TargetActors = new[] { host } }))
            request = (room, host, machine, candidate, id, Time.unscaledTime + RequestTimeout);
    }

    private static void BeginDraw(CosmeticShopMachine machine, PlayerAvatar player, int rarity, int tokenCost, int funds,
        CosmeticAsset? candidate)
    {
        Pending = (machine, player, rarity, tokenCost, funds, candidate);
        try
        {
            StartDraw(machine, player, rarity);
        }
        finally
        {
            if (State(machine) == CosmeticShopMachine.State.Idle)
                Pending = null;
        }
    }

    [HarmonyTranspiler]
    [HarmonyPatch(typeof(CosmeticShopMachine), "StateFetchReward")]
    private static IEnumerable<CodeInstruction> KeepSelectedCandidate(IEnumerable<CodeInstruction> instructions)
    {
        var original = AccessTools.DeclaredMethod(typeof(MetaManager), nameof(MetaManager.CosmeticLockedGet));
        var replacement = AccessTools.DeclaredMethod(typeof(ShopDrawRules), nameof(SelectCandidate));
        foreach (var instruction in instructions)
        {
            if (!instruction.Calls(original))
            {
                yield return instruction;
                continue;
            }
            var call = new CodeInstruction(OpCodes.Call, replacement);
            instruction.opcode = OpCodes.Ldarg_0;
            instruction.operand = null;
            yield return instruction;
            yield return call;
        }
    }

    private static CosmeticAsset? SelectCandidate(MetaManager meta, SemiFunc.Rarity rarity, CosmeticShopMachine machine) =>
        Pending is { } draw && draw.Machine == machine && draw.Candidate ? draw.Candidate : meta.CosmeticLockedGet(rarity);

    [HarmonyPrefix]
    [HarmonyPatch(typeof(CosmeticShopMachine), "RewardSet")]
    private static bool SettleDraw(CosmeticShopMachine __instance, PlayerAvatar ___interactingPlayer,
        CosmeticAsset ___interactingCosmeticAsset)
    {
        if (Pending is not { } draw || draw.Machine != __instance || draw.Player != ___interactingPlayer
            || ___interactingPlayer != SemiFunc.PlayerGetLocal())
            return true;
        var meta = MetaManager.instance;
        var tokens = Tokens(meta);
        var rules = instance;
        bool cosmeticReward = State(__instance) == CosmeticShopMachine.State.RewardCosmeticIntro
            && ___interactingCosmeticAsset && (int)___interactingCosmeticAsset.rarity == draw.Rarity;
        if (draw.TokenCost == 0 && !cosmeticReward)
            return false;
        Pending = null;
        if (CountTokens(tokens, draw.Rarity) < draw.TokenCost
            || (draw.Funds > 0 && !TryDebitFunds(draw.Funds)))
        {
            rules?.notify(rules.getText()["shopDrawInsufficient"], false);
            return false;
        }

        for (int index = tokens.Count - 1, remaining = draw.TokenCost; index >= 0 && remaining > 0; index--)
        {
            if (tokens[index] != draw.Rarity)
                continue;
            tokens.RemoveAt(index);
            remaining--;
        }
        // Unlock saves the metadata itself. Currency rewards still need to save the consumed tokens.
        bool savedUnlock = cosmeticReward && meta.CosmeticUnlock(___interactingCosmeticAsset);
        if (draw.TokenCost > 0 && !savedUnlock)
            meta.Save();
        if (CosmeticTokenUI.instance)
            CosmeticTokenUI.instance.Setup();
        return false;
    }

    [HarmonyTranspiler]
    [HarmonyPatch(typeof(CosmeticShopMachine), "StateRewardCurrency")]
    private static IEnumerable<CodeInstruction> GuardTokenCashback(IEnumerable<CodeInstruction> instructions)
    {
        var original = AccessTools.DeclaredMethod(typeof(SemiFunc), nameof(SemiFunc.StatSetRunCurrency));
        var replacement = AccessTools.DeclaredMethod(typeof(ShopDrawRules), nameof(SetCurrencyReward));
        return instructions.MethodReplacer(original, replacement);
    }

    private static int SetCurrencyReward(int balance)
    {
        var machine = CosmeticShopMachine.instance;
        return machine && Pending is { TokenCost: 0 } draw && draw.Machine == machine
            && draw.Player && draw.Player == InteractingPlayer(machine)
            ? SemiFunc.StatGetRunCurrency() : SemiFunc.StatSetRunCurrency(balance);
    }

    [HarmonyPrefix]
    [HarmonyPatch(typeof(CosmeticShopMachine), "RewardFetchClientRPC")]
    private static bool CheckRemoteDrawOwner(CosmeticShopMachine __instance, ref int __0, PhotonMessageInfo __1)
    {
        if (RoomControls.HostRoom == null || Pending is not { TokenCost: 0, Funds: 0 } draw
            || draw.Machine != __instance || !draw.Player || draw.Player != InteractingPlayer(__instance))
            return true;
        if (!draw.Player.photonView || __1.Sender != draw.Player.photonView.Owner)
            return false;
        var assets = MetaManager.instance ? MetaManager.instance.cosmeticAssets : null;
        if (assets == null || __0 < 0 || __0 >= assets.Count || !assets[__0] || (int)assets[__0].rarity != draw.Rarity)
            __0 = -1;
        return true;
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(CosmeticShopMachine), "UpdateStateRPC")]
    private static void ClearCompletedDraw(CosmeticShopMachine __instance)
    {
        if (State(__instance) == CosmeticShopMachine.State.Idle && Pending?.Machine == __instance)
            Pending = null;
    }

    private static int CountTokens(List<int> tokens, int rarity)
    {
        int total = 0;
        foreach (int token in tokens)
            if (token == rarity)
                total++;
        return total;
    }

    private static int ResolveTokenRarity(TokenType selected, List<int> tokens)
    {
        if (selected != TokenType.Latest)
            return (int)selected;
        return tokens.Count > 0 ? tokens[tokens.Count - 1] : (int)SemiFunc.Rarity.Common;
    }

    private static bool TryDebitFunds(int cost)
    {
        int balance = SemiFunc.StatGetRunCurrency();
        return balance >= cost && RoundControls.TrySetShopCurrency(balance - cost);
    }
}
