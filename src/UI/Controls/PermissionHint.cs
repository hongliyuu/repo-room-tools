using UnityEngine;
using UnityEngine.UIElements;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.UI.Controls;

// 权限和同步原因统一使用辅助文字，避免页面各自定义禁用说明样式。
internal sealed class PermissionHint : Label
{
    internal PermissionHint(string message, Color? color = null)
        : base(message)
    {
        enableRichText = false;
        style.fontSize = SmallText;
        style.color = color ?? Muted;
        style.whiteSpace = WhiteSpace.Normal;
        style.marginTop = 4;
        style.marginBottom = 4;
    }

    internal void SetMessage(string? message)
    {
        text = message ?? string.Empty;
        style.display = string.IsNullOrWhiteSpace(message) ? DisplayStyle.None : DisplayStyle.Flex;
    }
}

