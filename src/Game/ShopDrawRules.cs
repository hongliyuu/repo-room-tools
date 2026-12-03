using System;
using System.Collections.Generic;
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

    internal const int MaximumQuantity = 100;
    private const int TeamFundsPrice = 1;
    private const string Protocol = "hongliyuu.roomtools.shopDraw.2";
    private const byte EventCode = 175;
    private const byte Policy = 1;
    private const byte Request = 2;
    private const byte Approval = 3;
    private const float PolicyInterval = 2f;
    private const float RequestTimeout = 4f;
    private static readonly AccessTools.FieldRef<MetaManager, List<int>> Tokens =
        AccessTools.FieldRefAccess<MetaManager, List<int>>("cosmeticTokens");
    private static readonly AccessTools.FieldRef<MetaManager, List<int>> Unlocks =
        AccessTools.FieldRefAccess<MetaManager, List<int>>("cosmeticUnlocks");
    private static readonly AccessTools.FieldRef<CosmeticShopMachine, InfoTextTrigger> Trigger =
        AccessTools.FieldRefAccess<CosmeticShopMachine, InfoTextTrigger>("infoTextTrigger");
    private static readonly AccessTools.FieldRef<CosmeticShopMachine, CosmeticShopMachine.State> State =
        AccessTools.FieldRefAccess<CosmeticShopMachine, CosmeticShopMachine.State>("stateCurrent");
    private static readonly AccessTools.FieldRef<InfoTextTrigger, bool> TriggerActive =
        AccessTools.FieldRefAccess<InfoTextTrigger, bool>("active");
    private static readonly Func<MetaManager, SemiFunc.Rarity, bool, List<int>> GetLockedCosmetics =
        AccessTools.MethodDelegate<Func<MetaManager, SemiFunc.Rarity, bool, List<int>>>(
            AccessTools.DeclaredMethod(typeof(MetaManager), "GetPossibleCosmetics"));

    private static ShopDrawRules? instance;
    private readonly Func<UiText> getText;
    private readonly Action<string, bool> notify;
    private readonly Func<bool> acceptsInput;
    private readonly LoadBalancingClient client = PhotonNetwork.NetworkingClient;
    private (Room Room, int Host, int Quantity, float Expires)? remotePolicy;
    private (Room Room, int Host, CosmeticShopMachine Machine, int Id, float Expires)? request;
    private Room? publishedRoom;
    private int publishedQuantity;
    private float nextPublish;
    private int nextRequest = Guid.NewGuid().GetHashCode();

    internal ConfigEntry<Currency> Payment { get; }
    internal ConfigEntry<TokenType> Token { get; }
    internal ConfigEntry<int> Quantity { get; }
    internal ConfigEntry<bool> Unlimited { get; }

    internal ShopDrawRules(ConfigFile config, Func<UiText> getText, Action<string, bool> notify, Func<bool> acceptsInput)
    {
        this.getText = getText;
        this.notify = notify;
        this.acceptsInput = acceptsInput;
        Payment = config.Bind("ShopDraw", "Currency", Currency.Tokens, "Currency for the host's cosmetic draws.");
        Token = config.Bind("ShopDraw", "TokenType", TokenType.Latest, "Rarity of the cosmetic token to spend per interaction.");
        Quantity = config.Bind("ShopDraw", "Quantity", 1, new ConfigDescription("Number of cosmetics awarded per interaction.",
            new AcceptableValueRange<int>(1, MaximumQuantity)));
        Unlimited = config.Bind("ShopDraw", "Unlimited", false, "Allow free draws at the cosmetic machine.");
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

    internal bool CanConfigure => instance == this && (!RoomStateSync.IsGuest || RoomAdmins.CanAdminRequest);

    private int SharedFreeQuantity => remotePolicy is { } policy && policy.Room == RoomControls.CurrentRoom
        && policy.Room.MasterClientId == policy.Host && Time.unscaledTime < policy.Expires ? policy.Quantity : 0;

    internal bool UnlimitedForLocal => CanConfigure ? Unlimited.Value : SharedFreeQuantity > 0;

    private static bool InShop => GameManager.instance && RunManager.instance && SemiFunc.RunIsShop()
        && GameDirector.instance && GameDirector.instance.currentState == GameDirector.gameState.Main && MetaManager.instance;

    private static ShopDrawRules? Active => instance is { } rules && InShop && (rules.UnlimitedForLocal
        || (rules.CanConfigure && (rules.Payment.Value != Currency.Tokens
            || rules.Quantity.Value != 1 || rules.Token.Value != TokenType.Latest))) ? rules : null;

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
        if (request is { } waiting)
        {
            if (waiting.Room != RoomControls.CurrentRoom || waiting.Host != waiting.Room.MasterClientId || !waiting.Machine)
                request = null;
            else if (now >= waiting.Expires)
            {
                request = null;
                notify(getText()["shopDrawNotApproved"], false);
            }
        }

        var room = RoomControls.HostRoom;
        if (room == null)
        {
            publishedRoom = null;
            return;
        }
        int freeQuantity = Unlimited.Value ? Quantity.Value : 0;
        if (room == publishedRoom && freeQuantity == publishedQuantity && (freeQuantity == 0 || now < nextPublish))
            return;
        if (Send(new object[] { Protocol, Policy, freeQuantity }, new RaiseEventOptions { Receivers = ReceiverGroup.Others }))
        {
            publishedRoom = room;
            publishedQuantity = freeQuantity;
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

        if (kind == Policy && message.Length == 3 && data.Sender == room.MasterClientId
            && message[2] is int quantity && quantity is >= 0 and <= MaximumQuantity)
        {
            remotePolicy = quantity > 0 ? (room, data.Sender, quantity, Time.unscaledTime + PolicyInterval * 3f) : null;
            return;
        }

        var machine = CosmeticShopMachine.instance;
        if (!InShop || !machine || !machine.TryGetComponent<PhotonView>(out var view)
            || message.Length < 4 || message[2] is not int viewId || viewId <= 0 || view.ViewID != viewId
            || message[3] is not int id)
            return;

        if (kind == Request && message.Length == 4 && room == RoomControls.HostRoom)
            AcceptFreeDraw(machine, data.Sender, viewId, id);
        else if (kind == Approval && message.Length == 5 && data.Sender == room.MasterClientId
            && message[4] is int approved && approved is >= 1 and <= MaximumQuantity
            && request is { } waiting && waiting.Room == room && waiting.Host == data.Sender
            && waiting.Machine == machine && waiting.Id == id && Time.unscaledTime < waiting.Expires)
        {
            request = null;
            if (PlayerController.instance && PlayerRoster.GetLife(SemiFunc.PlayerGetLocal()) == PlayerLife.Alive)
                AwardDraw(approved, free: true);
        }
    }

    private void AcceptFreeDraw(CosmeticShopMachine machine, int actor, int viewId, int id)
    {
        if (!Unlimited.Value || State(machine) != CosmeticShopMachine.State.Idle)
            return;
        var trigger = Trigger(machine);
        if (!trigger || trigger.maxDistance <= 0f)
            return;
        var collider = trigger.GetComponent<Collider>();
        float reach = trigger.maxDistance + 1.5f;
        foreach (var player in SemiFunc.PlayerGetList())
        {
            if (!player || !player.photonView || player.photonView.OwnerActorNr != actor
                || PlayerRoster.GetLife(player) != PlayerLife.Alive)
                continue;
            var position = player.transform.position;
            var nearest = collider && collider.enabled ? collider.ClosestPoint(position) : trigger.transform.position;
            if ((position - nearest).sqrMagnitude <= reach * reach)
                Send(new object[] { Protocol, Approval, viewId, id, Quantity.Value },
                    new RaiseEventOptions { TargetActors = new[] { actor } });
            return;
        }
    }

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

    private void RequestFreeDraw(CosmeticShopMachine machine)
    {
        if (request != null || RoomControls.CurrentRoom is not { } room
            || !machine.TryGetComponent<PhotonView>(out var view) || view.ViewID <= 0)
            return;
        int id = unchecked(++nextRequest);
        int host = room.MasterClientId;
        if (Send(new object[] { Protocol, Request, view.ViewID, id }, new RaiseEventOptions { TargetActors = new[] { host } }))
            request = (room, host, machine, id, Time.unscaledTime + RequestTimeout);
    }

    private void AwardDraw(int quantity, bool free)
    {
        var text = getText();
        var meta = MetaManager.instance;
        var tokens = Tokens(meta);
        bool payTokens = !free && Payment.Value == Currency.Tokens;
        int tokenIndex = -1;
        if (payTokens)
            tokenIndex = Token.Value == TokenType.Latest ? tokens.Count - 1 : tokens.LastIndexOf((int)Token.Value);
        if (payTokens && tokenIndex < 0)
        {
            notify(text["shopDrawInsufficient"], false);
            return;
        }

        bool workInProgress = GameManager.instance.IsWIPActive(DebugCommandHandler.WIPTypes.Cosmetic);
        var rewards = new HashSet<int>();
        if (payTokens)
            AddRewards((SemiFunc.Rarity)tokens[tokenIndex]);
        else
        {
            for (int rarity = (int)SemiFunc.Rarity.Common; rarity <= (int)SemiFunc.Rarity.UltraRare && rewards.Count < quantity; rarity++)
                AddRewards((SemiFunc.Rarity)rarity);
        }
        if (rewards.Count == 0)
        {
            notify(text["shopDrawPoolEmpty"], false);
            return;
        }

        if (!free && !payTokens)
        {
            if (!RoundControls.CanSetShopCurrency)
            {
                notify(text["shopDrawBalanceUnavailable"], false);
                return;
            }
            int balance = SemiFunc.StatGetRunCurrency();
            if (balance < TeamFundsPrice || !RoundControls.TrySetShopCurrency(balance - TeamFundsPrice))
            {
                notify(text["shopDrawInsufficient"], false);
                return;
            }
        }
        if (payTokens)
            tokens.RemoveAt(tokenIndex);

        // CosmeticUnlock adds an asset index and saves. Save the batch once.
        Unlocks(meta).AddRange(rewards);
        meta.Save();
        if (payTokens && CosmeticTokenUI.instance)
            CosmeticTokenUI.instance.Setup();
        notify(text.Format("shopDrawAwarded", rewards.Count), true);

        void AddRewards(SemiFunc.Rarity rarity)
        {
            var pool = GetLockedCosmetics(meta, rarity, workInProgress);
            if (pool.Count == 0 && workInProgress)
                pool = GetLockedCosmetics(meta, rarity, false);
            pool.Shuffle();
            for (int index = 0; index < pool.Count && rewards.Count < quantity; index++)
                rewards.Add(pool[index]);
        }
    }
}
