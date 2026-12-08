using System;
using System.Collections.Generic;
using System.Reflection;
using Photon.Pun;
using Photon.Realtime;
using UnityEngine;

namespace RoomTools.Game;

internal sealed partial class TeamUpgrades
{
    private static float nextHealthFix;
    // 中途加入者完成生成后补发有效的升级数据；升级道具不因上限被禁用，使用后由 FinishPurchase 压回上限。
    internal void SyncFinishingArrival(PlayerAvatar avatar, Player player)
    {
        if (!RequiresPlayerIdentity)
            return;
        string id = SemiFunc.PlayerGetSteamID(avatar);
        if (string.IsNullOrEmpty(id))
            return;
        PreparePlayer(avatar);
        var view = PunManager.instance.GetComponent<PhotonView>();
        int sent = 0;
        for (int i = 0; i < Attributes.Length; i++)
        {
            // 共享升级开启时，即使某个属性没有单独编辑过，也要把 PreparePlayer 算出的队内等级补发给后来者。
            if (!Shared && !rules[i].TeamLevel.HasValue && rules[i].Limit == 0
                && !HasTemporary(i, id))
                continue;
            var attribute = Attributes[i];
            int level = attribute.Levels(StatsManager.instance).GetValueOrDefault(id);
            view.RPC(nameof(PunManager.UpdateStatRPC), player, attribute.Stat, id, level);
            sent++;
        }
        ApplyCachedUpgrades(avatar, id);
        LateJoining.Instance?.Diag($"Late join upgrade sync: actor={player.ActorNumber}, shared={Shared}, "
            + $"sent={sent}, attributes={Attributes.Length}.");
    }

    // 到达者完成生成后持续核对生命上限和缓存升级；属性 RPC 已经只发过一次。
    internal void RefreshArrivalState(PlayerAvatar avatar)
    {
        if (!RequiresPlayerIdentity || !avatar)
            return;
        string id = SemiFunc.PlayerGetSteamID(avatar);
        if (!string.IsNullOrEmpty(id))
            ApplyCachedUpgrades(avatar, id);
    }

    // 房主端定期核对所有玩家的生命上限和角色缓存升级，覆盖晚加入补发失败或房主交接后的残留。
    internal void RefreshPlayerState()
    {
        if (!HasAuthority || !InRun || !StatsManager.instance)
            return;
        foreach (var (avatar, id) in Players())
            ApplyCachedUpgrades(avatar, id);
    }

    // 客机的生命上限和几个角色缓存升级只在生成时读一次字典；字典晚到后按当前等级补齐，
    // 不改当前血量，只把上限和缓存值收敛到房主等级。
    private void ApplyCachedUpgrades(PlayerAvatar avatar, string id)
    {
        var stats = StatsManager.instance;
        if (!avatar || !stats)
            return;

        if (Health != null && MaxHealth != null && HealthSet != null && avatar.playerHealth
            && avatar.photonView && HealthSet.GetValue(avatar.playerHealth) is true
            && MaxHealth.GetValue(avatar.playerHealth) is int maxHealth)
        {
            int expected = 100 + 20 * stats.playerUpgradeHealth.GetValueOrDefault(id);
            if (maxHealth != expected && Time.unscaledTime >= nextHealthFix)
            {
                nextHealthFix = Time.unscaledTime + 1f;
                int current = Health.GetValue(avatar.playerHealth) is int hp ? Math.Min(hp, expected) : expected;
                logger.LogInfo($"Late join health corrected: id={id}, max={maxHealth}->{expected}, current={current}.");
                avatar.photonView.RPC(nameof(PlayerHealth.UpdateHealthRPC), RpcTarget.All, current, expected, false, false);
            }
        }

        SetCached(avatar, CrouchRest, stats.playerUpgradeCrouchRest.GetValueOrDefault(id));
        SetCached(avatar, TumbleWings, stats.playerUpgradeTumbleWings.GetValueOrDefault(id));
        SetCached(avatar, TumbleClimb, stats.playerUpgradeTumbleClimb.GetValueOrDefault(id));
        SetCached(avatar, DeathHeadBattery, stats.playerUpgradeDeathHeadBattery.GetValueOrDefault(id));
        SetCached(avatar, MapPlayerCount, stats.playerUpgradeMapPlayerCount.GetValueOrDefault(id));
    }

    private static void SetCached(PlayerAvatar avatar, FieldInfo? field, int level)
    {
        if (field == null)
            return;
        if (field.FieldType == typeof(int))
        {
            if (field.GetValue(avatar) is int current && current == level)
                return;
            field.SetValue(avatar, level);
            return;
        }
        if (field.GetValue(avatar) is float value && Math.Abs(value - level) < 0.01f)
            return;
        field.SetValue(avatar, (float)level);
    }
}
