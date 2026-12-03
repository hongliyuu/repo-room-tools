using System;
using System.Collections.Generic;
using Photon.Realtime;
using RoomTools.Game;
using RoomTools.Localization;
using RoomTools.UI.Controls;
using UnityEngine;
using UnityEngine.UIElements;
using static RoomTools.UI.Controls.Buttons;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.Features.Rooms;

internal sealed class LateJoinProgressView : VisualElement
{
    private readonly UiText text;
    private readonly LateJoining lateJoining;
    private readonly LoadingStatus loading;
    private readonly Action<string, bool> notify;
    private readonly VisualElement list;
    private readonly List<Row> rows = new();

    internal LateJoinProgressView(UiText text, LateJoining lateJoining, LoadingStatus loading, Action<string, bool> notify)
    {
        this.text = text;
        this.lateJoining = lateJoining;
        this.loading = loading;
        this.notify = notify;
        style.display = DisplayStyle.None;
        style.flexShrink = 0;
        var card = MakeCard();
        card.Add(MakeHeading(text["midRunProgress"]));
        list = new VisualElement();
        card.Add(list);
        Add(card);
    }

    // 定时刷新只更新当前房间的玩家行，确认框和点击状态在同一个玩家的加载过程中保留。
    internal void Refresh(Room? room)
    {
        if (panel == null)
            return;
        if (room == null || !ReferenceEquals(room, RoomControls.HostRoom))
        {
            ClearRows();
            return;
        }

        foreach (var (player, stage, seconds) in lateJoining.Progress)
        {
            if (!ReferenceEquals(room.GetPlayer(player.ActorNumber, false), player) || player.IsInactive)
                continue;

            var row = rows.Find(entry => ReferenceEquals(entry.Player, player));
            if (row == null)
            {
                row = new Row(this, room, player);
                rows.Add(row);
            }
            row.Update(this, stage, seconds);
        }

        for (int index = rows.Count - 1; index >= 0; index--)
        {
            var row = rows[index];
            if (row.Seen)
            {
                row.Seen = false;
                continue;
            }
            row.Element.RemoveFromHierarchy();
            rows.RemoveAt(index);
        }

        if (rows.Count > 0)
            rows[0].Element.style.borderTopWidth = 0;
        style.display = rows.Count > 0 ? DisplayStyle.Flex : DisplayStyle.None;
    }

    // 离房时丢弃旧行，避免新房间沿用已有的 Photon 编号或待确认操作。
    internal void ClearRows()
    {
        if (rows.Count > 0)
        {
            ConfirmationOverlay.Dismiss(this);
            list.Clear();
            rows.Clear();
        }
        style.display = DisplayStyle.None;
    }

    private void CopyDiagnostic(Row row)
    {
        if (!row.IsCurrent())
            return;

        string phase = RoomControls.PhaseKey();
        string location = phase == "roomLevel" ? text.MapName(RunManager.instance.levelCurrent) : text[phase];
        // 记录玩家编号和稳定的阶段键以便匹配房主日志，省略 Steam 身份和房间代码。
        string stage = text.Format("midRunStageTime", $"{text[row.Stage]} ({row.Stage})", row.Seconds);
        GUIUtility.systemCopyBuffer = text.Format("midRunDiagnosticDetails", row.DisplayName, stage) + Environment.NewLine + location;
        notify(text["midRunDiagnosticCopied"], true);
    }

    // 业务入口会重新验证玩家和场景，按钮只在当前步骤支持安全重试时出现。
    private void Retry(Row row)
    {
        bool applied = row.IsCurrent() && lateJoining.TryRetry(row.Player);
        notify(text[applied ? "midRunRetryRequested" : "midRunRetryUnavailable"], applied);
        Refresh(RoomControls.CurrentRoom);
    }

    private void AskKick(Row row)
    {
        if (!row.IsCurrent())
            return;

        ConfirmationOverlay.Show(row.Kick, text["confirmKick"], () =>
        {
            bool applied = row.IsCurrent() && loading.TryKick(row.Room, row.Player, null, Time.unscaledTime);
            notify(text[applied ? "kickSent" : "roomChangeRejected"], applied);
            Refresh(RoomControls.CurrentRoom);
        }, text.Format("kickPrompt", row.DisplayName));
    }

    private sealed class Row
    {
        internal readonly Room Room;
        internal readonly Player Player;
        internal readonly VisualElement Element;
        internal readonly Button Kick;
        private readonly Label name;
        private readonly Label detail;
        private readonly Button retry;
        internal string DisplayName => name.text;
        internal string Stage { get; private set; } = "midRunAwaitAvatar";
        internal int Seconds { get; private set; }
        internal bool Seen { get; set; }

        internal Row(LateJoinProgressView view, Room room, Player player)
        {
            Room = room;
            Player = player;
            Element = MakeControlRow(view.list, string.Empty, first: view.rows.Count == 0);
            name = (Label)Element[0];
            name.style.flexShrink = 1;
            detail = MakeLabel(string.Empty, BodyText, Muted);
            detail.style.whiteSpace = WhiteSpace.Normal;
            Element.Add(detail);

            var actions = MakeActionRow();
            actions.style.marginLeft = StyleKeyword.Auto;
            actions.style.justifyContent = Justify.FlexEnd;
            Element.Add(actions);
            actions.Add(MakeButton(view.text["midRunCopyDiagnostic"], () => view.CopyDiagnostic(this)));
            retry = MakeButton(view.text["midRunRetrySync"], () => view.Retry(this));
            actions.Add(retry);
            Kick = MakeButton(view.text["loadKick"], () => view.AskKick(this), ButtonTone.Destructive);
            actions.Add(Kick);
        }

        internal bool IsCurrent() => Element.panel != null && ReferenceEquals(Room, RoomControls.HostRoom)
            && ReferenceEquals(Room.GetPlayer(Player.ActorNumber, false), Player) && !Player.IsInactive;

        internal void Update(LateJoinProgressView view, string stage, int seconds)
        {
            Seen = true;
            Stage = stage;
            Seconds = seconds;
            string nickname = string.IsNullOrWhiteSpace(Player.NickName) ? view.text["unnamed"] : Player.NickName;
            name.text = $"{nickname} · #{Player.ActorNumber}";
            name.tooltip = name.text;
            string status = view.text.Format("midRunStageTime", view.text[stage], seconds);
            bool unconfirmed = stage == LateJoining.GameplayUnconfirmedStage;
            detail.text = !unconfirmed && seconds >= LoadingStatus.DelayedAfterSeconds
                ? view.text.Format("midRunDelayed", status) : status;
            detail.tooltip = unconfirmed ? view.text["midRunUnconfirmedHint"] : string.Empty;
            retry.style.display = view.lateJoining.CanRetry(Player) ? DisplayStyle.Flex : DisplayStyle.None;
            bool pending = view.loading.IsKickPending(Player);
            bool canKick = !pending && PlayerRoster.CanKick(Player);
            Kick.text = view.text[pending ? "loadKickPending" : "loadKick"];
            SetControlEnabled(Kick, canKick);
            if (!canKick)
                ConfirmationOverlay.Dismiss(Kick);
        }
    }
}
