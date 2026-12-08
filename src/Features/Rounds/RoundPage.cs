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

internal sealed partial class RoundPage : VisualElement
{
    private const int ExtractionNameWidth = 84;
    private const int ExtractionStatusWidth = 132;
    private readonly UiText text;
    private readonly ManualLogSource logger;
    private readonly ShopPage shop;
    private readonly Label currentLevel;
    private readonly Label extractionProgress;
    private readonly Toggle manualExtractionToggle;
    private readonly Toggle unlimitedBoxesToggle;
    private readonly Toggle hostOnlyDepartureToggle;
    private readonly ManualExtraction manualExtraction;
    private readonly DepartureGate departureGate;
    private readonly RoomActivity activity;
    private readonly Action<string, bool> notify;
    private readonly VisualElement extractionRows;
    private readonly Label currentMap;
    private readonly DropdownField mapPicker;
    private readonly Button changeMap;
    private readonly List<(ExtractionPoint Point, string Status, bool CanFinish, bool CanCancel)> points = new();
    private readonly List<(ExtractionPoint Point, string Status, bool CanFinish, bool CanCancel)> displayedPoints = new();
    private readonly List<(Button Button, Func<bool> Available)> transitionButtons = new();
    private Button? transitionTrigger;
    private Level? transitionOrigin;
    private readonly List<Level> selectableMaps = new();
    private bool canOpenPoints;
    private bool canTeleportToPoints;
    internal PageTabs Tabs { get; }

    internal RoundPage(UiText text, ManualLogSource logger, ShopPage shop, ManualExtraction manualExtraction,
        DepartureGate departureGate, RoomActivity activity, Action<string, bool> notify)
    {
        this.text = text;
        this.logger = logger;
        this.shop = shop;
        this.manualExtraction = manualExtraction;
        this.departureGate = departureGate;
        this.activity = activity;
        this.notify = notify;
        style.flexGrow = 1;
        style.minHeight = 0;
        var scroll = MakeScrollView(page: true);
        var extractionScroll = MakeScrollView(page: true);

        var overview = new SectionCard();
        overview.style.flexShrink = 0;
        scroll.Add(overview);
        var metrics = MakeActionRow();
        metrics.style.alignItems = Align.FlexStart;
        overview.AddContent(metrics);
        currentMap = AddMetric("currentMap", 184);
        currentLevel = AddMetric("roundCompleted", 120);
        var mapCard = new SectionCard(text["roundMapSelection"]);
        mapCard.style.flexShrink = 0;
        scroll.Add(mapCard);
        var mapRow = MakeControlRow(mapCard.Body, text["selectMap"], first: true);
        var mapActions = MakeActionRow();
        mapActions.style.maxWidth = Length.Percent(100);
        mapActions.style.marginLeft = StyleKeyword.Auto;
        mapRow.Add(mapActions);
        mapPicker = MakeDropdown(new List<string> { text["noMaps"] }, 0, 194);
        mapPicker.style.marginRight = 6;
        mapPicker.style.marginBottom = 4;
        mapActions.Add(mapPicker);
        changeMap = MakeButton(text["changeMap"], AskForMap, ButtonTone.Caution);
        changeMap.style.flexShrink = 0;
        changeMap.style.marginBottom = 4;
        mapActions.Add(changeMap);
        mapPicker.RegisterValueChangedCallback(_ => ConfirmationOverlay.Dismiss(changeMap));
        var operationsCard = new SectionCard(text["roundOperations"]);
        operationsCard.style.flexShrink = 0;
        scroll.Add(operationsCard);
        var operations = MakeActionRow();
        operationsCard.AddContent(operations);
        AddTransition("returnShop", "confirmReturnShop", "shopConfirmPrompt", () => RoundControls.CanGoToShop, RoundControls.TryGoToShop, "roomShop");
        AddTransition("roundRestart", "confirmRoundRestart", "roundRestartPrompt", () => RoundControls.CanRestart, RoundControls.TryRestart, "roomLevel");
        AddTransition("roundSkip", "confirmRoundSkip", "roundSkipPrompt", () => RoundControls.CanSkip, RoundControls.TrySkip, "roomShop");
        AddTransition("roundReturnLobby", "confirmReturnLobby", "roundReturnLobbyPrompt", () => RoundControls.CanReturnToLobby, RoundControls.TryReturnToLobby, "roomLobby");

        var departureCard = new SectionCard(text["departureRules"]);
        departureCard.style.flexShrink = 0;
        scroll.Add(departureCard);
        var departureRow = MakeActionRow();
        departureCard.AddContent(departureRow);
        hostOnlyDepartureToggle = AddCompactSwitch(departureRow, text["hostOnlyDeparture"],
            departureGate.HostOnlyDeparture.Value, enabled =>
            {
                if (departureGate.BlockReason == null)
                    departureGate.HostOnlyDeparture.Value = enabled;
                Refresh();
            });
        var departureHint = MakeLabel(text["departureDenied"], SmallText, Muted);
        departureHint.style.whiteSpace = WhiteSpace.Normal;
        departureHint.style.marginTop = 4;
        departureCard.AddContent(departureHint);

        var manualCard = new SectionCard();
        manualCard.style.flexShrink = 0;
        extractionScroll.Add(manualCard);
        var manualRow = MakeActionRow();
        manualCard.AddContent(manualRow);
        manualExtractionToggle = AddCompactSwitch(manualRow, text["manualExtraction"], manualExtraction.Enabled.Value, enabled =>
        {
            if (manualExtraction.BlockReason == null)
                manualExtraction.Enabled.Value = enabled;
            RefreshManualExtraction();
        });

        var boxRuleCard = new SectionCard(text["spawnBoxRules"]);
        boxRuleCard.style.flexShrink = 0;
        extractionScroll.Add(boxRuleCard);
        var boxRuleRow = MakeActionRow();
        boxRuleCard.AddContent(boxRuleRow);
        unlimitedBoxesToggle = AddCompactSwitch(boxRuleRow, text["unlimitedBoxes"],
            manualExtraction.UnlimitedSpawnedBoxes.Value, enabled =>
            {
                if (manualExtraction.CanConfigureBoxLimit)
                    manualExtraction.UnlimitedSpawnedBoxes.Value = enabled;
                RefreshManualExtraction();
            });
        var boxRuleHint = MakeLabel(text["unlimitedBoxesHint"], SmallText, Muted);
        boxRuleHint.style.whiteSpace = WhiteSpace.Normal;
        boxRuleHint.style.marginTop = 4;
        boxRuleCard.AddContent(boxRuleHint);
        RefreshManualExtraction();

        var extraction = new SectionCard();
        extraction.style.flexShrink = 0;
        extractionScroll.Add(extraction);
        var toolbar = MakeActionRow();
        toolbar.style.justifyContent = Justify.SpaceBetween;
        var heading = MakeHeading(text["extractionPoints"]);
        heading.style.marginBottom = 0;
        toolbar.Add(heading);
        extractionProgress = MakeLabel(string.Empty, BodyText, Muted);
        toolbar.Add(extractionProgress);
        extraction.AddContent(toolbar);
        extractionRows = new VisualElement();
        extractionRows.style.marginTop = 8;
        extraction.AddContent(extractionRows);

        Tabs = new PageTabs(text["round"], (text["roomLevel"], scroll), (text["extractionPoints"], extractionScroll),
            (text["roomShop"], shop));
        Add(Tabs);
        RegisterCallback<AttachToPanelEvent>(_ => Refresh());
        RenderPoints();

        Label AddMetric(string key, int width)
        {
            var metric = new VisualElement();
            metric.style.width = width;
            metric.style.maxWidth = Length.Percent(100);
            metric.style.flexGrow = 1;
            metric.style.paddingRight = 12;
            metric.style.paddingBottom = 4;
            var caption = MakeLabel(text[key], SmallText, Muted);
            caption.style.whiteSpace = WhiteSpace.Normal;
            metric.Add(caption);
            var value = MakeHeading("—");
            value.style.marginTop = 4;
            value.style.marginBottom = 0;
            metric.Add(value);
            metrics.Add(metric);
            return value;
        }

        void AddTransition(string caption, string confirmCaption, string prompt, Func<bool> available,
            Func<Level, bool> execute, string destination)
        {
            var button = MakeButton(text[caption], null, ButtonTone.Caution);
            button.clicked += () => AskForTransition(button, text[confirmCaption], text[prompt],
                available, execute, caption, destination);
            button.style.marginRight = 6;
            button.style.marginBottom = 4;
            transitionButtons.Add((button, available));
            operations.Add(button);
        }
    }

    internal void Refresh()
    {
        if (shop.panel != null)
            shop.Refresh();
        foreach (var (button, canExecute) in transitionButtons)
            SetControlEnabled(button, canExecute() || RoomAdmins.CanAdminRequest);
        var run = RunManager.instance;
        var current = run ? run.levelCurrent : null;
        currentLevel.text = run && current && (SemiFunc.RunIsLevel() || SemiFunc.RunIsShop() || SemiFunc.RunIsLobby())
            ? $"{run.levelsCompleted}" : "—";
        string phase = RoomControls.PhaseKey();
        currentMap.text = phase == "roomLevel" && current ? MapName(current) : text[phase];
        bool canChange = RoundControls.CanChooseMap || RoomAdmins.CanAdminRequest;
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
        if (transitionTrigger is { } trigger && (transitionOrigin != current || !trigger.enabledInHierarchy))
        {
            ConfirmationOverlay.Dismiss(trigger);
            transitionTrigger = null;
            transitionOrigin = null;
        }

        RoundControls.ReadExtractionPoints(points);
        RefreshManualExtraction();
        RefreshDepartureRule();
        bool canOpen = RoundControls.CanGoToShop || RoomAdmins.CanAdminRequest;
        // 传送按钮只移动本地玩家，客机在原版房主下也应可用；开启/取消点位仍按房主权限。
        bool canTeleport = PlayerRoster.CanMoveLocalPlayer;
        if (!points.SequenceEqual(displayedPoints) || canOpenPoints != canOpen || canTeleportToPoints != canTeleport)
        {
            canOpenPoints = canOpen;
            canTeleportToPoints = canTeleport;
            displayedPoints.Clear();
            displayedPoints.AddRange(points);
            RenderPoints();
        }
    }

    internal void Reset()
    {
        ConfirmationOverlay.Dismiss(this);
        shop.Reset();
        transitionTrigger = null;
        transitionOrigin = null;
        displayedPoints.Clear();
        RenderPoints();
    }

    // 开关回填房主的实际值，写入权限由 BlockReason 决定。
    private void RefreshDepartureRule()
    {
        string? blocked = departureGate.BlockReason;
        bool? value = RoomStateSync.Read(departureGate.HostOnlyDeparture);
        SetSwitchValue(hostOnlyDepartureToggle, value);
        SetControlEnabled(hostOnlyDepartureToggle, blocked == null && value.HasValue);
        hostOnlyDepartureToggle.tooltip = text[blocked == "midRunHostOnly" && !value.HasValue
            ? "roomSettingsPending" : blocked ?? "departureDenied"];
    }

    // 二次确认绑定原关卡和目标地图，操作入口执行时再次校验场景与权限。
    private void AskForTransition(Button button, string caption, string prompt, Func<bool> available,
        Func<Level, bool> execute, string action, string destination, Level? selectedMap = null)
    {
        if (RoomAdmins.Instance is { } admins && admins.CanRequest)
        {
            string sent = admins.SendTransition(action, selectedMap ? selectedMap.name : string.Empty);
            notify(text[sent], sent == "adminRequestSent");
            return;
        }
        if (!available())
            return;
        var origin = RunManager.instance.levelCurrent;
        transitionTrigger = button;
        transitionOrigin = origin;
        ConfirmationOverlay.Show(button, caption, () =>
        {
            transitionTrigger = null;
            transitionOrigin = null;
            bool accepted = Apply(action, () => execute(origin), "roundTransitionRequested");
            var map = selectedMap ?? (destination == "roomLevel" ? origin : null);
            if (accepted && destination == "roomShop" && RunManager.instance)
                map = RunManager.instance.levelCurrent;
            activity.AddRoundAction(action, accepted, map, destination);
            Refresh();
        }, prompt, caution: true);
    }

    private void AskForMap()
    {
        if ((!RoundControls.CanChooseMap && !RoomAdmins.CanAdminRequest) || mapPicker.index < 0
            || mapPicker.index >= selectableMaps.Count)
            return;
        var target = selectableMaps[mapPicker.index];
        AskForTransition(changeMap, text["confirmMapChange"], text.Format("mapChangePrompt", MapName(target)),
            () => RoundControls.CanChooseMap, origin => RoundControls.TryChangeMap(origin, target), "changeMap", "roomLevel", target);
    }

    private string MapName(Level level) => text.MapName(level);
    private bool Apply(string operation, Func<bool> action, string success)
    {
        bool applied = false;
        try
        {
            applied = action();
            logger.LogInfo($"Round action={operation}, accepted={applied}.");
        }
        catch (Exception error)
        {
            logger.LogError($"Round action={operation} failed: {error}");
        }
        notify(text[applied ? success : "roundActionUnavailable"], applied);
        return applied;
    }
}
