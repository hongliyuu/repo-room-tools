namespace RoomTools.Game;

// 小地图 HUD 强制保持原版地图激活时，第三人称和灵魂出窍用它区分“玩家真的打开地图”和“仅渲染小地图”。
internal static class MapOverlayState
{
    internal static bool Active;
}
