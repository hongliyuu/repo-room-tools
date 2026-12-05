using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Logging;
using RoomTools.Features.Players;
using RoomTools.Game;
using RoomTools.Localization;
using RoomTools.UI.Controls;
using UnityEngine.UIElements;
using UpgradeChange = System.ValueTuple<string, string, int, int, int, int>;
using static RoomTools.UI.Controls.Buttons;
using static RoomTools.UI.Controls.Fields.DropdownFields;
using static RoomTools.UI.Controls.Fields.SliderFields;
using static RoomTools.UI.Controls.Fields.ToggleFields;
using static RoomTools.UI.Controls.ListControls;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.Features.Upgrades;

internal sealed partial class UpgradesPage : VisualElement
{
    private void RefreshTemporary()
    {
        refreshingTemporary = true;
        try
        {
            string? selectedId = temporarySelectedId;
            int selectedActor = temporarySelectedActor;
            PlayerRoster.ReadInto(temporaryPlayers);
            var names = temporaryPlayers.Select(player =>
                string.IsNullOrWhiteSpace(player.Name) ? text["unnamed"] : player.Name).ToList();
            if (names.Count == 0)
                names.Add(text["upgradeTemporaryNone"]);
            temporaryListNames = string.Join("\n", temporaryPlayers.Select(player =>
                $"{player.ActorNumber}={PlayerId(player)}={player.Name}"));
            int playerIndex = -1;
            if (selectedActor > 0)
                playerIndex = temporaryPlayers.FindIndex(player => player.ActorNumber == selectedActor);
            if (playerIndex < 0 && !string.IsNullOrEmpty(selectedId))
                playerIndex = temporaryPlayers.FindIndex(player => PlayerId(player) == selectedId);
            if (playerIndex < 0)
                playerIndex = temporaryPlayerIndex < temporaryPlayers.Count ? temporaryPlayerIndex : 0;
            if (playerIndex < 0)
                playerIndex = 0;
            if (!temporaryPlayer.choices.SequenceEqual(names))
                temporaryPlayer.choices = names;
            if (temporaryPlayer.value != names[playerIndex])
                temporaryPlayer.SetValueWithoutNotify(names[playerIndex]);
            temporaryPlayerIndex = playerIndex;
            PlayerSummary? player = playerIndex < temporaryPlayers.Count ? temporaryPlayers[playerIndex] : null;
            temporarySelectedActor = player?.ActorNumber ?? 0;
            temporarySelectedId = player is { } selected ? PlayerId(selected) : null;

            temporaryAttributeIndex = Math.Max(0, Math.Min(temporaryAttribute.index, TeamUpgrades.Attributes.Length - 1));
            var attribute = TeamUpgrades.Attributes[temporaryAttributeIndex];
            int maximum = attribute.Maximum;
            if (temporaryLevel.highValue != maximum)
                temporaryLevel.highValue = maximum;
            string? id = player is { } selectedPlayer ? PlayerId(selectedPlayer) : null;
            int current = string.IsNullOrEmpty(id) ? 0 : upgrades.ReadPlayerLevel(temporaryAttributeIndex, id);
            int? temporary = string.IsNullOrEmpty(id) ? null : upgrades.TemporaryLevel(temporaryAttributeIndex, id);
            int value = Math.Min(temporaryDraft ?? temporary ?? current, maximum);
            if (!temporaryDragging && temporaryLevel.value != value)
                temporaryLevel.SetValueWithoutNotify(value);
            temporaryLevelValue.text = temporaryLevel.value.ToString();
            bool ready = upgrades.CanEdit && player != null;
            SetControlEnabled(temporaryPlayer, upgrades.CanEdit);
            SetControlEnabled(temporaryAttribute, ready);
            SetControlEnabled(temporaryLevel, ready);
            SetControlEnabled(temporaryApply, ready);
            SetControlEnabled(temporaryClearAll, upgrades.CanEdit && upgrades.TemporaryEntries.Any());
            RefreshTemporaryList();
        }
        finally
        {
            refreshingTemporary = false;
        }
    }

    private static string? PlayerId(PlayerSummary player)
    {
        var avatar = PlayerRoster.ResolveAvatar(player);
        return avatar ? SemiFunc.PlayerGetSteamID(avatar) : null;
    }

    private void RefreshTemporaryList()
    {
        var entries = upgrades.TemporaryEntries.OrderBy(entry => entry.Id, StringComparer.Ordinal)
            .ThenBy(entry => entry.Index).ToArray();
        bool editable = upgrades.CanEdit;
        // 列表每帧刷新时只在临时项、玩家名或权限变化时重建，避免按钮焦点和布局抖动。
        if (temporaryList.childCount > 0 && editable == temporaryListEditable
            && temporaryListNames == temporaryListNameCache
            && entries.SequenceEqual(temporaryListEntries))
            return;
        temporaryListEntries.Clear();
        temporaryListEntries.AddRange(entries);
        temporaryListEditable = editable;
        temporaryListNameCache = temporaryListNames;
        temporaryList.Clear();
        if (entries.Length == 0)
        {
            temporaryList.Add(MakeLabel(text["upgradeTemporaryNone"], SmallText, Muted));
            return;
        }
        foreach (var entry in entries)
        {
            string name = temporaryPlayers.FirstOrDefault(player => PlayerId(player) == entry.Id).Name;
            if (string.IsNullOrWhiteSpace(name))
                name = entry.Id;
            string attribute = entry.Index >= 0 && entry.Index < TeamUpgrades.Attributes.Length
                ? text["upgrade" + TeamUpgrades.Attributes[entry.Index].Name] : entry.Index.ToString();
            var row = MakeActionRow();
            row.style.paddingTop = row.style.paddingBottom = 3;
            var label = MakeLabel($"{name} · {attribute}: {entry.Level}", SmallText, Ink);
            label.style.flexGrow = 1;
            label.style.whiteSpace = WhiteSpace.Normal;
            row.Add(label);
            var clear = MakeButton(text["upgradeTemporaryClear"], () =>
            {
                if (RoomAdmins.Instance is { } admins && admins.CanRequest)
                    notify(text[admins.SendTemporaryClear(entry.Id, entry.Index)], true);
                else
                    upgrades.ClearTemporary(entry.Id, entry.Index);
                RefreshTemporary();
            });
            SetControlEnabled(clear, editable);
            row.Add(clear);
            temporaryList.Add(row);
        }
    }

    private void ApplyTemporary()
    {
        if (!TrySelectedTemporary(out var player))
            return;
        if (RoomAdmins.Instance is { } admins && admins.CanRequest)
        {
            string? id = PlayerId(player);
            if (string.IsNullOrEmpty(id))
            {
                notify(text["upgradeTemporaryUnavailable"], false);
                return;
            }
            string sent = admins.SendTemporary(id, temporaryAttributeIndex, temporaryLevel.value);
            notify(text[sent], sent == "adminRequestSent");
            return;
        }
        var avatar = PlayerRoster.ResolveAvatar(player);
        if (!avatar)
        {
            notify(text["upgradeTemporaryUnavailable"], false);
            return;
        }
        bool applied = upgrades.SetTemporary(avatar, temporaryAttributeIndex, temporaryLevel.value);
        if (applied)
            temporaryDraft = null;
        RefreshTemporary();
        notify(text[applied ? "upgradeTemporaryApplied" : "upgradeApplyFailed"], applied);
    }

    private void ClearAllTemporary()
    {
        if (RoomAdmins.Instance is { } admins && admins.CanRequest)
        {
            string sent = admins.SendTemporaryClear(string.Empty, -1);
            notify(text[sent], sent == "adminRequestSent");
            return;
        }
        bool cleared = upgrades.ClearAllTemporary();
        if (cleared)
            temporaryDraft = null;
        RefreshTemporary();
        notify(text[cleared ? "upgradeTemporaryClearedAll" : "upgradeApplyFailed"], cleared);
    }

    private bool TrySelectedTemporary(out PlayerSummary player)
    {
        if (temporaryPlayerIndex >= 0 && temporaryPlayerIndex < temporaryPlayers.Count)
        {
            player = temporaryPlayers[temporaryPlayerIndex];
            return true;
        }
        player = default;
        return false;
    }

}
