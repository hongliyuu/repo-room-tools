using BepInEx.Configuration;

namespace RoomTools.Features.Rooms;

internal enum MatchStatusCorner
{
    BottomLeft,
    BottomRight
}

// 对局状态 HUD 只影响本机显示；位置、内容和提示时长都按客户端保存。
internal sealed class MatchStatusSettings
{
    internal MatchStatusSettings(ConfigFile config)
    {
        Enabled = config.Bind("MatchStatus", "Enabled", true, "Show the match status HUD during gameplay.");
        Corner = config.Bind("MatchStatus", "Corner", MatchStatusCorner.BottomLeft,
            "Screen corner for the match status HUD.");
        Room = config.Bind("MatchStatus", "Room", true, "Show room name, occupancy and join status.");
        Players = config.Bind("MatchStatus", "Players", true, "Show the player list with health or life state.");
        PlayerHealth = config.Bind("MatchStatus", "PlayerHealth", true, "Show each player's current HP in the player list.");
        PlayerDistance = config.Bind("MatchStatus", "PlayerDistance", true,
            "Show each player's distance from you in the player list.");
        Notices = config.Bind("MatchStatus", "Notices", true, "Show player join and leave notices.");
        Shortcut = config.Bind("MatchStatus", "ShortcutHint", true,
            "Show the RoomTools panel shortcut under the match status HUD.");
        NoticeSeconds = config.Bind("MatchStatus", "NoticeSeconds", 10,
            new ConfigDescription("How long join and leave notices stay visible, in seconds.",
                new AcceptableValueRange<int>(1, 30)));
    }

    internal ConfigEntry<bool> Enabled { get; }
    internal ConfigEntry<MatchStatusCorner> Corner { get; }
    internal ConfigEntry<bool> Room { get; }
    internal ConfigEntry<bool> Players { get; }
    internal ConfigEntry<bool> PlayerHealth { get; }
    internal ConfigEntry<bool> PlayerDistance { get; }
    internal ConfigEntry<bool> Notices { get; }
    internal ConfigEntry<bool> Shortcut { get; }
    internal ConfigEntry<int> NoticeSeconds { get; }
}
