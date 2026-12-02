using RoomTools.Game;
using RoomTools.Localization;
using RoomTools.UI.Controls.Fields;
using UnityEngine;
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
        card.Add(controls);
        var toggle = MakeCheckbox(text["thirdPerson"], enabled =>
        {
            if (view.Available)
                view.Enabled.Value = enabled;
        });
        controls.Add(toggle);
        var captureHint = MakeLabel(string.Empty, SmallText, Muted);
        captureHint.style.whiteSpace = WhiteSpace.Normal;
        captureHint.style.display = DisplayStyle.None;
        var shortcut = shortcutCapture.CreateButton(view.Shortcut, captureHint, 128);
        controls.Add(shortcut);
        card.Add(captureHint);

        var row = MakeControlRow(card, text["thirdPersonDistance"]);
        var distanceControls = MakeActionRow();
        distanceControls.style.flexWrap = Wrap.NoWrap;
        distanceControls.style.width = 212;
        distanceControls.style.maxWidth = Length.Percent(100);
        row.Add(distanceControls);
        var slider = MakeNumberControl(string.Empty, view.Distance.Value, ThirdPersonCamera.MinimumDistance,
            ThirdPersonCamera.MaximumDistance, value =>
            {
                if (view.Available)
                    view.Distance.Value = value;
            });
        slider.style.flexGrow = 1;
        slider.style.marginTop = 0;
        slider.labelElement.style.display = DisplayStyle.None;
        distanceControls.Add(slider);
        string FormatDistance(int value) => text.Format("thirdPersonMeters", (value * 0.1f).ToString("0.0"));
        var readout = MakeLabel(FormatDistance(slider.value), BodyText, Ink);
        readout.style.width = 55;
        readout.style.flexShrink = 0;
        readout.style.unityTextAlign = TextAnchor.MiddleRight;
        distanceControls.Add(readout);
        slider.RegisterValueChangedCallback(change => readout.text = FormatDistance(change.newValue));

        var description = MakeLabel(text[view.Available ? "thirdPersonHelp" : "thirdPersonUnavailable"], SmallText, Muted);
        description.style.whiteSpace = WhiteSpace.Normal;
        card.Add(description);
        SetControlEnabled(toggle, view.Available);
        SetControlEnabled(slider, view.Available);
        SetControlEnabled(shortcut, view.Available);
        RegisterCallback<AttachToPanelEvent>(_ =>
        {
            SetCheckboxValue(toggle, view.Enabled.Value);
            SetSliderReadout(slider, readout, view.Distance.Value, FormatDistance);
        });
    }
}
