using System;
using System.Collections.Generic;
using Photon.Pun;
using Photon.Realtime;
using UnityEngine;

namespace RoomTools.Game;

internal sealed partial class RoomStateSync
{
    // 换房或房主交接后清空设置缓存；换关后重新请求与关卡绑定的加载进度。
    private void TrackContext()
    {
        var current = RoomControls.CurrentRoom;
        int currentHost = current?.MasterClientId ?? 0;
        if (room != current || host != currentHost)
        {
            bool sameRoom = room != null && room == current;
            bool localMaster = PhotonNetwork.InRoom && PhotonNetwork.LocalPlayer is { } local
                && local.ActorNumber == currentHost;
            if (sameRoom && localMaster && host != currentHost && lastHostActor == host
                && lastHostSettings != null)
                AdoptHostState();

            if (!sameRoom)
            {
                lastHostSettings = null;
                lastUpgradeRules = null;
                lastHostActor = 0;
            }

            room = current;
            host = currentHost;
            upgradeRules = null;
            hostSettings = null;
            progress = null;
            nextReply.Clear();
            request = 0;
            nextRequest = 0;
        }

        var currentLevel = LoadingStatus.ActiveGenerator();
        int currentView = currentLevel && currentLevel.PhotonView ? Math.Max(0, currentLevel.PhotonView.ViewID) : 0;
        if (!ReferenceEquals(level, currentLevel) || view != currentView)
        {
            level = currentLevel;
            view = currentView;
            progress = null;
            request = 0;
            nextRequest = 0;
        }
    }

    // 旧房主离开后，新房主只接管本局继续运行所需配置，其余配置保留本地值。
    private void AdoptHostState()
    {
        if (lastHostSettings != null)
        {
            foreach (var (key, entry) in settings)
            {
                if (!MigrationSections.Contains(entry.Definition.Section)
                    || !lastHostSettings.TryGetValue(key, out var value) || value == null)
                    continue;
                try
                {
                    entry.BoxedValue = value;
                }
                catch (Exception)
                {
                    // 旧房主的配置值类型或范围与当前版本不兼容时跳过，保留本地值。
                }
            }
        }
        if (lastUpgradeRules != null)
            upgrades.AdoptHostRules(lastUpgradeRules);
        admins.AdoptRoles();
        lateJoining.OnHostTakeover();
    }
}
