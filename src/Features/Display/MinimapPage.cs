using RoomTools.Localization;
using RoomTools.UI.Controls;
using UnityEngine.UIElements;
using static RoomTools.UI.Controls.Buttons;
using static RoomTools.UI.Controls.Fields.SliderFields;
using static RoomTools.UI.Controls.Fields.ToggleFields;
using static RoomTools.UI.Controls.ListControls;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.Features.Display;

// 小地图设置只保存在本机，位置和大小直接作用于 HUD。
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
        var (size, sizeValue) = AddSliderRow(body, text["minimapSize"], settings.Size.Value, 160, 600,
            value => $"{value} px", value => settings.Size.Value = value);
        var (positionX, positionXValue) = AddSliderRow(body, text["minimapPositionX"], settings.PositionX.Value, 0, 95,
            value => $"{value}%", value => settings.PositionX.Value = value);
        var (positionY, positionYValue) = AddSliderRow(body, text["minimapPositionY"], settings.PositionY.Value, 0, 95,
            value => $"{value}%", value => settings.PositionY.Value = value);
        var (opacity, opacityValue) = AddSliderRow(body, text["minimapOpacity"], settings.Opacity.Value, 25, 100,
            value => $"{value}%", value => settings.Opacity.Value = value);

        // 位置恢复按钮放在位置滑条下方，保持紧凑宽度，不占满整行。
        var reset = MakeButton(text["minimapResetPosition"], () =>
        {
            settings.PositionX.Value = 1;
            settings.PositionY.Value = 20;
            positionX.SetValueWithoutNotify(1);
            positionXValue.text = "1%";
            positionY.SetValueWithoutNotify(20);
            positionYValue.text = "20%";
        });
        reset.style.width = 112;
        reset.style.flexGrow = 0;
        reset.style.alignSelf = Align.FlexStart;
        reset.style.marginTop = 4;
        body.Add(reset);

        // 只在页面挂载时回填一次；定时回填会在拖动滑条时把滑块拉回旧值。
        body.RegisterCallback<AttachToPanelEvent>(_ => Refresh());

        void Refresh()
        {
            size.SetValueWithoutNotify(settings.Size.Value);
            sizeValue.text = $"{settings.Size.Value} px";
            positionX.SetValueWithoutNotify(settings.PositionX.Value);
            positionXValue.text = $"{settings.PositionX.Value}%";
            positionY.SetValueWithoutNotify(settings.PositionY.Value);
            positionYValue.text = $"{settings.PositionY.Value}%";
            opacity.SetValueWithoutNotify(settings.Opacity.Value);
            opacityValue.text = $"{settings.Opacity.Value}%";
        }
    }
}
