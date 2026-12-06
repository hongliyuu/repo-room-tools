using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace RoomTools.Game;

internal static partial class RoundControls
{
    internal static void ReadExtractionPoints(List<(ExtractionPoint Point, string Status, bool CanFinish, bool CanCancel)> result)
    {
        result.Clear();
        var director = RoundDirector.instance;
        bool canActivate = director && Active?.GetValue(director) is false;
        foreach (var point in CurrentLevelExtractionPoints(director))
        {
            var status = ReadExtractionStatus(point, canActivate);
            result.Add((point, status, CanFinishExtraction(point), CanCancelExtraction(point)));
        }
    }

    internal static Transform? FindExtractionRevivalSpawn(Vector3 deathPosition, System.Func<Vector3, bool> canLand)
    {
        var director = RoundDirector.instance;
        var current = director && CurrentPoint?.GetValue(director) is ExtractionPoint point ? point : null;
        Transform? nearest = null;
        float nearestDistance = float.PositiveInfinity;
        foreach (var extraction in CurrentLevelExtractionPoints(director))
        {
            var spawn = extraction.safetySpawn;
            if (!extraction.isActiveAndEnabled || spawn == null || Pending?.GetValue(extraction) is not ExtractionPoint.State.None
                || !canLand(spawn.position))
                continue;

            var state = State?.GetValue(extraction);
            if (extraction == current && state is ExtractionPoint.State.Active)
                return spawn;
            if (state is not (ExtractionPoint.State.Idle or ExtractionPoint.State.Complete))
                continue;

            float distance = (spawn.position - deathPosition).sqrMagnitude;
            if (distance < nearestDistance)
            {
                nearest = spawn;
                nearestDistance = distance;
            }
        }
        return nearest;
    }

    private static IEnumerable<ExtractionPoint> CurrentLevelExtractionPoints(RoundDirector? director)
    {
        if (!RunManager.instance || !RunManager.instance.levelCurrent || !SemiFunc.RunIsLevel()
            || !director || Points?.GetValue(director) is not List<GameObject> points)
            yield break;

        foreach (var entry in points)
        {
            if (entry && entry.TryGetComponent<ExtractionPoint>(out var point))
                yield return point;
        }
    }

    internal static int ExtractionNumber(ExtractionPoint target)
    {
        int number = 0;
        foreach (var point in CurrentLevelExtractionPoints(RoundDirector.instance))
        {
            number++;
            if (point == target)
                return number;
        }
        return 0;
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
            ExtractionPoint.State.Success => "extractionSuccess",
            ExtractionPoint.State.Warning => "extractionWarning",
            ExtractionPoint.State.Cancel => "extractionCancelling",
            ExtractionPoint.State.Extracting or ExtractionPoint.State.Surplus
                or ExtractionPoint.State.TaxReturn => "extractionProcessing",
            _ => "extractionUnknown",
        };
    }

    internal static bool IsCurrentLevelPoint(ExtractionPoint point) => CanGoToShop && IsListedLevelPoint(point);

    // 只读判定点位属于当前关卡；客机传送自己时不需要房主权限。
    internal static bool IsListedLevelPoint(ExtractionPoint point) => point && point.isActiveAndEnabled
        && RoundDirector.instance && Points?.GetValue(RoundDirector.instance) is List<GameObject> points
        && points.Contains(point.gameObject);

    internal static bool TryOpenExtraction(ExtractionPoint point)
    {
        if (CurrentPoint == null || !IsCurrentLevelPoint(point)
            || ReadExtractionStatus(point, Active?.GetValue(RoundDirector.instance) is false)
            != "extractionAvailable")
            return false;
        point.OnClick();
        return Active?.GetValue(RoundDirector.instance) is true
            && (CurrentPoint.GetValue(RoundDirector.instance) as ExtractionPoint) == point;
    }

    private static bool HasSettledActivePoint(ExtractionPoint point) => SetState != null && IsCurrentLevelPoint(point)
        && Active?.GetValue(RoundDirector.instance) is true && Locked?.GetValue(point) is false
        && (CurrentPoint?.GetValue(RoundDirector.instance) as ExtractionPoint) == point
        && Pending?.GetValue(point) is ExtractionPoint.State.None;

    internal static ExtractionPoint? ManualExtractionPoint => CanGoToShop && RoundDirector.instance
        && CurrentPoint?.GetValue(RoundDirector.instance) is ExtractionPoint point && point && point.isActiveAndEnabled
        && Active?.GetValue(RoundDirector.instance) is true && Locked?.GetValue(point) is false
        && State?.GetValue(point) is ExtractionPoint.State.Active or ExtractionPoint.State.Success
            or ExtractionPoint.State.Warning or ExtractionPoint.State.Cancel or ExtractionPoint.State.Surplus ? point : null;

    internal static bool CanPressExtraction(ExtractionPoint point) => HasSettledActivePoint(point);

    // 撤离动画会收起斜坡，按钮和传送都以原版记录的入口位置为准。
    internal static Vector3 ExtractionEntrance(ExtractionPoint point)
    {
        var ramp = point.ramp;
        if (!ramp)
            return point.transform.position;
        if (RampStartPosition?.GetValue(point) is Vector3 start)
            return ramp.parent ? ramp.parent.TransformPoint(start) : start;
        return ramp.position;
    }

    // 按世界方向取旋转后触发区的半宽，禁用碰撞体时也能读取。
    internal static float ProjectBoxExtent(BoxCollider box, Vector3 axis)
    {
        var half = box.size * 0.5f;
        var transform = box.transform;
        return Mathf.Abs(Vector3.Dot(axis, transform.TransformVector(Vector3.right * half.x)))
            + Mathf.Abs(Vector3.Dot(axis, transform.TransformVector(Vector3.up * half.y)))
            + Mathf.Abs(Vector3.Dot(axis, transform.TransformVector(Vector3.forward * half.z)));
    }

    internal static bool IsAwaitingDelivery(ExtractionPoint point) => State?.GetValue(point) is ExtractionPoint.State.Active;

    internal static float DeliveryProgress(ExtractionPoint point)
    {
        if (DeliveryGoalReady?.GetValue(point) is not true || DeliveryHaul?.GetValue(point) is not int haul)
            return 0f;
        return haul >= point.haulGoal ? 1f : Mathf.Clamp01((float)haul / point.haulGoal);
    }

    private static bool CanFinishExtraction(ExtractionPoint point) => AllComplete != null && HasSettledActivePoint(point)
        && State?.GetValue(point) is ExtractionPoint.State.Active;

    private static bool CanCancelExtraction(ExtractionPoint point) => HasSettledActivePoint(point)
        && (State?.GetValue(point) switch
        {
            ExtractionPoint.State.Success or ExtractionPoint.State.Warning or ExtractionPoint.State.Surplus => true,
            ExtractionPoint.State.Extracting => TubeHit?.GetValue(point) is false,
            _ => false
        });

    internal static bool TryCancelExtraction(ExtractionPoint point) => CanCancelExtraction(point)
        && RequestState(point, ExtractionPoint.State.Cancel);

    internal static bool TryFinishExtraction(ExtractionPoint point)
    {
        if (!CanFinishExtraction(point) || !RequestState(point, ExtractionPoint.State.Complete))
            return false;
        // Normal extraction checks the final point before Complete increments the counter.
        var director = RoundDirector.instance;
        if (AllComplete?.GetValue(director) is false)
            director.ExtractionCompletedAllCheck();
        return true;
    }

    private static bool RequestState(ExtractionPoint point, ExtractionPoint.State state)
    {
        SetState!.Invoke(point, new object[] { state });
        return Equals(Pending?.GetValue(point), state) || Equals(State?.GetValue(point), state);
    }
}
