using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Photon.Realtime;
using UnityEngine;

namespace RoomTools.Game;

internal sealed class NativePlayerListLayout
{
    private static readonly FieldInfo? PauseSliders = AccessTools.Field(typeof(MenuPageEsc), "playerMicGainSliders");
    private static readonly FieldInfo? MenuHeight = AccessTools.Field(typeof(MenuManager), "screenUIHeight");
    private static readonly FieldInfo? MenuHeader = AccessTools.Field(typeof(MenuPage), "menuHeader");
    private static readonly FieldInfo? RoomName = AccessTools.Field(typeof(MenuPageLobby), "roomNameText");
    private readonly Dictionary<RectTransform, (Vector3 Position, Vector3 Scale)> resized = new();
    private readonly List<RectTransform> rows = new();
    private MenuPage? lastPage;
    private float nextUpdate;

    internal static NativePlayerListLayout? Instance { get; set; }

    internal void Refresh(MenuPage? page)
    {
        if (page == lastPage && Time.unscaledTime < nextUpdate)
            return;
        lastPage = page;
        nextUpdate = Time.unscaledTime + 0.25f;

        Restore();
        rows.Clear();
        if (!page || !page!.isActiveAndEnabled || !MenuManager.instance
            || MenuHeight?.GetValue(MenuManager.instance) is not int menuHeight)
            return;

        if (page.TryGetComponent<MenuPageLobby>(out var lobby) && lobby.playerListTransform)
        {
            FitLobby(page, lobby, menuHeight);
            return;
        }
        else if (page.TryGetComponent<MenuPageEsc>(out var pause)
            && PauseSliders?.GetValue(pause) is Dictionary<Player, MenuSliderPlayerMicGain> sliders)
        {
            foreach (var slider in sliders.Values)
                if (slider && slider.isActiveAndEnabled && slider.transform is RectTransform row)
                    rows.Add(row);
        }

        if (rows.Count == 0)
            return;

        float bottom = float.PositiveInfinity;
        float top = float.NegativeInfinity;
        foreach (var row in rows)
        {
            var position = row.position;
            bottom = Mathf.Min(bottom, position.y + row.rect.yMin * row.lossyScale.y);
            top = Mathf.Max(top, position.y + row.rect.yMax * row.lossyScale.y);
        }

        float origin = page.transform.position.y;
        float lower = origin + 16f;
        float upper = origin + menuHeight - 16f;
        float anchor = bottom;
        var (factor, offset) = Fit(bottom, top, lower, upper, anchor);
        if (Mathf.Approximately(factor, 1f) && Mathf.Approximately(offset, 0f))
            return;

        foreach (var row in rows)
            Resize(row, anchor, factor, offset);
    }

    private void FitLobby(MenuPage page, MenuPageLobby lobby, int menuHeight)
    {
        var list = lobby.playerListTransform;
        float top = float.NegativeInfinity;
        float bottom = float.PositiveInfinity;
        int count = 0;
        foreach (var player in list.GetComponentsInChildren<MenuPlayerListed>())
        {
            if (player.forceCrown || player.transform.parent != list || player.transform is not RectTransform row)
                continue;
            count++;
            top = Mathf.Max(top, row.position.y + row.rect.yMax * row.lossyScale.y);
            bottom = Mathf.Min(bottom, row.position.y + row.rect.yMin * row.lossyScale.y);
        }
        if (count == 0)
            return;

        float footerTop = float.NegativeInfinity;
        foreach (var button in new[] { lobby.leaveButton, lobby.customizeButton, lobby.inviteButton, lobby.startButton })
        {
            if (button && button.isActiveAndEnabled && button.transform is RectTransform rect)
                footerTop = Mathf.Max(footerTop, rect.position.y + rect.rect.yMax * rect.lossyScale.y);
        }

        float origin = page.transform.position.y;
        float gap = 10f * Mathf.Abs(list.lossyScale.y);
        float lower = Mathf.Max(origin + 16f, footerTop + gap);
        float upper = origin + menuHeight - 16f;
        ReserveHeader(MenuHeader?.GetValue(page) as Component);
        ReserveHeader(RoomName?.GetValue(lobby) as Component);
        if (upper <= lower)
            return;

        float factor = Fit(bottom, top, lower, upper, top).Factor;
        float offset = upper - top;
        if (!Mathf.Approximately(factor, 1f) || !Mathf.Approximately(offset, 0f))
            Resize(list, top, factor, offset);

        void ReserveHeader(Component? label)
        {
            if (label && label.gameObject.activeInHierarchy && label.transform is RectTransform rect)
                upper = Mathf.Min(upper, rect.TransformPoint(0, rect.rect.yMin, 0).y - gap);
        }
    }

    private static (float Factor, float Offset) Fit(float bottom, float top, float lower, float upper, float anchor)
    {
        float factor = Mathf.Min(1f, (upper - lower) / Mathf.Max(1f, top - bottom));
        float minOffset = lower - (anchor + (bottom - anchor) * factor);
        float maxOffset = upper - (anchor + (top - anchor) * factor);
        return (factor, Mathf.Clamp(0f, minOffset, Mathf.Max(minOffset, maxOffset)));
    }

    internal void Restore()
    {
        foreach (var (rect, baseline) in resized)
        {
            if (!rect)
                continue;
            rect.localScale = baseline.Scale;
            rect.localPosition = baseline.Position;
        }
        resized.Clear();
    }

    private void Resize(RectTransform rect, float anchor, float factor, float offset)
    {
        resized.Add(rect, (rect.localPosition, rect.localScale));
        var scale = rect.localScale;
        scale.y *= factor;
        rect.localScale = scale;
        var position = rect.position;
        position.y = anchor + (position.y - anchor) * factor + offset;
        rect.position = position;
    }

    private bool Contains(Transform transform)
    {
        if (resized.Count == 0)
            return false;

        for (var ancestor = transform; ancestor; ancestor = ancestor.parent)
            if (ancestor is RectTransform rect && resized.ContainsKey(rect))
                return true;
        return false;
    }

    [HarmonyPatch(typeof(SemiFunc), nameof(SemiFunc.UIGetRectTransformPositionOnScreen))]
    private static class CorrectHitArea
    {
        private static void Postfix(RectTransform __0, ref Vector2 __result)
        {
            if (__0 && Instance?.Contains(__0) == true)
            {
                // The stock hover origin subtracts the pivot height before accounting for scale.
                __result.y += __0.rect.height * __0.pivot.y * (1f - __0.lossyScale.y);
            }
        }
    }

    [HarmonyPatch(typeof(MenuPageLobby), "PlayerAdd")]
    private static class RestoreBeforeAddingPlayer
    {
        private static void Prefix(MenuPageLobby __instance)
        {
            if (Instance is not { } layout || !__instance.playerListTransform
                || !layout.resized.ContainsKey(__instance.playerListTransform))
                return;

            // The game reparents new rows with worldPositionStays, which would bake in an inverse scale.
            layout.Restore();
            layout.nextUpdate = 0;
        }
    }

    internal static void Install(Harmony harmony)
    {
        harmony.PatchAll(typeof(CorrectHitArea));
        harmony.PatchAll(typeof(RestoreBeforeAddingPlayer));
    }
}
