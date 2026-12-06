using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;
using BepInEx.Logging;
using Photon.Pun;
using Photon.Realtime;
using RoomTools.Game;
using RoomTools.Localization;
using RoomTools.UI.Controls;
using RoomTools.UI.Controls.Fields;
using UnityEngine.UIElements;
using static RoomTools.UI.Controls.Buttons;
using static RoomTools.UI.Controls.Fields.SliderFields;
using static RoomTools.UI.Controls.Fields.ToggleFields;
using static RoomTools.UI.Controls.ListControls;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.Features.Rooms;

internal sealed partial class RoomPage
{
    private void RefreshCapacityButton()
    {
        // A range change can move the slider and clamp its value without sending a change event.
        capacityValue.text = capacity.value.ToString();
        SetControlEnabled(applyCapacity, room != null && capacity.enabledSelf && capacity.value != room.MaxPlayers);
    }

    // 人数上限生效后立即重算当前房间的接纳状态，再刷新页面并显示操作结果。
    private void ChangeCapacity(int value)
    {
        if (room is not { } current || value == current.MaxPlayers)
            return;
        if (RoomAdmins.Instance is { } admins && admins.CanRequest)
        {
            string sent = admins.SendCapacity(value);
            notify(text[sent], sent == "adminRequestSent");
            return;
        }
        bool applied = TryApply(() => RoomControls.SetCapacity(current, value), "capacity");
        if (applied)
        {
            capacitySetting.Value = value;
            if (LateJoining.IsSupported && current == RoomControls.HostRoom)
                lateJoining.RefreshAccess(UnityEngine.Time.unscaledTime, immediate: true);
        }
        Refresh(RoomControls.CurrentRoom);
        if (!applied && room == current)
            capacity.value = current.MaxPlayers;

        notify(text[applied ? "roomChangeApplied" : "roomChangeRejected"], applied);
    }

    private bool TryApply(Func<bool> action, string operation)
    {
        try
        {
            bool applied = action();
            logger.LogInfo($"Room {operation} applied={applied}.");
            return applied;
        }
        catch (Exception error)
        {
            logger.LogError($"Room {operation} failed: {error}");
            return false;
        }
    }
}
