using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using BepInEx.Logging;
using RoomTools.Game;
using RoomTools.Localization;
using RoomTools.UI.Controls;
using UnityEngine.UIElements;
using static RoomTools.UI.Controls.Buttons;
using static RoomTools.UI.Controls.Fields.DropdownFields;
using static RoomTools.UI.Controls.ListControls;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.Features.Saves;

internal sealed class SavesPage : VisualElement
{
    private readonly UiText text;
    private readonly ManualLogSource logger;
    private readonly RoomActivity activity;
    private readonly Label status;
    private readonly Label protection;
    private readonly bool protectionInstalled;
    private readonly ListView table;
    private readonly List<SaveRow> slots = new();
    private readonly Button refresh;
    private readonly Label selection;
    private readonly VisualElement saveActions;
    private readonly InlineConfirmation confirmation;
    private readonly Button delete;
    private readonly Label confirmPrompt;
    private readonly Button load;
    private readonly Label manageHint;
    private readonly Action closeWindow;
    private SaveRow? selected;

    internal SavesPage(UiText text, ManualLogSource logger, RoomActivity activity, Action closeWindow, bool protectionInstalled)
    {
        this.text = text;
        this.logger = logger;
        this.activity = activity;
        this.closeWindow = closeWindow;
        this.protectionInstalled = protectionInstalled;
        confirmation = new InlineConfirmation(text["cancel"]);
        style.flexGrow = 1;
        style.minHeight = 0;

        var toolbar = MakeActionRow();
        toolbar.style.justifyContent = Justify.SpaceBetween;
        toolbar.style.marginBottom = 8;
        toolbar.style.flexShrink = 0;
        Add(toolbar);
        refresh = MakeButton(text["refreshSaves"], ReadSaves);
        toolbar.Add(refresh);
        protection = MakeLabel(text[protectionInstalled ? "saveProtectionOn" : "saveProtectionUnavailable"],
            SmallText, protectionInstalled ? Muted : Danger);
        protection.style.whiteSpace = WhiteSpace.Normal;
        toolbar.Add(protection);

        status = MakeLabel(string.Empty, BodyText, Muted);
        status.style.whiteSpace = WhiteSpace.Normal;
        status.style.marginBottom = 8;
        status.style.display = DisplayStyle.None;
        Add(status);

        var frame = new VisualElement();
        frame.style.minHeight = 72;
        frame.style.backgroundColor = Surface;
        frame.style.overflow = Overflow.Hidden;
        Round(frame, 8);
        Outline(frame);
        Add(frame);

        var header = MakeRow(header: true);
        header.Q<Label>("name").text = text["saveNameColumn"];
        header.Q<Label>("level").text = text["saveLevelColumn"];
        header.Q<Label>("date").text = text["saveDateColumn"];
        header.Q<Label>("backups").text = text["saveBackupsColumn"];
        frame.Add(header);

        table = new ListView(slots, 38, () => MakeRow(header: false), BindRow)
        {
            selectionType = SelectionType.Single,
            virtualizationMethod = CollectionVirtualizationMethod.FixedHeight,
        };
        table.style.height = 38;
        table.style.minHeight = 38;
        table.style.flexShrink = 1;
        frame.Add(table);
        StyleListView(table);
        table.Q<ScrollView>().contentViewport.RegisterCallback<GeometryChangedEvent>(evt =>
        {
            if (evt.newRect.width > 0)
                header.style.width = evt.newRect.width;
        });
        var actions = MakeActionRow();
        actions.style.justifyContent = Justify.SpaceBetween;
        actions.style.marginTop = 8;
        actions.style.minHeight = 34;
        Add(actions);
        selection = MakeLabel(text["selectSave"], BodyText, Muted);
        Truncate(selection);
        selection.style.flexShrink = 0;
        selection.style.maxWidth = Length.Percent(100);
        selection.style.paddingRight = 12;
        selection.style.marginBottom = 4;
        actions.Add(selection);
        manageHint = MakeLabel(text["saveMainMenuOnly"], BodyText, Muted);
        manageHint.style.whiteSpace = WhiteSpace.Normal;
        Add(manageHint);
        saveActions = MakeActionRow();
        saveActions.style.maxWidth = Length.Percent(100);
        actions.Add(saveActions);
        var mode = MakeDropdown(new List<string> { text["soloMode"], text["hostMode"] },
            SemiFunc.MainMenuIsMultiplayer() ? 1 : 0, 106);
        mode.style.marginRight = 6;
        mode.style.marginBottom = 4;
        saveActions.Add(mode);
        load = AddAction("loadSave", () => LoadSave(mode.index == 1), ButtonTone.Primary);
        delete = AddAction("deleteSave", AskDelete, ButtonTone.Destructive);

        confirmPrompt = MakeLabel(string.Empty, BodyText, Muted);
        confirmPrompt.style.whiteSpace = WhiteSpace.Normal;
        confirmPrompt.style.display = DisplayStyle.None;
        Add(confirmPrompt);
        ResetConfirmation();
        RefreshSelection();
        table.selectionChanged += _ =>
        {
            selected = table.selectedItem as SaveRow;
            ResetConfirmation();
            RefreshSelection();
            table.RefreshItems();
        };
        RegisterCallback<AttachToPanelEvent>(_ => ReadSaves());
        RegisterCallback<DetachFromPanelEvent>(_ => ResetConfirmation());

        Button AddAction(string key, Action run, ButtonTone tone)
        {
            var button = MakeButton(text[key], run, tone);
            button.style.marginRight = 6;
            button.style.marginBottom = 4;
            saveActions.Add(button);
            return button;
        }
    }

    private static VisualElement MakeRow(bool header)
    {
        var row = new VisualElement();
        row.style.flexDirection = FlexDirection.Row;
        row.style.alignItems = Align.Center;
        row.style.height = header ? 34 : 38;
        row.style.flexShrink = 0;
        row.style.overflow = Overflow.Hidden;
        row.style.paddingLeft = row.style.paddingRight = 12;
        row.style.borderBottomWidth = 1;
        row.style.borderBottomColor = Divider;
        row.style.backgroundColor = header ? SidebarBackground : Surface;

        var name = new VisualElement();
        name.style.flexGrow = 1;
        name.style.flexShrink = 1;
        name.style.flexBasis = 0;
        name.style.minWidth = 0;
        name.style.marginRight = 10;
        name.Add(MakeCell("name", header ? SmallText : BodyText, header ? Muted : Ink));
        if (!header)
            name.Add(MakeCell("slot", SmallText, Muted));
        row.Add(name);
        AddColumn("level", 13, 60);
        AddColumn("date", 31, 152);
        AddColumn("backups", 16, 70);
        return row;

        void AddColumn(string key, int percent, int maxWidth)
        {
            var cell = MakeCell(key, SmallText, Muted);
            cell.style.width = Length.Percent(percent);
            cell.style.maxWidth = maxWidth;
            cell.style.flexShrink = 0;
            row.Add(cell);
        }
    }

    private static Label MakeCell(string key, int size, UnityEngine.Color color)
    {
        var cell = MakeLabel(string.Empty, size, color);
        cell.name = key;
        cell.style.height = size + 5;
        cell.style.flexShrink = 0;
        cell.style.whiteSpace = WhiteSpace.NoWrap;
        cell.style.overflow = Overflow.Hidden;
        cell.style.textOverflow = TextOverflow.Ellipsis;
        cell.style.unityTextAlign = UnityEngine.TextAnchor.MiddleLeft;
        return cell;
    }

    private void BindRow(VisualElement row, int index)
    {
        var save = slots[index];
        row.tooltip = save.Folder;
        row.style.backgroundColor = save == selected || save.Active ? AccentBackground : index % 2 == 0 ? Surface : WindowBackground;
        row.Q<Label>("name").text = save.Active ? $"{save.Team} · {text["activeSave"]}" : save.Team;
        row.Q<Label>("slot").text = save.Valid ? ShortSlotName(save.Folder) : text["invalidSave"];
        row.Q<Label>("level").text = save.Level;
        row.Q<Label>("date").text = save.Date;
        row.Q<Label>("backups").text = save.Backups.ToString(CultureInfo.CurrentCulture);
    }

    private static string ShortSlotName(string folder)
    {
        const string prefix = "REPO_SAVE_";
        return folder.StartsWith(prefix, StringComparison.Ordinal) ? folder.Substring(prefix.Length) : folder;
    }

    private void ReadSaves() => ReadSaves(null);

    private async void ReadSaves(string? operationResult)
    {
        if (!refresh.enabledSelf)
            return;
        var stats = StatsManager.instance;
        if (!stats)
        {
            ReplaceSlots(Array.Empty<SaveRow>());
            ShowStatus("savesUnavailable");
            return;
        }

        refresh.SetEnabled(false);
        RefreshSelection();
        ShowStatus("readingSaves");
        try
        {
            var folders = await stats.SaveFileGetAllAsync();
            if (!stats || stats != StatsManager.instance)
            {
                ReplaceSlots(Array.Empty<SaveRow>());
                ShowStatus("savesUnavailable");
                return;
            }

            var active = RunManager.instance && !AtMainMenu()
                && (!GameManager.Multiplayer() || RoomControls.HostRoom != null)
                ? SaveProtectionPatch.ActiveSlot(stats) : null;
            if (protectionInstalled)
                protection.text = !string.IsNullOrEmpty(active) && !folders.Exists(folder => folder.name == active && folder.isValid)
                    ? text["saveCheckpointPending"] : text["saveProtectionOn"];
            var loaded = new List<SaveRow>(folders.Count);
            foreach (var folder in folders)
            {
                bool isActive = string.Equals(active, folder.name, StringComparison.Ordinal);
                var backups = folder.backups ?? new List<string>();
                try
                {
                    string team = folder.isValid ? stats.SaveFileGetTeamName(folder.name, string.Empty) : string.Empty;
                    string level = folder.isValid ? stats.SaveFileGetRunLevel(folder.name, string.Empty) : "—";
                    string date = folder.isValid ? stats.SaveFileGetDateAndTime(folder.name, string.Empty) : "—";
                    loaded.Add(new SaveRow(folder.name, string.IsNullOrWhiteSpace(team) ? ShortSlotName(folder.name) : team,
                        level, date, backups, isActive, folder.isValid));
                }
                catch (Exception error)
                {
                    logger.LogWarning($"Reading metadata for {folder.name} failed: {error}");
                    loaded.Add(new SaveRow(folder.name, ShortSlotName(folder.name), "—", "—", backups, isActive, false));
                }
            }
            ReplaceSlots(loaded);
            if (operationResult == null)
                ShowStatus(slots.Count == 0 ? "noSaves" : null);
            else
                ShowMessage(operationResult);
        }
        catch (Exception error)
        {
            ShowStatus("saveReadFailed");
            logger.LogWarning($"Reading save slots failed: {error}");
        }
        finally
        {
            refresh.SetEnabled(true);
            RefreshSelection();
        }
    }

    private void ReplaceSlots(IReadOnlyList<SaveRow> latest)
    {
        string? folder = selected?.Folder;
        slots.Clear();
        slots.AddRange(latest);
        int index = slots.FindIndex(save => save.Folder == folder);
        selected = index >= 0 ? slots[index] : null;
        table.SetSelectionWithoutNotify(index >= 0 ? new[] { index } : Array.Empty<int>());
        table.style.height = Math.Max(1, Math.Min(8, slots.Count)) * 38;
        table.RefreshItems();
        ResetConfirmation();
        RefreshSelection();
    }

    internal void ResetConfirmation() => confirmation.Reset();

    private static bool AtMainMenu() => RunManager.instance && RunManager.instance.levelCurrent
        && RunManager.instance.levelCurrent == RunManager.instance.levelMainMenu
        && NativeMenu.GetCurrentPage() is { menuPageIndex: MenuPageIndex.Main } page && page.isActiveAndEnabled;

    private bool CanManage(SaveRow save) => refresh.enabledSelf && !save.Active && AtMainMenu();

    private void RefreshSelection()
    {
        selection.text = selected == null ? text["selectSave"] : selected.Team;
        bool canManage = selected != null && CanManage(selected);
        SetControlEnabled(saveActions, canManage);
        if (!canManage)
            ResetConfirmation();
        manageHint.style.display = selected != null && !AtMainMenu() ? DisplayStyle.Flex : DisplayStyle.None;
        SetControlEnabled(load, selected?.Valid == true);
    }

    private void AskDelete()
    {
        if (confirmation.TryConfirm(delete))
            return;
        if (selected is not { } save || !CanManage(save))
            return;
        confirmation.Arm(delete, text["confirmDeleteSave"], RemoveSave, confirmPrompt,
            text.Format("deleteSavePrompt", $"{save.Team} · {ShortSlotName(save.Folder)}"));
    }

    private void LoadSave(bool multiplayer)
    {
        if (selected is not { Valid: true } save || !CanManage(save))
            return;
        ResetConfirmation();
        bool loaded = false;
        try
        {
            var directory = SaveFiles.SlotDirectory(UnityEngine.Application.persistentDataPath, save.Folder);
            if (!File.Exists(Path.Combine(directory, save.Folder + ".es3")))
                throw new FileNotFoundException("The selected save is no longer available.");
            closeWindow();
            var backups = new List<string>(save.BackupNames);
            if (multiplayer)
                SemiFunc.MenuActionHostGame(save.Folder, backups);
            else
                SemiFunc.MenuActionSingleplayerGame(save.Folder, backups);
            loaded = StatsManager.instance && SaveProtectionPatch.ActiveSlot(StatsManager.instance) == save.Folder;
        }
        catch (Exception error)
        {
            ShowSaveError(error);
        }
        activity.AddSaveAction("activityLoadSave", loaded, SaveTarget(save), multiplayer ? "hostMode" : "soloMode");
    }

    private void RemoveSave()
    {
        ResetConfirmation();
        if (selected is not { } save || !CanManage(save))
            return;
        bool removed = false;
        try
        {
            SaveFiles.RemoveFromGame(UnityEngine.Application.persistentDataPath, save.Folder);
            removed = true;
            ReadSaves(text["saveRemoved"]);
        }
        catch (Exception error)
        {
            ShowSaveError(error);
        }
        activity.AddSaveAction("deleteSave", removed, SaveTarget(save));
    }

    private static string SaveTarget(SaveRow save) =>
        save.Team == ShortSlotName(save.Folder) ? save.Folder : $"{save.Team} · {save.Folder}";

    private void ShowSaveError(Exception error)
    {
        logger.LogWarning($"Save operation failed: {error}");
        ShowStatus("saveActionFailed");
    }

    private void ShowStatus(string? key) => ShowMessage(key == null ? string.Empty : text[key]);

    private void ShowMessage(string message)
    {
        status.text = message;
        status.style.display = message.Length == 0 ? DisplayStyle.None : DisplayStyle.Flex;
    }

    private sealed class SaveRow
    {
        internal SaveRow(string folder, string team, string level, string date, List<string> backups, bool active, bool valid)
        {
            Folder = folder;
            Team = team;
            Level = level;
            Date = date;
            BackupNames = backups;
            Active = active;
            Valid = valid;
        }

        internal string Folder { get; }
        internal string Team { get; }
        internal string Level { get; }
        internal string Date { get; }
        internal List<string> BackupNames { get; }
        internal int Backups => BackupNames.Count;
        internal bool Active { get; }
        internal bool Valid { get; }
    }
}
