using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using Photon.Pun;
using RoomTools.Localization;
using UnityEngine;

namespace RoomTools.Game;

// 发车只允许房主或管理员发起。其他人抓握卡车屏幕时闪一次原版失败状态，随后在屏幕上说明原因。
internal sealed class DepartureGate
{
    private const float FlashSeconds = 0.6f;
    private const float NoticeInterval = 1.5f;
    private const float NoticeWait = 6f;
    private static readonly FieldInfo? Grabber = AccessTools.Field(typeof(TruckScreenText), "staticGrabObject");
    private static readonly FieldInfo? Typing = AccessTools.Field(typeof(TruckScreenText), "isTyping");
    private static readonly FieldInfo? ChatState = AccessTools.Field(typeof(TruckScreenText), "playerChatBoxState");
    private static readonly MethodInfo? SetChatState = AccessTools.Method(typeof(TruckScreenText), "PlayerChatBoxStateUpdate");
    private static DepartureGate? instance;
    private readonly Func<UiText> text;
    private readonly Dictionary<int, float> nextNotice = new();

    internal ConfigEntry<bool> HostOnlyDeparture { get; }

    // 客机读房主的共享值；没有管理员权限时界面据此禁用开关。
    internal string? BlockReason => RoomControls.CurrentRoom != null && RoomControls.HostRoom == null
        && !RoomAdmins.CanAdminRequest ? "midRunHostOnly" : null;

    internal DepartureGate(ConfigFile config, Func<UiText> text)
    {
        this.text = text;
        HostOnlyDeparture = config.Bind("Round", "HostOnlyDeparture", false,
            "Only the host or a room administrator can start the truck.");
    }

    internal void Install(Harmony harmony)
    {
        harmony.PatchAll(typeof(ChatMessages));
        nextNotice.Clear();
        instance = this;
    }

    internal void Uninstall() => instance = null;

    // 原版发车只在主机执行这次调用，客机收到的只是广播，因此判定放在主机侧。
    private static bool Allow(TruckScreenText screen, string playerName)
    {
        var gate = instance;
        if (gate == null || !gate.HostOnlyDeparture.Value
            || !SemiFunc.IsMasterClientOrSingleplayer() || !SemiFunc.IsMultiplayer())
            return true;

        if (Grabber?.GetValue(screen) is not StaticGrabObject grabber || grabber.playerGrabbing.Count == 0)
            return true;

        int initiator = 0;
        foreach (var phys in grabber.playerGrabbing)
        {
            if (!phys || !phys.playerAvatar || !phys.playerAvatar.photonView)
                continue;
            int actor = phys.playerAvatar.photonView.OwnerActorNr;
            if (actor <= 0)
                continue;
            if (initiator == 0)
                initiator = actor;
            if (IsHost(actor) || RoomAdmins.Instance?.IsAdmin(actor) == true)
                return true;
        }

        if (initiator <= 0)
            return true;
        gate.Deny(screen, initiator, playerName);
        return false;
    }

    private static bool IsHost(int actor) => PhotonNetwork.MasterClient is { } host && host.ActorNumber == actor;

    // 同一玩家连续抓握时只提示一次，避免屏幕被反复打断。
    private void Deny(TruckScreenText screen, int actor, string playerName)
    {
        float now = Time.unscaledTime;
        if (nextNotice.TryGetValue(actor, out float next) && now < next)
            return;
        nextNotice[actor] = now + NoticeInterval;
        screen.PlayerChatBoxStateUpdateToLockedDestroySlackers();
        screen.StartCoroutine(Explain(screen, playerName));
    }

    // 闪完失败状态后复位，再等屏幕打完字写入原因，避免被正在播放的页面文本吞掉。
    private IEnumerator Explain(TruckScreenText screen, string playerName)
    {
        yield return new WaitForSeconds(FlashSeconds);
        ResetChatState(screen);
        float deadline = Time.unscaledTime + NoticeWait;
        while (Typing?.GetValue(screen) is true && Time.unscaledTime < deadline)
            yield return null;
        if (!screen)
            yield break;
        screen.MessageSendCustom(playerName ?? string.Empty, text()["departureDenied"], 0);
    }

    // 只解除我们自己闪出来的失败状态，原版进入的开始发车状态保持不动。
    private static void ResetChatState(TruckScreenText screen)
    {
        if (ChatState?.GetValue(screen)?.ToString() != "LockedDestroySlackers"
            || SetChatState?.GetParameters() is not { Length: 1 } parameters)
            return;
        SetChatState.Invoke(screen, new[] { Enum.Parse(parameters[0].ParameterType, "Idle") });
    }

    [HarmonyPatch(typeof(TruckScreenText), "ChatMessageSend")]
    private static class ChatMessages
    {
        private static bool Prefix(TruckScreenText __instance, string playerName) => Allow(__instance, playerName);
    }
}
