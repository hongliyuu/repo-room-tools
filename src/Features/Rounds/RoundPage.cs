using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Logging;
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

internal sealed class RoundPage : VisualElement
{
    private readonly UiText text;
    private readonly ManualLogSource logger;
    private readonly ShopPage shop;
    private readonly Label currentLevel;
    private readonly Label extractionProgress;
    private readonly Toggle manualExtractionToggle;
    private readonly ManualExtraction manualExtraction;
    private readonly RoomActivity activity;
    private readonly Action<string, bool> notify;
    private readonly VisualElement extractionRows;
    private readonly Label currentMap;
    private readonly DropdownField mapPicker;
    private readonly Button changeMap;
    private readonly InlineConfirmation confirmation;
    private readonly Label feedback;
    private readonly List<(ExtractionPoint Point, string Status, bool CanFinish, bool CanCancel)> points = new();
    private readonly List<(ExtractionPoint Point, string Status, bool CanFinish, bool CanCancel)> displayedPoints = new();
    private readonly List<(Button Button, Func<bool> Available)> transitionButtons = new();
    private Level? transitionOrigin;
    private Func<bool>? transitionAvailable;
    private readonly List<Level> selectableMaps = new();
    private ExtractionPoint? pendingExtraction;
    private bool canOpenPoints;
    private bool canTeleportToPoints;
    internal PageTabs Tabs { get; }

    internal RoundPage(UiText text, ManualLogSource logger, ShopPage shop, ManualExtraction manualExtraction,
        RoomActivity activity, Action<string, bool> notify)
    {
        this.text = text;
        this.logger = logger;
        this.shop = shop;
        this.manualExtraction = manualExtraction;
        this.activity = activity;
        this.notify = notify;
        confirmation = new InlineConfirmation(text["cancel"]);
        style.flexGrow = 1;
        style.minHeight = 0;
        var scroll = MakeScrollView(page: true);
        var extractionScroll = MakeScrollView(page: true);

        var actions = MakeCard();
        actions.style.flexShrink = 0;
        actions.style.paddingTop = actions.style.paddingBottom = 2;
        scroll.Add(actions);
        var currentRow = MakeControlRow(actions, text["currentMap"], first: true);
        currentMap = MakeLabel("—", BodyText, Muted);
        currentMap.style.whiteSpace = WhiteSpace.Normal;
        currentRow.Add(currentMap);
        var levelRow = MakeControlRow(actions, text["roundCompleted"]);
        currentLevel = MakeLabel("—", BodyText, Muted);
        levelRow.Add(currentLevel);
        var mapRow = MakeControlRow(actions, text["selectMap"]);
        mapRow.style.flexDirection = FlexDirection.Column;
        mapRow.style.alignItems = Align.FlexStart;
        mapRow.style.paddingTop = 8;
        mapRow[0].style.marginBottom = 6;
        var mapActions = MakeActionRow();
        mapActions.style.width = Length.Percent(100);
        mapActions.style.flexShrink = 0;
        mapActions.style.maxWidth = Length.Percent(100);
        mapRow.Add(mapActions);
        mapPicker = MakeDropdown(new List<string> { text["noMaps"] }, 0, 194);
        mapPicker.style.marginRight = 6;
        mapPicker.style.marginBottom = 4;
        mapActions.Add(mapPicker);
        var mapPrompt = MakePrompt();
        changeMap = MakeButton(text["changeMap"], () => AskForMap(mapPrompt), ButtonTone.Caution);
        changeMap.style.marginBottom = 4;
        mapActions.Add(changeMap);
        actions.Add(mapPrompt);
        mapPicker.RegisterValueChangedCallback(_ => ResetConfirmation());
        var operations = MakeActionRow();
        operations.style.marginTop = 6;
        operations.style.marginBottom = 8;
        actions.Add(operations);
        var operationsPrompt = MakePrompt();
        actions.Add(operationsPrompt);
        AddTransition("returnShop", "confirmReturnShop", "shopConfirmPrompt", () => RoundControls.CanGoToShop, RoundControls.TryGoToShop, "roomShop");
        AddTransition("roundRestart", "confirmRoundRestart", "roundRestartPrompt", () => RoundControls.CanRestart, RoundControls.TryRestart, "roomLevel");
        AddTransition("roundSkip", "confirmRoundSkip", "roundSkipPrompt", () => RoundControls.CanSkip, RoundControls.TrySkip, "roomShop");
        AddTransition("roundReturnLobby", "confirmReturnLobby", "roundReturnLobbyPrompt", () => RoundControls.CanReturnToLobby, RoundControls.TryReturnToLobby, "roomLobby");

        var extraction = MakeCard();
        extractionScroll.Add(extraction);
        var toolbar = MakeActionRow();
        toolbar.style.justifyContent = Justify.SpaceBetween;
        var heading = MakeHeading(text["extractionPoints"]);
        heading.style.marginBottom = 0;
        toolbar.Add(heading);
        extractionProgress = MakeLabel(string.Empty, BodyText, Muted);
        toolbar.Add(extractionProgress);
        extraction.Add(toolbar);
        var manualRow = MakeActionRow();
        manualRow.style.marginTop = 8;
        extraction.Add(manualRow);
        manualExtractionToggle = MakeCheckbox(text["manualExtraction"], enabled =>
        {
            if (manualExtraction.BlockReason == null)
                manualExtraction.Enabled.Value = enabled;
            RefreshManualExtraction();
        });
        manualRow.Add(manualExtractionToggle);
        RefreshManualExtraction();
        extractionRows = new VisualElement();
        extractionRows.style.marginTop = 8;
        extraction.Add(extractionRows);

        feedback = MakeLabel(string.Empty, BodyText, Muted);
        feedback.style.whiteSpace = WhiteSpace.Normal;
        feedback.style.display = DisplayStyle.None;
        Tabs = new PageTabs(text["round"], (text["roomLevel"], scroll), (text["extractionPoints"], extractionScroll),
            (text["roomShop"], shop));
        Add(Tabs);
        Add(feedback);
        scroll.RegisterCallback<DetachFromPanelEvent>(_ => ResetConfirmation());
        extractionScroll.RegisterCallback<DetachFromPanelEvent>(_ => ResetConfirmation());
        RegisterCallback<AttachToPanelEvent>(_ => Refresh());
        ResetConfirmation();
        RenderPoints();

        void AddTransition(string caption, string confirmCaption, string prompt, Func<bool> available,
            Func<Level, bool> execute, string destination)
        {
            var button = MakeButton(text[caption], null, ButtonTone.Caution);
            button.clicked += () => AskForTransition(button, text[confirmCaption], operationsPrompt, text[prompt],
                available, execute, caption, destination);
            button.style.marginRight = 6;
            button.style.marginBottom = 4;
            transitionButtons.Add((button, available));
            operations.Add(button);
        }
    }

    private static Label MakePrompt()
    {
        var label = MakeLabel(string.Empty, BodyText, Warning);
        label.style.whiteSpace = WhiteSpace.Normal;
        label.style.marginBottom = 8;
        label.style.display = DisplayStyle.None;
        return label;
    }

    internal void Refresh()
    {
        int? actual = RoundControls.Currency;
        if (shop.panel != null)
            shop.Refresh();
        foreach (var (button, canExecute) in transitionButtons)
            SetControlEnabled(button, canExecute());
        var run = RunManager.instance;
        var current = run ? run.levelCurrent : null;
        currentLevel.text = actual.HasValue && run ? $"{run.levelsCompleted}" : "—";
        string phase = RoomControls.PhaseKey();
        currentMap.text = phase == "roomLevel" && current ? MapName(current) : text[phase];
        bool canChange = RoundControls.CanChooseMap;
        var available = run && run.levels != null ? run.levels.Where(level => level && !string.IsNullOrEmpty(level.name))
            .Distinct().OrderBy(MapName).ToArray() : Array.Empty<Level>();
        if (!selectableMaps.SequenceEqual(available))
        {
            bool hadSelection = mapPicker.index >= 0 && mapPicker.index < selectableMaps.Count;
            var selection = hadSelection ? selectableMaps[mapPicker.index] : current;
            selectableMaps.Clear();
            selectableMaps.AddRange(available);
            var names = selectableMaps.Select(MapName).ToList();
            var duplicates = names.GroupBy(name => name).Where(group => group.Count() > 1)
                .Select(group => group.Key).ToHashSet();
            for (int index = 0; index < names.Count; index++)
                if (duplicates.Contains(names[index]))
                    names[index] = $"{names[index]} ({index + 1})";
            mapPicker.choices = names.Count == 0 ? new List<string> { text["noMaps"] } : names;
            mapPicker.index = Math.Max(0, selectableMaps.IndexOf(selection!));
        }
        SetControlEnabled(mapPicker, selectableMaps.Count > 0 && canChange);
        SetControlEnabled(changeMap, selectableMaps.Count > 0 && canChange);
        if (transitionOrigin && (transitionOrigin != current || transitionAvailable?.Invoke() != true))
            ResetConfirmation();

        RoundControls.ReadExtractionPoints(points);
        RefreshManualExtraction();
        bool canOpen = RoundControls.CanGoToShop;
        bool canTeleport = canOpen && PlayerRoster.CanMoveLocalPlayer;
        if (!points.SequenceEqual(displayedPoints) || canOpenPoints != canOpen || canTeleportToPoints != canTeleport)
        {
            if (pendingExtraction != null)
                ResetConfirmation();
            canOpenPoints = canOpen;
            canTeleportToPoints = canTeleport;
            displayedPoints.Clear();
            displayedPoints.AddRange(points);
            RenderPoints();
        }
    }

    private void RefreshManualExtraction()
    {
        string? blocked = manualExtraction.BlockReason;
        SetControlEnabled(manualExtractionToggle, blocked == null);
        SetCheckboxValue(manualExtractionToggle, RoomStateSync.Read(manualExtraction.Enabled));
        manualExtractionToggle.tooltip = text[blocked ?? "manualExtractionHelp"];
    }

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
            row.style.justifyContent = Justify.SpaceBetween;
            row.style.paddingLeft = row.style.paddingRight = 10;
            row.style.minHeight = 39;
            row.style.marginBottom = 4;
            row.style.backgroundColor = status == "extractionActive" ? AccentBackground : WindowBackground;
            Round(row, 6);
            var statusColor = status == "extractionComplete" ? Positive : Ink;
            row.Add(MakeLabel($"{name}  ·  {text[status]}", BodyText, statusColor));
            extractionRows.Add(row);

            Button? action = null;
            if (status is "extractionAvailable" or "extractionLocked")
            {
                action = MakeButton(text["openExtraction"], () =>
                    ApplyExtraction("openExtraction", () => RoundControls.TryOpenExtraction(point), "extractionRequested", number), Surface, Ink);
                SetControlEnabled(action, status == "extractionAvailable" && canOpenPoints);
            }
            else if (canCancel || status is "extractionWarning" or "extractionSuccess")
            {
                action = MakeButton(text["cancelExtraction"], () =>
                    ApplyExtraction("cancelExtraction", () => RoundControls.TryCancelExtraction(point), "cancelExtractionRequested", number), Surface, Ink);
                SetControlEnabled(action, canCancel);
            }
            else if (status == "extractionActive")
            {
                var hint = MakePrompt();
                extractionRows.Add(hint);
                var finish = MakeButton(text["finishExtraction"], null, ButtonTone.Caution);
                finish.clicked += () =>
                {
                    if (confirmation.TryConfirm(finish))
                        return;
                    ResetConfirmation();
                    pendingExtraction = point;
                    confirmation.Arm(finish, text["confirmFinishExtraction"], () =>
                    {
                        pendingExtraction = null;
                        ApplyExtraction("finishExtraction", () => RoundControls.TryFinishExtraction(point), "finishExtractionRequested", number);
                    }, hint, text.Format("finishExtractionPrompt", name), caution: true);
                };
                SetControlEnabled(finish, canFinish);
                action = finish;
            }
            var actions = MakeActionRow();
            actions.style.justifyContent = Justify.FlexEnd;
            actions.style.marginLeft = StyleKeyword.Auto;
            actions.style.maxWidth = Length.Percent(100);
            if (action != null)
            {
                action.style.width = 146;
                action.style.marginRight = 6;
                actions.Add(action);
            }
            var teleport = MakeButton(text["teleportToExtraction"], () =>
            {
                string result = PlayerRoster.MoveToExtraction(point);
                notify(text[result], result == "playerMoveSent");
            }, Surface, Ink);
            teleport.style.width = 84;
            SetControlEnabled(teleport, canTeleportToPoints && point.isActiveAndEnabled && point.ramp);
            actions.Add(teleport);
            row.Add(actions);
        }
    }

    internal void ResetConfirmation()
    {
        shop.ResetConfirmation();
        transitionOrigin = null;
        transitionAvailable = null;
        pendingExtraction = null;
        confirmation.Reset();
    }

    internal void Reset()
    {
        shop.Reset();
        pendingExtraction = null;
        ResetConfirmation();
        displayedPoints.Clear();
        RenderPoints();
        feedback.style.display = DisplayStyle.None;
    }

    private void AskForTransition(Button button, string caption, Label hint, string prompt, Func<bool> available,
        Func<Level, bool> execute, string action, string destination, Level? selectedMap = null)
    {
        if (confirmation.TryConfirm(button))
            return;
        if (!available())
            return;
        ResetConfirmation();
        var origin = RunManager.instance.levelCurrent;
        transitionOrigin = origin;
        transitionAvailable = available;
        confirmation.Arm(button, caption, () =>
        {
            ResetConfirmation();
            bool accepted = Apply(action, () => execute(origin), "roundTransitionRequested");
            var map = selectedMap ?? (destination == "roomLevel" ? origin : null);
            if (accepted && destination == "roomShop" && RunManager.instance)
                map = RunManager.instance.levelCurrent;
            activity.AddRoundAction(action, accepted, map, destination);
            Refresh();
        }, hint, prompt, caution: true);
    }

    private void AskForMap(Label hint)
    {
        if (!RoundControls.CanChooseMap || mapPicker.index < 0 || mapPicker.index >= selectableMaps.Count)
            return;
        var target = selectableMaps[mapPicker.index];
        AskForTransition(changeMap, text["confirmMapChange"], hint, text.Format("mapChangePrompt", MapName(target)),
            () => RoundControls.CanChooseMap, origin => RoundControls.TryChangeMap(origin, target), "changeMap", "roomLevel", target);
    }

    private string MapName(Level level) => text.MapName(level);

    private void ApplyExtraction(string operation, Func<bool> action, string success, int number)
    {
        var map = RunManager.instance ? RunManager.instance.levelCurrent : null;
        bool accepted = Apply(operation, action, success);
        activity.AddRoundAction(operation, accepted, map, "roomLevel", number);
        Refresh();
    }

    private bool Apply(string operation, Func<bool> action, string success)
    {
        bool applied = false;
        try
        {
            applied = action();
            feedback.text = text[applied ? success : "roundActionUnavailable"];
            logger.LogInfo($"Round action={operation}, accepted={applied}.");
        }
        catch (Exception error)
        {
            feedback.text = text["roundActionUnavailable"];
            logger.LogError($"Round action={operation} failed: {error}");
        }
        feedback.style.display = DisplayStyle.Flex;
        return applied;
    }
}
