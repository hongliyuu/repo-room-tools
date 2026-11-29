using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace RoomTools.Game;

internal static class RoundControls
{
    private static readonly FieldInfo? Restarting = AccessTools.Field(typeof(RunManager), "restarting");
    private static readonly FieldInfo? Waiting = AccessTools.Field(typeof(RunManager), "waitToChangeScene");
    private static readonly FieldInfo? LevelOverride = AccessTools.Field(typeof(RunManager), "debugLevel");
    private static readonly FieldInfo? Points = AccessTools.Field(typeof(RoundDirector), "extractionPointList");
    private static readonly FieldInfo? Active = AccessTools.Field(typeof(RoundDirector), "extractionPointActive");
    private static readonly FieldInfo? State = AccessTools.Field(typeof(ExtractionPoint), "currentState");
    private static readonly FieldInfo? Locked = AccessTools.Field(typeof(ExtractionPoint), "isLocked");
    private static readonly FieldInfo? Pending = AccessTools.Field(typeof(ExtractionPoint), "stateSetTo");
    private static readonly MethodInfo? SetState = AccessTools.Method(typeof(ExtractionPoint), "StateSet",
        new[] { typeof(ExtractionPoint.State) });

    internal static bool CanEdit => GameManager.instance && SemiFunc.IsMasterClientOrSingleplayer()
        && RunManager.instance && RunManager.instance.levelCurrent
        && Restarting?.GetValue(RunManager.instance) is false && Waiting?.GetValue(RunManager.instance) is false
        && GameDirector.instance && GameDirector.instance.currentState == GameDirector.gameState.Main;

    internal static int? Currency => CanEdit && StatsManager.instance
        && (SemiFunc.RunIsLevel() || SemiFunc.RunIsShop() || SemiFunc.RunIsLobby())
        ? StatsManager.instance.GetRunStatCurrency() : null;

    internal static bool CanGoToShop => CanEdit && SemiFunc.RunIsLevel();

    internal static bool CanChooseMap => LevelOverride != null && CanEdit
        && (SemiFunc.RunIsLevel() || SemiFunc.RunIsShop() || SemiFunc.RunIsLobby());

    internal static bool TryChangeMap(Level origin, Level target)
    {
        var run = RunManager.instance;
        if (!CanChooseMap || !target || run.levelCurrent != origin || run.levels?.Contains(target) != true)
            return false;

        // The native one-call override applies before ChangeLevel broadcasts the destination.
        object previous = LevelOverride!.GetValue(run);
        try
        {
            LevelOverride.SetValue(run, target);
            run.ChangeLevel(false, false, RunManager.ChangeLevelType.RunLevel);
            return run.levelCurrent == target;
        }
        finally
        {
            if (run)
                LevelOverride.SetValue(run, previous);
        }
    }

    internal static bool TryGoToShop(Level expectedLevel)
    {
        if (!CanGoToShop || RunManager.instance.levelCurrent != expectedLevel)
            return false;

        RunManager.instance.ChangeLevel(false, false, RunManager.ChangeLevelType.Shop);
        return true;
    }

    internal static void ReadExtractionPoints(List<(ExtractionPoint Point, string Status, bool CanFinish)> result)
    {
        result.Clear();
        var director = RoundDirector.instance;
        if (!RunManager.instance || !RunManager.instance.levelCurrent || !SemiFunc.RunIsLevel()
            || !director || Points?.GetValue(director) is not List<GameObject> points)
            return;

        bool? active = Active?.GetValue(director) as bool?;
        foreach (var entry in points)
        {
            if (!entry || !entry.TryGetComponent<ExtractionPoint>(out var point))
                continue;
            var status = ReadExtractionStatus(point, active == false);
            result.Add((point, status, CanFinishExtraction(point, active == true)));
        }
    }

    private static string ReadExtractionStatus(ExtractionPoint point, bool canActivate)
    {
        return State?.GetValue(point) switch
        {
            ExtractionPoint.State.Complete => "extractionComplete",
            ExtractionPoint.State.Idle when point.isActiveAndEnabled && canActivate
                && Locked?.GetValue(point) is false && Pending?.GetValue(point) is ExtractionPoint.State.None
                    => "extractionAvailable",
            ExtractionPoint.State.Idle => "extractionLocked",
            ExtractionPoint.State.Active => "extractionActive",
            ExtractionPoint.State.Warning => "extractionWarning",
            ExtractionPoint.State.Cancel => "extractionCancelling",
            ExtractionPoint.State.Success or ExtractionPoint.State.Extracting or ExtractionPoint.State.Surplus
                or ExtractionPoint.State.TaxReturn => "extractionProcessing",
            _ => "extractionUnknown",
        };
    }

    private static bool IsCurrentLevelPoint(ExtractionPoint point) => CanEdit && SemiFunc.RunIsLevel()
        && point && point.isActiveAndEnabled && RoundDirector.instance
        && Points?.GetValue(RoundDirector.instance) is List<GameObject> points && points.Contains(point.gameObject);

    internal static bool TryOpenExtraction(ExtractionPoint point)
    {
        if (!IsCurrentLevelPoint(point) || ReadExtractionStatus(point, Active?.GetValue(RoundDirector.instance) is false)
            != "extractionAvailable")
            return false;
        point.OnClick();
        return true;
    }

    private static bool CanFinishExtraction(ExtractionPoint point, bool active) => SetState != null && CanEdit
        && active && point.isActiveAndEnabled && Locked?.GetValue(point) is false
        && State?.GetValue(point) is ExtractionPoint.State.Active
        && Pending?.GetValue(point) is ExtractionPoint.State.None;

    internal static bool TryFinishExtraction(ExtractionPoint point)
    {
        if (!IsCurrentLevelPoint(point) || !CanFinishExtraction(point, Active?.GetValue(RoundDirector.instance) is true))
            return false;

        // The host's native Complete state settles the payout, updates progress, and unlocks the next point.
        SetState!.Invoke(point, new object[] { ExtractionPoint.State.Complete });
        return Pending?.GetValue(point) is ExtractionPoint.State.Complete
            || State?.GetValue(point) is ExtractionPoint.State.Complete;
    }
}
