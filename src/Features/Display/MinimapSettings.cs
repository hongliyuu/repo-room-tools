using BepInEx.Configuration;

namespace RoomTools.Features.Display;

// 小地图只影响本机 HUD，配置按客户端保存，不参与房主同步。
internal sealed class MinimapSettings
{
    internal MinimapSettings(ConfigFile config)
    {
        Enabled = config.Bind("Minimap", "Enabled", false, "Show the RoomTools minimap during gameplay.");
        Size = config.Bind("Minimap", "Size", 220,
            new ConfigDescription("Minimap size in pixels.", new AcceptableValueRange<int>(160, 360)));
        Opacity = config.Bind("Minimap", "Opacity", 78,
            new ConfigDescription("Minimap background opacity in percent.", new AcceptableValueRange<int>(25, 100)));
        ShowValuables = config.Bind("Minimap", "ShowValuables", true,
            "Show valuable markers that the team has already discovered.");
    }

    internal ConfigEntry<bool> Enabled { get; }
    internal ConfigEntry<int> Size { get; }
    internal ConfigEntry<int> Opacity { get; }
    internal ConfigEntry<bool> ShowValuables { get; }
}
