using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using RoomTools.Game;
using UnityEngine;

namespace RoomTools.Features.Players;

// 房主侧的蹲伏回血：每秒按最大生命百分比治疗蹲伏/爬行中的存活玩家。
// 远程客机的蹲伏状态由 PlayerAvatar.OnPhotonSerializeView 同步；治疗走原版 HealOtherRPC，
// 因此没安装 RoomTools 的客机也能收到治疗和绿闪。只在正式关卡、房主端执行。
internal sealed class CrouchHealRules
{
    private static readonly FieldInfo? Crouching = AccessTools.Field(typeof(PlayerAvatar), "isCrouching");
    private static readonly FieldInfo? Crawling = AccessTools.Field(typeof(PlayerAvatar), "isCrawling");
    private static readonly FieldInfo? Tumbling = AccessTools.Field(typeof(PlayerAvatar), "isTumbling");
    private static readonly FieldInfo? Disabled = AccessTools.Field(typeof(PlayerAvatar), "isDisabled");
    private static readonly FieldInfo? Dead = AccessTools.Field(typeof(PlayerAvatar), "deadSet");
    private float nextTick;

    internal CrouchHealRules(ConfigFile config)
    {
        Enabled = config.Bind("CrouchHeal", "Enabled", false,
            "Heal players over time while they crouch or crawl. Host only.");
        PercentPerSecond = config.Bind("CrouchHeal", "PercentPerSecond", 2,
            new ConfigDescription("Percent of maximum health restored per second.",
                new AcceptableValueRange<int>(1, 100)));
    }

    internal ConfigEntry<bool> Enabled { get; }
    internal ConfigEntry<int> PercentPerSecond { get; }

    internal static bool CanConfigure() => RoomControls.CurrentRoom == null || RoomControls.HostRoom != null
        || RoomAdmins.CanAdminRequest;

    private static bool CanRun => GameManager.instance && SemiFunc.IsMasterClientOrSingleplayer()
        && GameDirector.instance && GameDirector.instance.currentState == GameDirector.gameState.Main
        && SemiFunc.RunIsLevel();

    // 每秒结算一次，避免每次 FixedUpdate 都发治疗 RPC。
    internal void Tick(float now)
    {
        if (!Enabled.Value || !CanRun)
        {
            nextTick = 0f;
            return;
        }
        if (now < nextTick)
            return;
        nextTick = now + 1f;

        int percent = Mathf.Clamp(PercentPerSecond.Value, 1, 100);
        foreach (var avatar in SemiFunc.PlayerGetAll())
        {
            if (!avatar || !avatar.playerHealth || Read(Dead, avatar) || Read(Disabled, avatar) || Read(Tumbling, avatar))
                continue;
            if (!Read(Crouching, avatar) && !Read(Crawling, avatar))
                continue;
            if (PlayerRoster.TryReadHealth(avatar) is not { } health || health.Current <= 0 || health.Current >= health.Max)
                continue;

            int amount = Mathf.Max(1, Mathf.CeilToInt(health.Max * percent / 100f));
            avatar.playerHealth.HealOther(Mathf.Min(amount, health.Max - health.Current), true);
        }
    }

    private static bool Read(FieldInfo? field, PlayerAvatar avatar) => field?.GetValue(avatar) is true;
}
