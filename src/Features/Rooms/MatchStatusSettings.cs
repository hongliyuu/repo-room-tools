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
        Haul = config.Bind("MatchStatus", "Haul", true, "Show collected value and the level's total valuable value.");
        Notices = config.Bind("MatchStatus", "Notices", true, "Show player join and leave notices.");
        NoticeSeconds = config.Bind("MatchStatus", "NoticeSeconds", 10,
            new ConfigDescription("How long join and leave notices stay visible, in seconds.",
                new AcceptableValueRange<int>(1, 30)));
    }

    internal ConfigEntry<bool> Enabled { get; }
    internal ConfigEntry<MatchStatusCorner> Corner { get; }
    internal ConfigEntry<bool> Room { get; }
    internal ConfigEntry<bool> Haul { get; }
    internal ConfigEntry<bool> Notices { get; }
    internal ConfigEntry<int> NoticeSeconds { get; }
}
