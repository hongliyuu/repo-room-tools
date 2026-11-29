using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Logging;
using RoomTools.Game;
using RoomTools.Localization;
using UnityEngine.UIElements;
using static RoomTools.UI.UiStyle;

namespace RoomTools.Features.Rounds;

internal sealed class RoundPage : VisualElement
{
    private readonly UiText text;
    private readonly ManualLogSource logger;
    private readonly Label currentCurrency;
    private readonly Label extractionProgress;
    private readonly VisualElement extractionRows;
    private readonly Button shop;
    private readonly Label currentMap;
    private readonly DropdownField mapPicker;
    private readonly Button changeMap;
    private readonly Label transitionPrompt;
    private readonly Button confirmTransition;
    private readonly VisualElement confirmation;
    private readonly Label feedback;
    private readonly List<(ExtractionPoint Point, string Status, bool CanFinish)> points = new();
    private readonly List<(ExtractionPoint Point, string Status, bool CanFinish)> displayedPoints = new();
    private Level? transitionOrigin;
    private Level? pendingMap;
    private readonly List<Level> selectableMaps = new();
    private ExtractionPoint? pendingExtraction;
    private bool canOpenPoints;

    internal RoundPage(UiText text, ManualLogSource logger)
    {
        this.text = text;
        this.logger = logger;
        style.flexGrow = 1;
        var scroll = MakeScrollView();
        Add(scroll);
        scroll.Add(MakePageTitle(text["round"]));

        var actions = MakeCard();
        actions.style.paddingTop = actions.style.paddingBottom = 2;
        scroll.Add(actions);
        var currentRow = MakeControlRow(actions, text["currentMap"], first: true);
        currentMap = MakeLabel("—", BodyText, Muted);
        currentMap.style.whiteSpace = WhiteSpace.Normal;
        currentRow.Add(currentMap);
        var mapRow = MakeControlRow(actions, text["selectMap"]);
        var mapActions = MakeActionRow();
        mapRow.Add(mapActions);
        mapPicker = MakeDropdown(new List<string> { text["noMaps"] }, 0, 194);
        mapActions.Add(mapPicker);
        changeMap = MakeButton(text["changeMap"], AskForMap, Accent, Surface);
        changeMap.style.marginLeft = 6;
        mapActions.Add(changeMap);
        var shopRow = MakeControlRow(actions, text["roomShop"]);
        var shopActions = MakeActionRow();
        shopRow.Add(shopActions);
        currentCurrency = MakeLabel(string.Empty, BodyText, Muted);
        currentCurrency.style.marginRight = 8;
        shopActions.Add(currentCurrency);
        shop = MakeButton(text["returnShop"], AskForShop, WindowBackground, Ink);
        shopActions.Add(shop);
        confirmation = new VisualElement();
        confirmation.style.marginBottom = 8;
        transitionPrompt = MakeLabel(string.Empty, BodyText, Muted);
        transitionPrompt.style.whiteSpace = WhiteSpace.Normal;
        confirmation.Add(transitionPrompt);
        var confirmActions = MakeActionRow();
        confirmTransition = MakeButton(string.Empty, ConfirmTransition, Accent, Surface);
        confirmActions.Add(confirmTransition);
        confirmActions.Add(MakeButton(text["cancel"], ResetConfirmation, WindowBackground, Ink));
        confirmation.Add(confirmActions);
        actions.Add(confirmation);

        var extraction = MakeCard();
        scroll.Add(extraction);
        var toolbar = MakeActionRow();
        toolbar.style.justifyContent = Justify.SpaceBetween;
        var heading = MakeHeading(text["extractionPoints"]);
        heading.style.marginBottom = 0;
        toolbar.Add(heading);
        extractionProgress = MakeLabel(string.Empty, BodyText, Muted);
        toolbar.Add(extractionProgress);
        extraction.Add(toolbar);
        extractionRows = new VisualElement();
        extractionRows.style.marginTop = 8;
        extraction.Add(extractionRows);

        feedback = MakeLabel(string.Empty, BodyText, Muted);
        feedback.style.whiteSpace = WhiteSpace.Normal;
        feedback.style.display = DisplayStyle.None;
        scroll.Add(feedback);
        ResetConfirmation();
        RenderPoints();
    }

    internal void Refresh()
    {
        int? actual = RoundControls.Currency;
        currentCurrency.text = actual is { } value
            ? text.Format("currentCurrency", SemiFunc.DollarGetString(value)) : string.Empty;
        bool canShop = RoundControls.CanGoToShop;
        SetControlEnabled(shop, canShop);
        var run = RunManager.instance;
        var current = run ? run.levelCurrent : null;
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
        if (transitionOrigin && (transitionOrigin != current || (pendingMap ? !canChange : !canShop)))
        {
            transitionOrigin = null;
            pendingMap = null;
            confirmation.style.display = DisplayStyle.None;
        }

        RoundControls.ReadExtractionPoints(points);
        bool canOpen = RoundControls.CanEdit;
        if (!points.SequenceEqual(displayedPoints) || canOpenPoints != canOpen)
        {
            if (!points.Any(point => point.Point == pendingExtraction && point.CanFinish))
                pendingExtraction = null;
            canOpenPoints = canOpen;
            displayedPoints.Clear();
            displayedPoints.AddRange(points);
            RenderPoints();
        }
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
            var (point, status, canFinish) = displayedPoints[index];
            string name = text.Format("extractionPointNumber", index + 1);
            var row = MakeActionRow();
            row.style.justifyContent = Justify.SpaceBetween;
            row.style.paddingLeft = row.style.paddingRight = 10;
            row.style.minHeight = 39;
            row.style.marginBottom = 4;
            row.style.backgroundColor = status == "extractionActive" ? AccentBackground : WindowBackground;
            Round(row, 6);
            var statusColor = status == "extractionComplete" ? Positive : Ink;
            row.Add(MakeLabel($"{name}  ·  {text[status]}", BodyText, statusColor));

            if (status == "extractionAvailable" && canOpenPoints)
                row.Add(MakeButton(text["openExtraction"], () =>
                    Apply("activate extraction", () => RoundControls.TryOpenExtraction(point), "extractionRequested"), Accent, Surface));
            if (canFinish && pendingExtraction != point)
                row.Add(MakeButton(text["finishExtraction"], () =>
                {
                    transitionOrigin = null;
                    pendingMap = null;
                    confirmation.style.display = DisplayStyle.None;
                    pendingExtraction = point;
                    RenderPoints();
                }, AccentBackground, Accent));
            extractionRows.Add(row);

            if (canFinish && pendingExtraction == point)
            {
                var prompt = MakeLabel(text.Format("finishExtractionPrompt", name), BodyText, Muted);
                prompt.style.whiteSpace = WhiteSpace.Normal;
                extractionRows.Add(prompt);
                var confirm = MakeActionRow();
                confirm.style.marginBottom = 8;
                confirm.Add(MakeButton(text["confirmFinishExtraction"], () =>
                {
                    pendingExtraction = null;
                    RenderPoints();
                    Apply("finish extraction", () => RoundControls.TryFinishExtraction(point), "finishExtractionRequested");
                }, Danger, Surface));
                confirm.Add(MakeButton(text["cancel"], ResetConfirmation, WindowBackground, Ink));
                extractionRows.Add(confirm);
            }
        }
    }

    internal void ResetConfirmation()
    {
        transitionOrigin = null;
        pendingMap = null;
        confirmation.style.display = DisplayStyle.None;
        if (pendingExtraction)
        {
            pendingExtraction = null;
            RenderPoints();
        }
    }

    internal void Reset()
    {
        pendingExtraction = null;
        ResetConfirmation();
        displayedPoints.Clear();
        RenderPoints();
        feedback.style.display = DisplayStyle.None;
    }

    private void AskForShop()
    {
        if (!RoundControls.CanGoToShop)
            return;
        ResetConfirmation();
        transitionOrigin = RunManager.instance.levelCurrent;
        transitionPrompt.text = text["shopConfirmPrompt"];
        confirmTransition.text = text["confirmShop"];
        confirmation.style.display = DisplayStyle.Flex;
    }

    private void AskForMap()
    {
        if (!RoundControls.CanChooseMap || mapPicker.index < 0 || mapPicker.index >= selectableMaps.Count)
            return;
        ResetConfirmation();
        transitionOrigin = RunManager.instance.levelCurrent;
        pendingMap = selectableMaps[mapPicker.index];
        transitionPrompt.text = text.Format("mapChangePrompt", MapName(pendingMap));
        confirmTransition.text = text["confirmMapChange"];
        confirmation.style.display = DisplayStyle.Flex;
    }

    private static string MapName(Level level) => string.IsNullOrWhiteSpace(level.NarrativeName) ? level.name : level.NarrativeName;

    private void ConfirmTransition()
    {
        if (transitionOrigin is not { } origin)
            return;
        var target = pendingMap;
        ResetConfirmation();
        if (target)
            Apply("map", () => RoundControls.TryChangeMap(origin, target), "mapChangeRequested");
        else
            Apply("shop", () => RoundControls.TryGoToShop(origin), "shopRequested");
    }

    private void Apply(string operation, Func<bool> action, string success)
    {
        try
        {
            bool applied = action();
            feedback.text = text[applied ? success : "roundActionUnavailable"];
            logger.LogInfo($"Round action={operation}, accepted={applied}.");
        }
        catch (Exception error)
        {
            feedback.text = text["roundActionUnavailable"];
            logger.LogError($"Round action={operation} failed: {error}");
        }
        feedback.style.display = DisplayStyle.Flex;
        Refresh();
    }
}
