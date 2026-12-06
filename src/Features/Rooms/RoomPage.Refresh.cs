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
    internal void Refresh(Room? current)
    {
        if (room != current)
            lastLimit = -1;

        room = current;
        roomNotice.style.display = room == null ? DisplayStyle.Flex : DisplayStyle.None;
        overview.style.display = room != null ? DisplayStyle.Flex : DisplayStyle.None;
        recentCard.style.display = room != null ? DisplayStyle.Flex : DisplayStyle.None;
        if (room != null)
            RefreshRecent();
        SetControlEnabled(capacity, room != null
            && (RoomControls.CanSetCapacity(room) || RoomAdmins.CanAdminRequest));
        RefreshJoiningRules(room);
        if (room == null)
        {
            capacity.lowValue = 1;
            capacity.highValue = Math.Max(DefaultCapacity, RoomControls.CapacityLimit);
            SetSliderValue(capacity, Math.Clamp(capacitySetting.Value, 1,
                Math.Max(DefaultCapacity, RoomControls.CapacityLimit)));
            RefreshCapacityButton();
            return;
        }

        string phaseKey = RoomControls.PhaseKey();
        string joinStatus = RoomControls.JoinStatusKey(room);
        string type = text[RoomControls.RoomTypeKey(room)];
        string location = phaseKey == "roomLevel" ? text.MapName(RunManager.instance.levelCurrent) : text[phaseKey];
        occupancy.text = room.MaxPlayers > 0 ? $"{room.PlayerCount} / {room.MaxPlayers}"
            : $"{room.PlayerCount} / {text["roomUnlimitedCapacity"]}";
        currentLocation.text = location;
        roomType.text = type;
        host.text = room.GetPlayer(room.MasterClientId, false)?.NickName ?? text["roomUnknown"];
        region.text = RegionName(PhotonNetwork.CloudRegion);
        midRunSummary.text = MidRunText();
        string status = $"{MatchStatusHud.DescribeOccupancy(text, room)}  ·  {text[phaseKey]}  ·  {type}  ·  {text[joinStatus]}";
        accessStatus.text = text[joinStatus];
        var (foreground, background) = joinStatus switch
        {
            "roomJoinable" => (Positive, PositiveBackground),
            "roomFull" => (Warning, WarningBackground),
            _ => (Muted, SidebarBackground)
        };
        accessStatus.style.color = foreground;
        accessStatus.style.backgroundColor = background;
        int minimum = Math.Max(1, room.PlayerCount);
        capacity.highValue = Math.Max(minimum, Math.Max(room.MaxPlayers, RoomControls.CapacityLimit));
        capacity.lowValue = minimum;
        if (capacityAutoRoom != room && room == RoomControls.HostRoom && RoomControls.CanSetCapacity(room)
            && capacitySetting.Value >= minimum && capacitySetting.Value <= RoomControls.CapacityLimit
            && capacitySetting.Value != room.MaxPlayers)
        {
            // 建房/回大厅时恢复上次保存的人数上限，只尝试一次。
            capacityAutoRoom = room;
            if (RoomControls.SetCapacity(room, capacitySetting.Value))
            {
                lastLimit = capacitySetting.Value;
                SetSliderValue(capacity, lastLimit);
                if (LateJoining.IsSupported)
                    lateJoining.RefreshAccess(UnityEngine.Time.unscaledTime, immediate: true);
            }
        }
        if (room.MaxPlayers != lastLimit)
        {
            lastLimit = room.MaxPlayers;
            capacity.value = lastLimit;
        }
        RefreshCapacityButton();
    }

    // 总开关关闭时保留各阶段的已保存值，只禁用编辑。
    private void RefreshJoiningRules(Room? current)
    {
        bool canConfigure = LateJoining.IsSupported
            && (LateJoining.CanConfigure(current) || RoomAdmins.CanAdminRequest);
        SetControlEnabled(lateJoiningToggle, canConfigure);
        SetSwitchValue(lateJoiningToggle, lateJoining.DisplayEnabled);
        SetSwitchValue(roomNamePrefix, RoomStateSync.Read(lateJoining.PrefixPublicRoomName));
        SetControlEnabled(roomNamePrefix, !RoomStateSync.IsGuest || RoomAdmins.CanAdminRequest);
        var inventory = RoomInventory.Instance;
        bool canChangeDropRule = current != null && ReferenceEquals(current, RoomControls.HostRoom) && inventory != null;
        SetSwitchValue(dropGearOnLeave, canChangeDropRule ? inventory!.DropOnLeave : null);
        SetControlEnabled(dropGearOnLeave, canChangeDropRule);
        foreach (var (stage, check) in stageChecks)
        {
            SetControlEnabled(check, lateJoining.CanSetStage(current, stage));
            SetSwitchValue(check, lateJoining.DisplayAllows(stage));
        }
    }

    // 最近动态只复用现有活动记录，不新增网络状态。
    private void RefreshRecent()
    {
        if (recentRevision == activity.Revision)
            return;
        recentRevision = activity.Revision;
        recentRows.Clear();
        var entries = activity.Entries.AsEnumerable().Reverse().Take(8).ToArray();
        if (entries.Length == 0)
        {
            recentRows.Add(MakeLabel(text["roomRecentEmpty"], SmallText, Muted));
            return;
        }
        foreach (var entry in entries)
        {
            string name = string.IsNullOrWhiteSpace(entry.Name) ? string.Empty : $" · {entry.Name}";
            var row = MakeLabel($"{entry.Time:HH:mm}  {text[entry.Action]}{name}", SmallText, Muted);
            row.style.whiteSpace = WhiteSpace.Normal;
            recentRows.Add(row);
        }
    }

    private string RegionName(string? code)    {
        if (string.IsNullOrWhiteSpace(code))
            return "—";
        string? key = code.ToLowerInvariant() switch
        {
            "cn" => "regionCn",
            "jp" => "regionJp",
            "asia" => "regionAsia",
            "eu" => "regionEu",
            "us" => "regionUs",
            "usw" => "regionUsWest",
            _ => null
        };
        return key == null ? code.ToUpperInvariant() : $"{text[key]} ({code})";
    }

    private string MidRunText()
    {
        if (lateJoining.DisplayEnabled != true)
            return text["roomMidRunOff"];
        var stages = new List<string>();
        if (lateJoining.DisplayAllows(LateJoining.Stage.Shop) == true)
            stages.Add(text["roomShop"]);
        if (lateJoining.DisplayAllows(LateJoining.Stage.Truck) == true)
            stages.Add(text["roomTruck"]);
        if (lateJoining.DisplayAllows(LateJoining.Stage.Level) == true)
            stages.Add(text["midRunLevel"]);
        return stages.Count == 0 ? text["roomMidRunOff"] : string.Join(" / ", stages);
    }
}
