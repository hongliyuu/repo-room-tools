using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Photon.Pun;
using Photon.Realtime;
using UnityEngine;

namespace RoomTools.Game;

internal sealed class NativePlayerListLayout
{
    private static readonly FieldInfo? PauseSliders = AccessTools.Field(typeof(MenuPageEsc), "playerMicGainSliders");
    private static readonly FieldInfo? MenuHeight = AccessTools.Field(typeof(MenuManager), "screenUIHeight");
    private static readonly FieldInfo? MenuWidth = AccessTools.Field(typeof(MenuManager), "screenUIWidth");
    private static readonly FieldInfo? MenuHeader = AccessTools.Field(typeof(MenuPage), "menuHeader");
    private static readonly FieldInfo? RoomName = AccessTools.Field(typeof(MenuPageLobby), "roomNameText");
    private static readonly FieldInfo? PlayerAvatarField = AccessTools.Field(typeof(MenuPlayerListed), "playerAvatar");
    private static readonly FieldInfo? PlayerNameField = AccessTools.Field(typeof(MenuPlayerListed), "playerName");
    private readonly Dictionary<RectTransform, (Vector3 Position, Vector3 Scale)> resized = new();
    private readonly Dictionary<MenuPlayerListed, ColumnSlot> placements = new();
    private readonly Dictionary<MenuPlayerListed, Vector3> rowScales = new();
    private Component? rightPanel;
    private const float ColumnGap = 8f;
    private float lineSpacing = 32f;
    private float rowScale = 1f;
    private readonly List<RectTransform> rows = new();
    private MenuPage? lastPage;
    private float nextUpdate;
    private int lobbySignature = -1;

    internal static NativePlayerListLayout? Instance { get; set; }

    internal void Refresh(MenuPage? page)
    {
        if (page == lastPage && Time.unscaledTime < nextUpdate)
            return;
        nextUpdate = Time.unscaledTime + 0.25f;

        MenuPageLobby? lobby = null;
        bool lobbyPage = page && page.TryGetComponent<MenuPageLobby>(out lobby) && lobby.playerListTransform;
        int signature = lobbyPage ? LobbySignature(lobby!) : -1;
        // 两列位置由每帧 Postfix 保持；名单没变时不要重复 Restore/缩放，否则会闪。
        if (page == lastPage && lobbyPage && signature == lobbySignature)
            return;

        lastPage = page;
        lobbySignature = signature;
        Restore();
        rows.Clear();
        if (!page || !page!.isActiveAndEnabled || !MenuManager.instance
            || MenuHeight?.GetValue(MenuManager.instance) is not int menuHeight)
            return;

        if (lobbyPage)
        {
            FitLobby(page, lobby!, menuHeight);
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
        var players = new List<MenuPlayerListed>();
        foreach (var player in list.GetComponentsInChildren<MenuPlayerListed>())
        {
            if (player.forceCrown || player.transform.parent != list || player.transform is not RectTransform row)
                continue;
            players.Add(player);
            top = Mathf.Max(top, row.position.y + row.rect.yMax * row.lossyScale.y);
            bottom = Mathf.Min(bottom, row.position.y + row.rect.yMin * row.lossyScale.y);
        }
        if (players.Count == 0)
            return;

        // 房主固定第一行，其余玩家按两列排列；原版每帧会重置 localPosition，由 Postfix 覆盖。
        int hostIndex = players.FindIndex(IsHost);
        if (hostIndex > 0)
        {
            var host = players[hostIndex];
            players.RemoveAt(hostIndex);
            players.Insert(0, host);
        }
        placements.Clear();
        for (int i = 0; i < players.Count; i++)
        {
            var player = players[i];
            if (!rowScales.ContainsKey(player))
                rowScales[player] = player.transform.localScale;
            // 左列先填满 10 人，再从右列顶部继续。
            placements[player] = new ColumnSlot(i < 10 ? 0 : 1, i < 10 ? i : i - 10);
        }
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

        // 行高固定，用间距把左列铺满黑色面板；房主在第一行，从左上往下。
        // 两列都按最多 10 行排，行距按可用高度反算；一行的高度不够时整行等比缩小，保证最后一行不压到按钮上。
        int rows = Mathf.Max(Mathf.Min(10, players.Count), players.Count - 10);
        float scale = Mathf.Max(0.01f, Mathf.Abs(list.lossyScale.y));
        float available = Mathf.Max(0f, upper - lower);
        lineSpacing = Mathf.Clamp(available / scale / rows, 16f, 76f);
        rowScale = Mathf.Min(1f, lineSpacing * 0.85f / ContentHeight(players[0]));
        // 用列表矩形顶边对齐，不能读行的世界坐标：原版每帧会把行放回自己的位置，读到的值不是最终行位。
        float listTop = list.position.y + list.rect.yMax * list.lossyScale.y;
        Resize(list, list.position.y, 1f, upper - listTop);
        EnsureRightPanel(list, players.Count);

        void ReserveHeader(Component? label)
        {
            if (label && label.gameObject.activeInHierarchy && label.transform is RectTransform rect)
                upper = Mathf.Min(upper, rect.TransformPoint(0, rect.rect.yMin, 0).y - gap);
        }
    }

    // 行的可见高度（行底板）；行矩形本身有 200 高，上方大半是空白，不能拿来当行高。
    private static float ContentHeight(MenuPlayerListed player) =>
        player.transform.Find("Panel") is RectTransform panel
            ? panel.rect.height * panel.localScale.y
            : 32f;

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
        foreach (var (row, scale) in rowScales)
            if (row)
                row.transform.localScale = scale;
        rowScales.Clear();
        placements.Clear();
        DestroyRightPanel();
        lineSpacing = 32f;
        rowScale = 1f;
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

    private static bool IsHost(MenuPlayerListed player) =>
        PlayerAvatarField?.GetValue(player) is PlayerAvatar avatar
        && avatar.photonView && avatar.photonView.Owner == PhotonNetwork.MasterClient;

    private static int LobbySignature(MenuPageLobby lobby)
    {
        int count = 0;
        foreach (var player in lobby.playerListTransform.GetComponentsInChildren<MenuPlayerListed>())
            if (!player.forceCrown && player.transform.parent == lobby.playerListTransform)
                count++;
        return count * 1000 + (PhotonNetwork.MasterClient?.ActorNumber ?? 0);
    }

    // 右列没有原生左侧面板背景，补一块同样宽度的半透明底板，避免文字直接压在场景上。
    private void EnsureRightPanel(RectTransform list, int totalPlayers)
    {
        int rightCount = Mathf.Max(0, totalPlayers - 10);
        if (rightCount == 0)
        {
            DestroyRightPanel();
            return;
        }

        if (!rightPanel)
        {
            var imageType = FindImageType();
            if (imageType == null)
                return;
            var go = new GameObject("RoomToolsLobbyRightPanel", typeof(RectTransform));
            go.transform.SetParent(list, false);
            rightPanel = go.AddComponent(imageType);
            imageType.GetProperty("raycastTarget")?.SetValue(rightPanel, false);
            imageType.GetProperty("color")?.SetValue(rightPanel, new Color(0.02f, 0.025f, 0.035f, 0.72f));
        }
        rightPanel.transform.SetAsFirstSibling();
        float width = MenuManager.instance && MenuWidth?.GetValue(MenuManager.instance) is int menuWidth
            ? menuWidth
            : Screen.width;
        float columnWidth = Mathf.Max(120f, (width - ColumnGap) * 0.5f);
        var rect = rightPanel.transform as RectTransform;
        if (!rect)
            return;
        rect.anchorMin = rect.anchorMax = new Vector2(0f, 1f);
        rect.pivot = new Vector2(0f, 1f);
        rect.anchoredPosition = new Vector2(columnWidth + ColumnGap, 0f);
        rect.sizeDelta = new Vector2(columnWidth, Mathf.Min(rightCount, 10) * lineSpacing + 6f);
    }

    private static Type? FindImageType()
    {
        var type = Type.GetType("UnityEngine.UI.Image, UnityEngine.UI");
        if (type != null)
            return type;
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            if ((type = assembly.GetType("UnityEngine.UI.Image")) != null)
                return type;
        return null;
    }

    private void DestroyRightPanel()
    {
        if (!rightPanel)
            return;
        UnityEngine.Object.Destroy(rightPanel.gameObject);
        rightPanel = null;
    }

    internal void Place(MenuPlayerListed player)
    {
        if (!placements.TryGetValue(player, out var slot))
            return;
        var parent = player.transform.parent as RectTransform;
        // 两列按整个屏幕宽度分配，而不是列表左侧阴影面板的宽度。
        float width = MenuManager.instance && MenuWidth?.GetValue(MenuManager.instance) is int menuWidth
            ? menuWidth
            : Screen.width;
        if (width <= 1f)
            width = parent ? parent.rect.width * 2f : 1920f;
        float gap = ColumnGap;
        float columnWidth = Mathf.Max(120f, (width - gap) * 0.5f);
        float nativeWidth = player.transform is RectTransform rect ? rect.rect.width : 0f;
        // 行矩形高 200 但内容全挤在 pivot 附近，拿名字条顶边当行的视觉上沿；pivot 在底边时 local 0 是面板底。
        float contentTop = 0f;
        if (PlayerNameField?.GetValue(player) is Component name && name.transform is RectTransform nameRect)
            contentTop = (nameRect.localPosition.y + nameRect.rect.yMax * nameRect.localScale.y) * rowScale;
        float listTop = parent ? parent.rect.yMax : 0f;
        float x = slot.Column * (columnWidth + gap);
        float y = listTop - contentTop - slot.Line * lineSpacing;
        player.transform.localPosition = new Vector3(x, y, 0f);
        var scale = player.transform.localScale;
        scale.x = nativeWidth > 1f ? columnWidth / nativeWidth : 0.5f;
        scale.y = rowScale;
        player.transform.localScale = scale;
    }

    private readonly struct ColumnSlot
    {
        internal ColumnSlot(int column, int line)
        {
            Column = column;
            Line = line;
        }

        internal int Column { get; }
        internal int Line { get; }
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

    [HarmonyPatch(typeof(MenuPlayerListed), "Update")]
    private static class PositionLobbyRows
    {
        private static void Postfix(MenuPlayerListed __instance)
        {
            if (__instance.forceCrown || !SemiFunc.RunIsLobbyMenu())
                return;
            Instance?.Place(__instance);
        }
    }

    internal static void Install(Harmony harmony)
    {
        harmony.PatchAll(typeof(CorrectHitArea));
        harmony.PatchAll(typeof(PositionLobbyRows));
        harmony.PatchAll(typeof(RestoreBeforeAddingPlayer));
    }
}
