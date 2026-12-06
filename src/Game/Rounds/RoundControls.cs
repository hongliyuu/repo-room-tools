using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace RoomTools.Game;

internal static partial class RoundControls
{
    private static readonly FieldInfo? Restarting = AccessTools.Field(typeof(RunManager), "restarting");
    private static readonly FieldInfo? Waiting = AccessTools.Field(typeof(RunManager), "waitToChangeScene");
    private static readonly FieldInfo? LevelOverride = AccessTools.Field(typeof(RunManager), "debugLevel");
    private static readonly FieldInfo? Points = AccessTools.Field(typeof(RoundDirector), "extractionPointList");
    private static readonly FieldInfo? Active = AccessTools.Field(typeof(RoundDirector), "extractionPointActive");
    private static readonly FieldInfo? CurrentPoint = AccessTools.Field(typeof(RoundDirector), "extractionPointCurrent");
    private static readonly FieldInfo? RampStartPosition = AccessTools.Field(typeof(ExtractionPoint), "rampStartPosition");
    private static readonly FieldInfo? AllComplete = AccessTools.Field(typeof(RoundDirector), "allExtractionPointsCompleted");
    private static readonly FieldInfo? State = AccessTools.Field(typeof(ExtractionPoint), "currentState");
    private static readonly FieldInfo? Locked = AccessTools.Field(typeof(ExtractionPoint), "isLocked");
    private static readonly FieldInfo? Pending = AccessTools.Field(typeof(ExtractionPoint), "stateSetTo");
    private static readonly FieldInfo? TubeHit = AccessTools.Field(typeof(ExtractionPoint), "tubeHit");
    private static readonly FieldInfo? DeliveryGoalReady = AccessTools.Field(typeof(ExtractionPoint), "haulGoalFetched");
    private static readonly FieldInfo? DeliveryHaul = AccessTools.Field(typeof(ExtractionPoint), "haulCurrent");
    private static readonly MethodInfo? SetState = AccessTools.Method(typeof(ExtractionPoint), "StateSet",
        new[] { typeof(ExtractionPoint.State) });
    private static readonly MethodInfo? ShopExtractionInProgress =
        AccessTools.DeclaredMethod(typeof(ExtractionPoint), "ShopExtractionInProgress", System.Type.EmptyTypes);

    private static bool RunActive => RunManager.instance && RunManager.instance.levelCurrent
        && Restarting?.GetValue(RunManager.instance) is false && Waiting?.GetValue(RunManager.instance) is false
        && GameDirector.instance;

    internal static bool AllPointsCompleted =>
        RoundDirector.instance && AllComplete?.GetValue(RoundDirector.instance) is true;

    private static bool CanControlRun => GameManager.instance && SemiFunc.IsMasterClientOrSingleplayer() && RunActive;

    internal static bool CanEdit => CanControlRun && GameDirector.instance.currentState == GameDirector.gameState.Main;

    internal static bool RevivalStageActive => RunActive
        && (SemiFunc.RunIsLevel() || SemiFunc.RunIsShop())
        && GameDirector.instance.currentState is GameDirector.gameState.Main or GameDirector.gameState.Death;

    internal static bool CanReviveInLevel => GameManager.instance && SemiFunc.IsMasterClientOrSingleplayer() && RevivalStageActive;

    private static bool InRun => RunManager.instance && RunManager.instance.levelCurrent
        && (SemiFunc.RunIsLevel() || SemiFunc.RunIsShop() || SemiFunc.RunIsLobby());

    private static bool CanMove => CanEdit && InRun && LevelGenerator.Instance && LevelGenerator.Instance.Generated;

    internal static int? Currency => InRun && StatsManager.instance
        ? StatsManager.instance.GetRunStatCurrency() : null;

    internal static bool CanSetShopCurrency => CanMove && SemiFunc.RunIsShop() && ShopManager.instance
        && StatsManager.instance && PunManager.instance && RoundDirector.instance && ShopExtractionInProgress != null
        && Points?.GetValue(RoundDirector.instance) is List<GameObject> points && points.Count > 0
        && !points.Any(entry => entry && entry.TryGetComponent<ExtractionPoint>(out var point)
            && ShopExtractionInProgress.Invoke(point, null) is true);

    internal static bool TrySetShopCurrency(int amount) =>
        amount >= 0 && CanSetShopCurrency && SemiFunc.StatSetRunCurrency(amount) == amount;

    internal static bool CanReloadShop => ShopStock.Available && LevelOverride != null && CanSetShopCurrency;

    internal static bool TryReloadShop(Level expectedShop, Level targetShop)
    {
        var run = RunManager.instance;
        if (!CanReloadShop || run.levelCurrent != expectedShop || !targetShop || run.levelShop?.Contains(targetShop) != true)
            return false;

        return ChangeMapWithOverride(run, targetShop, RunManager.ChangeLevelType.Normal);
    }

    internal static bool CanGoToShop => CanMove && SemiFunc.RunIsLevel();
    internal static bool CanRestart => CanGoToShop && LevelOverride != null;
    internal static bool CanSkip => CanGoToShop && ValuableDirector.instance;
    internal static bool CanReturnToLobby => CanMove && RoomControls.HostRoom != null && RunManager.instance.levelLobbyMenu;

    internal static bool CanChooseMap => LevelOverride != null && CanMove;

    internal static bool TryChangeMap(Level origin, Level target) =>
        ChangeMap(origin, target, RunManager.ChangeLevelType.RunLevel);

    internal static bool TryRestart(Level origin) => CanRestart
        && ChangeMap(origin, origin, RunManager.ChangeLevelType.Normal);

    private static bool ChangeMap(Level origin, Level target, RunManager.ChangeLevelType transition)
    {
        var run = RunManager.instance;
        if (!CanChooseMap || !target || run.levelCurrent != origin || run.levels?.Contains(target) != true)
            return false;

        return ChangeMapWithOverride(run, target, transition);
    }

    private static bool ChangeMapWithOverride(RunManager run, Level target, RunManager.ChangeLevelType transition)
    {
        // The native one-call override applies before ChangeLevel broadcasts the destination.
        object previous = LevelOverride!.GetValue(run);
        try
        {
            LevelOverride.SetValue(run, target);
            run.ChangeLevel(false, false, transition);
            return run.levelCurrent == target && Restarting?.GetValue(run) is true;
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

        var run = RunManager.instance;
        run.ChangeLevel(false, false, RunManager.ChangeLevelType.Shop);
        return Restarting?.GetValue(run) is true && SemiFunc.RunIsShop();
    }

    internal static bool TrySkip(Level origin)
    {
        if (!CanSkip || RunManager.instance.levelCurrent != origin)
            return false;
        var run = RunManager.instance;
        int completed = run.levelsCompleted;
        // The native completion route increments the run counter and takes the team to the shop.
        run.ChangeLevel(true, false, RunManager.ChangeLevelType.Normal);
        return run.levelsCompleted == completed + 1 && SemiFunc.RunIsShop();
    }

    internal static bool TryReturnToLobby(Level origin)
    {
        if (!CanReturnToLobby || RunManager.instance.levelCurrent != origin)
            return false;
        var run = RunManager.instance;
        run.ChangeLevel(false, false, RunManager.ChangeLevelType.LobbyMenu);
        return Restarting?.GetValue(run) is true && run.levelCurrent == run.levelLobbyMenu;
    }
}
