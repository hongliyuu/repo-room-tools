using RoomTools.Localization;
using RoomTools.UI.Controls;
using UnityEngine.UIElements;
using static RoomTools.UI.Controls.Fields.SliderFields;
using static RoomTools.UI.Controls.Fields.ToggleFields;
using static RoomTools.UI.Controls.ListControls;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.Features.Display;

// 小地图设置只保存在本机，不参与房主同步；页面不显示其他玩家的地图状态。
internal sealed class MinimapPage : VisualElement
{
    internal MinimapPage(UiText text, MinimapSettings settings)
    {
        style.flexGrow = 1;
        style.minHeight = 0;
        var scroll = MakeScrollView(page: true);
        Add(scroll);

        var card = new SectionCard(text["minimapPage"]);
        card.style.flexShrink = 0;
        scroll.Add(card);
        var body = card.Body;

        AddCompactSwitch(body, text["minimapEnable"], settings.Enabled.Value, value => settings.Enabled.Value = value);
        var (size, sizeValue) = AddSliderRow(body, text["minimapSize"], settings.Size.Value, 160, 360,
            value => $"{value} px", value => settings.Size.Value = value);
        var (opacity, opacityValue) = AddSliderRow(body, text["minimapOpacity"], settings.Opacity.Value, 25, 100,
            value => $"{value}%", value => settings.Opacity.Value = value);
        AddCompactSwitch(body, text["minimapValuables"], settings.ShowValuables.Value,
            value => settings.ShowValuables.Value = value);

        var notice = MakeLabel(text["minimapHint"], SmallText, Muted);
        notice.style.whiteSpace = WhiteSpace.Normal;
        body.Add(notice);

        body.RegisterCallback<AttachToPanelEvent>(_ => Refresh());
        body.schedule.Execute(Refresh).Every(500);

        void Refresh()
        {
            size.SetValueWithoutNotify(settings.Size.Value);
            sizeValue.text = $"{settings.Size.Value} px";
            opacity.SetValueWithoutNotify(settings.Opacity.Value);
            opacityValue.text = $"{settings.Opacity.Value}%";
        }
    }
}
