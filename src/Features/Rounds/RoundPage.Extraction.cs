using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Logging;
using Photon.Pun;
using RoomTools.Game;
using RoomTools.Localization;
using RoomTools.UI.Controls;
using UnityEngine.UIElements;
using static RoomTools.UI.Controls.Buttons;
using static RoomTools.UI.Controls.Fields.DropdownFields;
using static RoomTools.UI.Controls.Fields.ToggleFields;
using static RoomTools.UI.Controls.ListControls;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.Features.Rounds;

internal sealed partial class RoundPage
{
    private void RefreshManualExtraction()
    {
        string? blocked = manualExtraction.BlockReason;
        SetControlEnabled(manualExtractionToggle, blocked == null);
        SetSwitchValue(manualExtractionToggle, RoomStateSync.Read(manualExtraction.Enabled));
        manualExtractionToggle.tooltip = text[blocked ?? "manualExtractionHelp"];
        SetControlEnabled(unlimitedBoxesToggle, manualExtraction.CanConfigureBoxLimit);
        SetSwitchValue(unlimitedBoxesToggle, RoomStateSync.Read(manualExtraction.UnlimitedSpawnedBoxes));
        unlimitedBoxesToggle.tooltip = text["unlimitedBoxesHint"];
    }

    // 点位名称和状态从固定列起点读起，窄窗把操作整组移到下一行。
    private void RenderPoints()
    {
        extractionRows.Clear();
        int completed = displayedPoints.Count(point => point.Status == "extractionComplete");
        extractionProgress.text = displayedPoints.Count == 0 ? string.Empty
            : text.Format("extractionCount", completed, displayedPoints.Count);
        if (displayedPoints.Count == 0)
        {
            extractionRows.Add(MakeLabel(text["noExtractionPoints"], BodyText, Muted));
            return;
        }

        for (int index = 0; index < displayedPoints.Count; index++)
        {
            var (point, status, canFinish, canCancel) = displayedPoints[index];
            int number = index + 1;
            string name = text.Format("extractionPointNumber", number);
            var row = MakeActionRow();
            StyleObjectListRow(row);
            if (status == "extractionActive")
                row.style.backgroundColor = AccentBackground;
            var identity = MakeActionRow();
            identity.style.flexWrap = Wrap.NoWrap;
            identity.style.width = ExtractionNameWidth + ExtractionStatusWidth;
            identity.style.flexGrow = 1;
            identity.style.flexShrink = 0;
            identity.style.maxWidth = Length.Percent(100);
            var pointName = MakeLabel(name, BodyText, Ink);
            pointName.style.width = ExtractionNameWidth;
            pointName.style.paddingRight = 8;
            pointName.tooltip = name;
            Truncate(pointName);
            identity.Add(pointName);
            var statusCell = new VisualElement();
            statusCell.style.width = ExtractionStatusWidth;
            statusCell.style.minWidth = 0;
            statusCell.style.paddingRight = 8;
            statusCell.style.alignItems = Align.FlexStart;
            var badge = MakeStatusBadge();
            badge.text = text[status];
            statusCell.tooltip = badge.text;
            (badge.style.color, badge.style.backgroundColor) = status switch
            {
                "extractionComplete" => (Positive, PositiveBackground),
                "extractionActive" => (Accent, Surface),
                "extractionWarning" or "extractionSuccess" or "extractionProcessing" => (Warning, WarningBackground),
                _ => (Muted, SidebarBackground)
            };
            statusCell.Add(badge);
            identity.Add(statusCell);
            row.Add(identity);
            extractionRows.Add(row);

            Button? action = null;
            if (status is "extractionAvailable" or "extractionLocked")
            {
                action = MakeButton(text["openExtraction"], () =>
                    ApplyExtraction("openExtraction", () => RoundControls.TryOpenExtraction(point), "extractionRequested", number, point), Surface, Ink);
                SetControlEnabled(action, status == "extractionAvailable" && canOpenPoints);
            }
            else if (canCancel || status is "extractionWarning" or "extractionSuccess")
            {
                action = MakeButton(text["cancelExtraction"], () =>
                    ApplyExtraction("cancelExtraction", () => RoundControls.TryCancelExtraction(point), "cancelExtractionRequested", number, point), Surface, Ink);
                SetControlEnabled(action, canCancel || RoomAdmins.CanAdminRequest);
            }
            else if (status == "extractionActive")
            {
                var finish = MakeButton(text["finishExtraction"], null, ButtonTone.Caution);
                finish.clicked += () => ConfirmationOverlay.Show(finish, text["confirmFinishExtraction"],
                    () => ApplyExtraction("finishExtraction", () => RoundControls.TryFinishExtraction(point), "finishExtractionRequested", number, point),
                    text.Format("finishExtractionPrompt", name), caution: true);
                SetControlEnabled(finish, canFinish || RoomAdmins.CanAdminRequest);
                action = finish;
            }
            var actions = MakeActionRow();
            actions.style.width = 244;
            actions.style.flexShrink = 0;
            actions.style.maxWidth = Length.Percent(100);
            var teleport = MakeButton(text["teleportToExtraction"], () =>
            {
                string result = PlayerRoster.MoveToExtraction(point);
                notify(text[result], result == "playerMoveSent");
            }, Surface, Ink);
            teleport.style.width = 84;
            teleport.style.marginLeft = 0;
            teleport.style.marginRight = 6;
            SetControlEnabled(teleport, canTeleportToPoints && point.isActiveAndEnabled && point.ramp);
            actions.Add(teleport);
            if (action != null)
            {
                action.style.width = 146;
                action.style.marginLeft = action.style.marginRight = 0;
                actions.Add(action);
            }
            row.Add(actions);
        }
    }

    private void ApplyExtraction(string operation, Func<bool> action, string success, int number, ExtractionPoint point)
    {
        if (RoomAdmins.Instance is { } admins && admins.CanRequest
            && point.TryGetComponent<PhotonView>(out var view) && view.ViewID != 0)
        {
            var roundAction = operation switch
            {
                "openExtraction" => RoomAdmins.RoundAction.OpenExtraction,
                "cancelExtraction" => RoomAdmins.RoundAction.CancelExtraction,
                _ => RoomAdmins.RoundAction.FinishExtraction
            };
            string sent = admins.SendRound(roundAction, view.ViewID);
            notify(text[sent], sent == "adminRequestSent");
            return;
        }
        var map = RunManager.instance ? RunManager.instance.levelCurrent : null;
        bool accepted = Apply(operation, action, success);
        activity.AddRoundAction(operation, accepted, map, "roomLevel", number);
        Refresh();
    }

}
