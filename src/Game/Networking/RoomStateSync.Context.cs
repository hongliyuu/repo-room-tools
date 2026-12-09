using System;
using System.Collections.Generic;
using Photon.Pun;
using Photon.Realtime;
using UnityEngine;

namespace RoomTools.Game;

internal sealed partial class RoomStateSync
{
    // 换房后清空设置缓存；换关后重新请求与关卡绑定的加载进度。
    private void TrackContext()
    {
        var current = RoomControls.CurrentRoom;
        int currentHost = current?.MasterClientId ?? 0;
        if (room != current || host != currentHost)
        {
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
}
