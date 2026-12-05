using UnityEngine;
using UnityEngine.UIElements;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.UI.Controls;

// 状态栏固定展示身份、房间、场景和同步状态，不参与业务权限判断。
internal sealed class StatusBar : VisualElement
{
    private readonly Label identity;
    private readonly Label room;
    private readonly Label scene;
    private readonly Label sync;

    internal StatusBar()
    {
        style.flexDirection = FlexDirection.Row;
        style.flexWrap = Wrap.Wrap;
        style.alignItems = Align.Center;
        style.flexShrink = 0;
        style.paddingLeft = style.paddingRight = 10;
        style.paddingTop = style.paddingBottom = 5;
        style.backgroundColor = Surface;
        style.borderTopWidth = style.borderBottomWidth = 1;
        style.borderTopColor = style.borderBottomColor = Divider;

        identity = AddValue();
        room = AddValue();
        scene = AddValue();
        sync = AddValue();
    }

    internal void SetValues(string? identityText, string? roomText, string? sceneText, string? syncText)
    {
        identity.text = identityText ?? string.Empty;
        room.text = roomText ?? string.Empty;
        scene.text = sceneText ?? string.Empty;
        sync.text = syncText ?? string.Empty;
    }

    private Label AddValue()
    {
        var value = MakeLabel(string.Empty, SmallText, Muted);
        value.style.marginRight = 14;
        value.style.maxWidth = Length.Percent(100);
        Truncate(value);
        Add(value);
        return value;
    }
}

