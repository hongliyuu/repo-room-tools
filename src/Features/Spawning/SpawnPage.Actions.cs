using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Logging;
using RoomTools.Features.Players;
using RoomTools.Game;
using RoomTools.Localization;
using RoomTools.UI.Controls;
using UnityEngine;
using UnityEngine.UIElements;
using static RoomTools.UI.Controls.Buttons;
using static RoomTools.UI.Controls.Fields.SliderFields;
using static RoomTools.UI.Controls.SearchFilters;
using static RoomTools.UI.Controls.Fields.DropdownFields;
using static RoomTools.UI.Controls.ListControls;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.Features.Spawning;

internal sealed partial class SpawnPage
{
    private void RefreshTeammates()
    {
        PlayerRoster.ReadInto(roster);
        var present = roster.Where(player => !player.IsHost && player.Life == PlayerLife.Alive && player.AvatarId != 0)
            .OrderBy(player => player.ActorNumber).ToArray();
        if (teammates.Select(PlayerChoice).SequenceEqual(present.Select(PlayerChoice))
            && teammates.Select(player => player.AvatarId).SequenceEqual(present.Select(player => player.AvatarId)))
            return;

        var previous = SelectedTeammate;
        teammates = present;
        teammate.choices = new[] { text["spawnChooseTeammate"] }.Concat(teammates.Select(PlayerChoice)).ToList();
        int index = previous is { } selected ? Array.FindIndex(teammates,
            player => player.ActorNumber == selected.ActorNumber && player.AvatarId == selected.AvatarId) : -1;
        teammate.SetValueWithoutNotify(teammate.choices[index + 1]);

        static string PlayerChoice(PlayerSummary player) => $"{player.Name} · #{player.ActorNumber}";
    }

    private PlayerSummary? SelectedTeammate => (uint)(teammate.index - 1) < (uint)teammates.Length
        ? teammates[teammate.index - 1] : null;

    private void RefreshControls()
    {
        var destination = (SceneSpawning.Destination)location.index;
        string? blocked = SceneSpawning.BlockReason(kind);
        bool canEdit = blocked == null;
        bool useTeammate = destination == SceneSpawning.Destination.Teammate;
        teammate.style.display = useTeammate ? DisplayStyle.Flex : DisplayStyle.None;
        SetControlEnabled(teammate, canEdit && teammates.Length > 0);
        SetControlEnabled(quantity, canEdit);
        SetControlEnabled(location, canEdit);
        SetControlEnabled(enemyVariant, canEdit);
        chosen.text = chosen.tooltip = (uint)list.selectedIndex >= (uint)matches.Count ? text["spawnChoose"]
            : matches[list.selectedIndex].Name;
        if (canEdit && useTeammate && teammates.Length == 0)
            blocked = "spawnNoTeammate";
        else if (canEdit && useTeammate && SelectedTeammate == null)
            blocked = "spawnChooseTeammate";
        else if (canEdit && SceneSpawning.FindAnchor(kind, destination, SelectedTeammate) == null)
            blocked = "spawnLocationUnavailable";
        SetControlEnabled(spawn, blocked == null && selection != null);
        spawn.tooltip = text[blocked ?? (selection == null ? "spawnChoose" : "spawn")];
        // 商店生成物走原版结算；买下的装备会在下一关卡车按购买记录重建，贵重物则按货值结算。
        string hint = blocked != null ? text[blocked]
            : SemiFunc.RunIsShop() && kind != SpawnCatalog.Kind.Enemies ? text["spawnShopCarryHint"] : string.Empty;
        status.text = status.tooltip = hint;
        status.style.display = hint.Length == 0 ? DisplayStyle.None : DisplayStyle.Flex;
    }

    private void Run()
    {
        if (selection is not { } entry)
            return;

        if (RoomAdmins.Instance is { } admins && admins.CanRequest)
        {
            string path = entry.Prefabs.FirstOrDefault()?.ResourcePath ?? string.Empty;
            string sent = admins.SendSpawn((int)entry.Kind, entry.Name, path, quantity.value, location.index,
                SelectedTeammate?.ActorNumber ?? 0);
            notify(text[sent], sent == "adminRequestSent");
            return;
        }

        var (created, error) = SceneSpawning.Spawn(entry, quantity.value, (SceneSpawning.Destination)location.index,
            SelectedTeammate, logger);
        if (created > 0)
            logger.LogInfo($"Spawned {created}/{quantity.value} of {entry.Name} ({entry.Kind}) at {location.index}.");
        string result = error == null ? string.Format(text["spawnCreated"], created, chosen.text)
            : created == 0 ? text[error] : string.Format(text["spawnPartial"], created, quantity.value, text[error]);
        notify(result, error == null);
    }
}
