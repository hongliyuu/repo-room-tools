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

        RectTransform? lobbyList = null;
        if (page.TryGetComponent<MenuPageLobby>(out var lobby) && lobby.playerListTransform)
        {
            lobbyList = lobby.playerListTransform;
            foreach (var player in lobbyList!.GetComponentsInChildren<MenuPlayerListed>())
                if (!player.forceCrown && player.transform.parent == lobbyList && player.transform is RectTransform row)
                    rows.Add(row);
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
        float lower = origin + (lobbyList ? 52f : 16f);
        float upper = origin + menuHeight - 16f;
        float anchor = lobbyList ? top : bottom;
        var (factor, offset) = Fit(bottom, top, lower, upper, anchor);
        if (Mathf.Approximately(factor, 1f) && Mathf.Approximately(offset, 0f))
            return;

        if (lobbyList)
            Resize(lobbyList!, anchor, factor, offset);
        else
            foreach (var row in rows)
                Resize(row, anchor, factor, offset);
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

    internal static void Install(Harmony harmony) => harmony.PatchAll(typeof(CorrectHitArea));
}
