using RoomTools.Game;
using RoomTools.Localization;
using RoomTools.UI.Controls.Fields;
using UnityEngine.UIElements;
using static RoomTools.UI.Controls.Fields.SliderFields;
using static RoomTools.UI.Controls.Fields.ToggleFields;
using static RoomTools.UI.Controls.ListControls;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.Features.Players;

internal sealed class AppearancePage : VisualElement
{
    internal AppearancePage(UiText text, ThirdPersonCamera view, ShortcutCapture shortcutCapture)
    {
        style.flexGrow = 1;
        style.minHeight = 0;
        Add(MakePageTitle(text["appearancePage"]));
        var scroll = MakeScrollView(page: true);
        Add(scroll);
        var card = MakeCard();
        card.style.flexShrink = 0;
        scroll.Add(card);
        card.Add(MakeHeading(text["appearanceView"]));

        var controls = MakeActionRow();
        controls.style.justifyContent = Justify.SpaceBetween;
        controls.style.minHeight = ControlHeight + 4;
        card.Add(controls);
        var toggle = AddCompactSwitch(controls, text["thirdPerson"], view.Enabled.Value, enabled =>
        {
            if (view.Available)
                view.Enabled.Value = enabled;
        });
        toggle.tooltip = text[view.Available ? "thirdPersonHelp" : "thirdPersonUnavailable"];
        var shortcutRow = MakeActionRow();
        shortcutRow.style.flexWrap = Wrap.NoWrap;
        shortcutRow.style.maxWidth = Length.Percent(100);
        var shortcutCaption = MakeLabel(text["settingsShortcuts"], BodyText, Ink);
        shortcutCaption.style.marginRight = 8;
        shortcutRow.Add(shortcutCaption);
        var shortcut = shortcutCapture.CreateFixedField(text["thirdPersonShortcut"], view.Shortcut);
        shortcutRow.Add(shortcut);
        controls.Add(shortcutRow);

        string FormatDistance(int value) => text.Format("thirdPersonMeters", (value * 0.1f).ToString("0.0"));
        var (slider, readout) = AddSliderRow(card, text["thirdPersonDistance"], view.Distance.Value,
            ThirdPersonCamera.MinimumDistance, ThirdPersonCamera.MaximumDistance, FormatDistance, value =>
            {
                if (view.Available)
                    view.Distance.Value = value;
            });

        if (!view.Available)
        {
            var unavailable = MakeLabel(text["thirdPersonUnavailable"], SmallText, Muted);
            unavailable.style.whiteSpace = WhiteSpace.Normal;
            card.Add(unavailable);
        }
        SetControlEnabled(toggle, view.Available);
        SetControlEnabled(slider, view.Available);
        SetControlEnabled(shortcut, view.Available);
        RegisterCallback<AttachToPanelEvent>(_ =>
        {
            SetSwitchValue(toggle, view.Enabled.Value);
            SetSliderReadout(slider, readout, view.Distance.Value, FormatDistance);
        });
    }
}
