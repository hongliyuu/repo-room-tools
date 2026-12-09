using System.Collections.Generic;
using BepInEx;
using BepInEx.Configuration;
using Photon.Realtime;
using RoomTools.Game;
using RoomTools.Localization;
using UnityEngine;
using UnityEngine.UIElements;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.Features.Rooms;

// 底部锚定的对局状态：提示在上，房间信息和玩家列表在下；提示出现时整块向上长，底部行不移动。
internal sealed class MatchStatusHud : VisualElement
{
    // 组与组之间统一用这个间距，提示、玩家名单、房间信息、快捷键提示之间保持一致。
    private const int BlockGap = 10;

    // 倒地与死亡共用的提示色，叠在场景上比菜单里的深红更亮。
    private static readonly Color DownColor = new Color32(255, 92, 92, 255);
    // 次要行压在场景上，用半透明白区分层级，不引入菜单里的深色文字。
    private static readonly Color SecondaryColor = new Color(1f, 1f, 1f, 0.72f);
    // 玩家行里血量用绿、距离用黄，都是叠在场景上的亮色，比半透明白更容易扫到。
    private static readonly string HealthHex = "#" + ColorUtility.ToHtmlStringRGBA(new Color32(143, 214, 154, 255));
    private static readonly string DistanceHex = "#" + ColorUtility.ToHtmlStringRGBA(new Color32(232, 201, 122, 255));
    private readonly UiText text;
    private readonly MatchStatusSettings settings;
    private readonly ConfigEntry<KeyboardShortcut> toggleShortcut;
    private readonly Label notice;
    private readonly Label info;
    private readonly Label shortcutHint;
    private readonly VisualElement playerList;
    private readonly List<Label> rows = new();
    private readonly List<PlayerSummary> roster = new();
    private string? noticeText;
    private float noticeStarted;
    private Room? lastRoom;

    internal MatchStatusHud(UiText text, MatchStatusSettings settings, ConfigEntry<KeyboardShortcut> toggleShortcut)
    {
        this.text = text;
        this.settings = settings;
        this.toggleShortcut = toggleShortcut;
        pickingMode = PickingMode.Ignore;
        style.position = Position.Absolute;
        style.bottom = 16;
        style.maxWidth = Length.Percent(46);
        style.flexDirection = FlexDirection.Column;
        style.display = DisplayStyle.None;

        notice = MakeLabel(string.Empty, 14, Color.white);
        notice.style.textShadow = Shadow;
        notice.style.whiteSpace = WhiteSpace.Normal;
        notice.style.display = DisplayStyle.None;
        Add(notice);

        // 房间名、人数、类型和加入状态并成一排，压在玩家列表下方，留出间距和名单分开。
        info = MakeLabel(string.Empty, 14, Color.white);
        info.style.textShadow = Shadow;
        info.style.whiteSpace = WhiteSpace.Normal;
        info.style.marginTop = BlockGap;
        info.style.display = DisplayStyle.None;

        playerList = new VisualElement { pickingMode = PickingMode.Ignore };
        playerList.style.flexDirection = FlexDirection.Column;
        playerList.style.marginTop = BlockGap;
        playerList.style.display = DisplayStyle.None;
        Add(playerList);
        Add(info);

        shortcutHint = MakeLabel(string.Empty, 12, SecondaryColor);
        shortcutHint.style.textShadow = Shadow;
        shortcutHint.style.marginTop = BlockGap;
        shortcutHint.style.display = DisplayStyle.None;
        Add(shortcutHint);

        style.left = 16;
    }

    internal void ShowPlayerJoined(string name) => ShowNotice(text.Format("playerJoinedNotice", NoticeName(name)));

    internal void ShowPlayerLeft(string name) => ShowNotice(text.Format("playerLeftNotice", NoticeName(name)));

    // 昵称缺失时用占位名，避免提示只剩「加入了房间」。
    private string NoticeName(string name) => string.IsNullOrWhiteSpace(name) ? text["unnamed"] : name;

    internal void Refresh(Room? current)
    {
        lastRoom = current;
        bool enabled = settings.Enabled.Value;
        ApplyCorner();

        bool hasNotice = enabled && settings.Notices.Value && noticeText != null
            && Time.unscaledTime - noticeStarted < settings.NoticeSeconds.Value;
        if (!hasNotice)
            noticeText = null;
        notice.text = noticeText ?? string.Empty;
        notice.style.display = hasNotice ? DisplayStyle.Flex : DisplayStyle.None;

        bool hasRoom = enabled && settings.Room.Value && current != null;
        info.style.display = hasRoom ? DisplayStyle.Flex : DisplayStyle.None;
        if (hasRoom)
            info.text = DescribeRoomLine(text, current!);

        // 大厅菜单自带玩家面板，这里不再重复列出。
        bool hasPlayers = enabled && settings.Players.Value && !InLobbyMenu() && ShowPlayers();
        playerList.style.display = hasPlayers ? DisplayStyle.Flex : DisplayStyle.None;

        bool hasShortcut = enabled && settings.Shortcut.Value;
        shortcutHint.style.display = hasShortcut ? DisplayStyle.Flex : DisplayStyle.None;
        if (hasShortcut)
            shortcutHint.text = text.Format("matchStatusShortcutHint",
                text.ShortcutCaption(toggleShortcut.Value, false));

        style.display = enabled && (hasNotice || hasRoom || hasPlayers || hasShortcut)
            ? DisplayStyle.Flex : DisplayStyle.None;
    }

    // 大厅菜单场景：RunManager 可能尚未就绪，先判空再问关卡。
    private static bool InLobbyMenu() => RunManager.instance && SemiFunc.RunIsLobbyMenu();

    // 每行一个玩家：名字后跟当前血量（100HP）和距本机距离，倒地/死亡显示状态并整行变色。
    private bool ShowPlayers()
    {
        roster.Clear();
        PlayerRoster.ReadInto(roster);
        SetRowCount(roster.Count);
        bool showHealth = settings.PlayerHealth.Value;
        bool showDistance = settings.PlayerDistance.Value;
        for (int i = 0; i < roster.Count; i++)
        {
            var player = roster[i];
            bool down = player.Life == PlayerLife.Dead || player.Life == PlayerLife.Dying;
            rows[i].text = DescribePlayer(player, showHealth, showDistance);
            if (down)
                rows[i].style.color = DownColor;
            else
                rows[i].style.color = Color.white;
        }
        return roster.Count > 0;
    }

    private string DescribePlayer(PlayerSummary player, bool showHealth, bool showDistance)
    {
        // 房主跟在名字后面，和菜单里玩家列表的写法一致；其余状态文案沿用同一条名字。
        string name = player.IsHost ? text.Format("matchStatusPlayerHost", player.Name) : player.Name;
        if (player.Life == PlayerLife.Dead)
            return text.Format("matchStatusPlayerDead", name);
        if (player.Life == PlayerLife.Dying)
            return text.Format("matchStatusPlayerDown", name);

        // 名字纯白、血量绿、距离黄，一行三档颜色，不用靠透明度区分。
        string health = string.Empty;
        if (showHealth && player.Health is { } hp)
            health = text.Format("matchStatusPlayerHealth", string.Empty, hp.Current).Trim();
        string distance = string.Empty;
        if (showDistance && player.Distance is float meters)
            distance = text.Format("matchStatusPlayerDistance", Mathf.RoundToInt(meters)).Trim();

        if (health.Length == 0 && distance.Length == 0)
            return name;

        string line = $"<color=#FFFFFF>{name}</color>";
        if (health.Length > 0)
            line += $"<color={HealthHex}>  {health}</color>";
        if (distance.Length > 0)
            line += $"<color={DistanceHex}>  {distance}</color>";
        return line;
    }

    // 行元素按人数复用，避免每次刷新重建。
    private void SetRowCount(int count)
    {
        while (rows.Count < count)
        {
            var row = MakeLabel(string.Empty, 14, Color.white);
            // 血量与距离靠富文本单独压暗，需要开启富文本解析。
            row.enableRichText = true;
            row.style.textShadow = Shadow;
            row.style.whiteSpace = WhiteSpace.Normal;
            rows.Add(row);
            playerList.Add(row);
        }
        for (int i = rows.Count - 1; i >= count; i--)
        {
            playerList.Remove(rows[i]);
            rows.RemoveAt(i);
        }
    }

    private void ShowNotice(string message)
    {
        if (!settings.Enabled.Value || !settings.Notices.Value)
            return;
        noticeText = message;
        noticeStarted = Time.unscaledTime;
        // 事件随时可能到达，立即刷新一次，不必等下一轮房间检查。
        Refresh(lastRoom);
    }

    private void ApplyCorner()
    {
        if (settings.Corner.Value == MatchStatusCorner.BottomRight)
        {
            style.left = StyleKeyword.Auto;
            style.right = 16;
        }
        else
        {
            style.left = 16;
            style.right = StyleKeyword.Auto;
        }
    }

    // 私人房没有自定义房名，退回房间类型，不显示「未命名房间」。
    internal static string DescribeRoomTitle(UiText text, Room current) =>
        RoomControls.PublicRoomName(current) ?? text[RoomControls.RoomTypeKey(current)];

    // 房名、人数、类型和加入状态并成一排；没有自定义房名时用「私人房 / 公开房」占位。
    internal static string DescribeRoomLine(UiText text, Room current)
    {
        string body = $"{DescribeOccupancy(text, current)}  ·  {text[RoomControls.RoomTypeKey(current)]}"
            + $"  ·  {text[RoomControls.JoinStatusKey(current)]}";
        string? name = RoomControls.PublicRoomName(current);
        return $"{name ?? FallbackRoomTitle(text, current)}  ·  {body}";
    }

    private static string FallbackRoomTitle(UiText text, Room current) =>
        text[RoomControls.RoomTypeKey(current) switch
        {
            "roomPrivate" => "roomTitlePrivate",
            "roomPublic" => "roomTitlePublic",
            _ => "roomTitleUnknown",
        }];

    internal static string DescribeOccupancy(UiText text, Room current) =>
        current.MaxPlayers > 0 ? text.Format("roomOccupancy", current.PlayerCount, current.MaxPlayers)
            : text.Format("roomOccupancyUnlimited", current.PlayerCount);

    private static TextShadow Shadow => new() { offset = new Vector2(0, 1), blurRadius = 1, color = new Color(0, 0, 0, 0.75f) };
}
