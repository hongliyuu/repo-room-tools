using RoomTools.Game;
using RoomTools.Localization;
using RoomTools.UI.Controls;
using RoomTools.UI.Controls.Fields;
using UnityEngine.UIElements;
using static RoomTools.UI.Controls.Fields.SliderFields;
using static RoomTools.UI.Controls.Fields.ToggleFields;
using static RoomTools.UI.Controls.ListControls;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.Features.Players;

internal sealed class AppearancePage : VisualElement
{
    internal AppearancePage(UiText text, ThirdPersonCamera view, OutOfBodyCamera outOfBody,
        ShortcutCapture shortcutCapture)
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

        var thirdPersonRow = new ShortcutToggleRow(text["thirdPerson"], view.Enabled.Value, enabled =>
        {
            if (view.Available)
                view.Enabled.Value = enabled;
        }, text["settingsShortcuts"], shortcutCapture.CreateFixedField(text["thirdPersonShortcut"], view.Shortcut));
        card.Add(thirdPersonRow);
        var toggle = thirdPersonRow.Toggle;
        var shortcut = thirdPersonRow.ShortcutField;
        toggle.tooltip = text["thirdPersonHelp"];

        string FormatDistance(int value) => text.Format("thirdPersonMeters", (value * 0.1f).ToString("0.0"));
        var (slider, readout) = AddSliderRow(card, text["thirdPersonDistance"], view.Distance.Value,
            ThirdPersonCamera.MinimumDistance, ThirdPersonCamera.MaximumDistance, FormatDistance, value =>
            {
                if (view.Available)
                    view.Distance.Value = value;
            });

        thirdPersonRow.SetControlsEnabled(view.Available);
        SetControlEnabled(slider, view.Available);
        RegisterCallback<AttachToPanelEvent>(_ =>
        {
            SetSwitchValue(toggle, view.Enabled.Value);
            SetSliderReadout(slider, readout, view.Distance.Value, FormatDistance);
        });

        var outOfBodyCard = MakeCard();
        outOfBodyCard.style.flexShrink = 0;
        scroll.Add(outOfBodyCard);
        outOfBodyCard.Add(MakeHeading(text["outOfBody"]));
        var outOfBodyRow = new ShortcutToggleRow(text["outOfBodyEnable"],
            outOfBody.Enabled.Value, enabled =>
            {
                if (outOfBody.Available)
                    outOfBody.Enabled.Value = enabled;
            }, text["settingsShortcuts"], shortcutCapture.CreateFixedField(text["outOfBodyShortcut"], outOfBody.Shortcut));
        outOfBodyCard.Add(outOfBodyRow);
        var outOfBodyToggle = outOfBodyRow.Toggle;
        var outOfBodyShortcut = outOfBodyRow.ShortcutField;
        outOfBodyToggle.tooltip = text["outOfBodyHelp"];
        var outOfBodyHint = MakeLabel(text["outOfBodyHelp"], SmallText, Muted);
        outOfBodyHint.style.whiteSpace = WhiteSpace.Normal;
        outOfBodyCard.Add(outOfBodyHint);
        outOfBodyRow.SetControlsEnabled(outOfBody.Available);
        RegisterCallback<AttachToPanelEvent>(_ => SetSwitchValue(outOfBodyToggle, outOfBody.Enabled.Value));
    }
}
