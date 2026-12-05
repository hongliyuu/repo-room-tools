using Photon.Realtime;
using RoomTools.Game;
using RoomTools.Localization;
using RoomTools.UI.Controls;
using UnityEngine.UIElements;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.Features.Rooms;

// 总览只显示当前房间和对局状态，不复制其他工作区的业务操作。
internal sealed class OverviewPage : VisualElement
{
    private readonly UiText text;
    private readonly Label roomValue;
    private readonly Label hostValue;
    private readonly Label playersValue;
    private readonly Label phaseValue;
    private readonly Label syncValue;

    internal OverviewPage(UiText text)
    {
        this.text = text;
        style.flexGrow = 1;
        style.minHeight = 0;
        Add(new WorkspaceHeader(text["overview"]));

        var status = new SectionCard(text["overviewStatus"]);
        Add(status);
        roomValue = AddMetric(status.Body, text["roomName"]);
        hostValue = AddMetric(status.Body, text["roomHost"]);
        playersValue = AddMetric(status.Body, text["roomPlayers"]);
        phaseValue = AddMetric(status.Body, text["currentMap"]);
        syncValue = AddMetric(status.Body, text["overviewSync"]);
        Refresh(null);
    }

    internal void Refresh(Room? room)
    {
        if (room == null)
        {
            roomValue.text = "—";
            hostValue.text = "—";
            playersValue.text = "—";
            phaseValue.text = "—";
            syncValue.text = text["overviewNoRoom"];
            return;
        }

        roomValue.text = RoomControls.PublicRoomName(room) ?? text["roomUnnamed"];
        hostValue.text = room.GetPlayer(room.MasterClientId, false)?.NickName ?? text["roomUnknown"];
        playersValue.text = room.MaxPlayers > 0
            ? $"{room.PlayerCount} / {room.MaxPlayers}"
            : text.Format("roomOccupancyUnlimited", room.PlayerCount);
        phaseValue.text = text[RoomControls.PhaseKey()];
        syncValue.text = RoomControls.HostRoom != null ? text["overviewSyncReady"] : text["overviewSyncPending"];
    }

    private static Label AddMetric(VisualElement parent, string caption)
    {
        var row = MakeControlRow(parent, caption, first: parent.childCount == 0);
        var value = MakeLabel("—", BodyText, Ink);
        value.style.marginLeft = StyleKeyword.Auto;
        value.style.maxWidth = Length.Percent(65);
        Truncate(value);
        row.Add(value);
        return value;
    }
}
