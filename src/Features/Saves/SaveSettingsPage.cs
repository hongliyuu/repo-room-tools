using BepInEx.Configuration;
using RoomTools.Game;
using RoomTools.Localization;
using RoomTools.UI.Controls;
using UnityEngine.UIElements;
using static RoomTools.UI.Controls.Fields.ToggleFields;
using static RoomTools.UI.Controls.ListControls;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.Features.Saves;

internal sealed class SaveSettingsPage : ScrollView
{
    internal SaveSettingsPage(UiText text, ConfigEntry<bool> preventDeletion, ConfigEntry<bool> restartAfterWipe)
    {
        StyleScrollView(this, page: true);
        var card = new SectionCard(text["saves"]);
        card.style.flexShrink = 0;
        Add(card);
        AddSetting(text["savePreventAutomaticDeletion"], preventDeletion, SaveProtectionPatch.Available);
        AddSetting(text["saveRestartAfterWipe"], restartAfterWipe, WipeRestartPatch.Available);

        void AddSetting(string caption, ConfigEntry<bool> setting, bool available)
        {
            var toggle = AddCompactSwitch(card.Body, caption, setting.Value, value => setting.Value = value);
            SetControlEnabled(toggle, available);
        }
    }
}
