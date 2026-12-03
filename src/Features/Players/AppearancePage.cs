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

        var outOfBodyCard = MakeCard();
        outOfBodyCard.style.flexShrink = 0;
        scroll.Add(outOfBodyCard);
        outOfBodyCard.Add(MakeHeading(text["outOfBody"]));
        var outOfBodyControls = MakeActionRow();
        outOfBodyControls.style.justifyContent = Justify.SpaceBetween;
        outOfBodyControls.style.minHeight = ControlHeight + 4;
        outOfBodyCard.Add(outOfBodyControls);
        var outOfBodyToggle = AddCompactSwitch(outOfBodyControls, text["outOfBodyEnable"],
            outOfBody.Enabled.Value, enabled =>
            {
                if (outOfBody.Available)
                    outOfBody.Enabled.Value = enabled;
            });
        outOfBodyToggle.tooltip = text[outOfBody.Available ? "outOfBodyHelp" : "outOfBodyUnavailable"];
        var outOfBodyShortcutRow = MakeActionRow();
        outOfBodyShortcutRow.style.flexWrap = Wrap.NoWrap;
        outOfBodyShortcutRow.style.maxWidth = Length.Percent(100);
        var outOfBodyShortcutCaption = MakeLabel(text["settingsShortcuts"], BodyText, Ink);
        outOfBodyShortcutCaption.style.marginRight = 8;
        outOfBodyShortcutRow.Add(outOfBodyShortcutCaption);
        var outOfBodyShortcut = shortcutCapture.CreateFixedField(text["outOfBodyShortcut"], outOfBody.Shortcut);
        outOfBodyShortcutRow.Add(outOfBodyShortcut);
        outOfBodyControls.Add(outOfBodyShortcutRow);
        var outOfBodyVoiceRow = MakeActionRow();
        outOfBodyVoiceRow.style.marginTop = 4;
        outOfBodyCard.Add(outOfBodyVoiceRow);
        var outOfBodyVoice = AddCompactSwitch(outOfBodyVoiceRow, text["outOfBodyVoice"],
            outOfBody.VoiceFollow.Value, enabled =>
            {
                if (outOfBody.Available)
                    outOfBody.VoiceFollow.Value = enabled;
            });
        outOfBodyVoice.tooltip = text["outOfBodyVoiceHint"];
        var outOfBodyVoiceHint = MakeLabel(text["outOfBodyVoiceHint"], SmallText, Muted);
        outOfBodyVoiceHint.style.whiteSpace = WhiteSpace.Normal;
        outOfBodyCard.Add(outOfBodyVoiceHint);
        var outOfBodyHint = MakeLabel(text["outOfBodyHelp"], SmallText, Muted);
        outOfBodyHint.style.whiteSpace = WhiteSpace.Normal;
        outOfBodyCard.Add(outOfBodyHint);
        if (!outOfBody.Available)
        {
            var unavailable = MakeLabel(text["outOfBodyUnavailable"], SmallText, Muted);
            unavailable.style.whiteSpace = WhiteSpace.Normal;
            outOfBodyCard.Add(unavailable);
        }
        SetControlEnabled(outOfBodyToggle, outOfBody.Available);
        SetControlEnabled(outOfBodyShortcut, outOfBody.Available);
        SetControlEnabled(outOfBodyVoice, outOfBody.Available);
        RegisterCallback<AttachToPanelEvent>(_ =>
        {
            SetSwitchValue(outOfBodyToggle, outOfBody.Enabled.Value);
            SetSwitchValue(outOfBodyVoice, outOfBody.VoiceFollow.Value);
        });
    }
}
