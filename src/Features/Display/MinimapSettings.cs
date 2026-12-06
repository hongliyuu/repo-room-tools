using BepInEx.Configuration;

namespace RoomTools.Features.Display;

// 小地图只影响本机 HUD，配置按客户端保存，不参与房主同步。
internal sealed class MinimapSettings
{
    internal MinimapSettings(ConfigFile config)
    {
        Enabled = config.Bind("Minimap", "Enabled", false, "Show the native map camera in the HUD during gameplay.");
        Size = config.Bind("Minimap", "Size", 320,
            new ConfigDescription("Minimap size in pixels.", new AcceptableValueRange<int>(160, 600)));
        PositionX = config.Bind("Minimap", "PositionX", 1,
            new ConfigDescription("Horizontal position in percent of the screen.", new AcceptableValueRange<int>(0, 95)));
        PositionY = config.Bind("Minimap", "PositionY", 20,
            new ConfigDescription("Vertical position in percent of the screen.", new AcceptableValueRange<int>(0, 95)));
        Opacity = config.Bind("Minimap", "Opacity", 90,
            new ConfigDescription("Minimap opacity in percent.", new AcceptableValueRange<int>(25, 100)));
    }

    internal ConfigEntry<bool> Enabled { get; }
    internal ConfigEntry<int> Size { get; }
    internal ConfigEntry<int> PositionX { get; }
    internal ConfigEntry<int> PositionY { get; }
    internal ConfigEntry<int> Opacity { get; }
}
