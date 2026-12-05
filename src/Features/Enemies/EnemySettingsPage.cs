using BepInEx.Configuration;
using RoomTools.Features.Items;
using RoomTools.Game;
using RoomTools.Localization;
using RoomTools.UI.Controls;
using UnityEngine.UIElements;
using static RoomTools.UI.Controls.Fields.SliderFields;
using static RoomTools.UI.Controls.Fields.ToggleFields;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.Features.Enemies;

internal sealed class EnemySettingsPage : VisualElement
{
    private readonly UiText text;
    private readonly ConfigEntry<int> spawnMultiplier;
    private readonly SliderInt multiplier;
    private readonly Label multiplierValue;
    private readonly EnemyOrbRules orbs;
    private readonly Toggle merge;
    private readonly Toggle removeDropCap;

    internal EnemySettingsPage(UiText text, ConfigEntry<int> spawnMultiplier, EnemyOrbRules orbs)
    {
        this.text = text;
        this.spawnMultiplier = spawnMultiplier;
        this.orbs = orbs;
        style.flexGrow = 1;
        style.minHeight = 0;

        var card = new SectionCard(text["enemySpawnRules"]);
        Add(card);
        (multiplier, multiplierValue) = AddSliderRow(card.Body, text["enemySpawnMultiplier"],
            spawnMultiplier.Value, 1, EnemyControls.MaximumMultiplier, FormatMultiplier, value =>
            {
                if (EnemyControls.SpawnMultiplier != null && EnemyControls.CanConfigure)
                    spawnMultiplier.Value = value;
            }, first: true);
        multiplier.tooltip = text["enemySpawnNextLevel"];
        var hint = MakeLabel(text["enemySpawnNextLevel"], SmallText, Muted);
        hint.style.whiteSpace = WhiteSpace.Normal;
        card.AddContent(hint);

        var orbCard = new SectionCard(text["enemyOrbRules"]);
        Add(orbCard);
        merge = AddCompactSwitch(orbCard.Body, text["orbMerge"], orbs.Merge.Value, enabled =>
        {
            if (orbs.BlockReason(orbs.Merge) == null)
                orbs.Merge.Value = enabled;
            Refresh();
        });
        removeDropCap = AddCompactSwitch(orbCard.Body, text["orbDropCap"], orbs.RemoveDropCap.Value, enabled =>
        {
            if (orbs.BlockReason(orbs.RemoveDropCap) == null)
                orbs.RemoveDropCap.Value = enabled;
            Refresh();
        });
        RegisterCallback<AttachToPanelEvent>(_ => Refresh());
    }

    internal void Refresh()
    {
        SetControlEnabled(multiplier, EnemyControls.SpawnMultiplier != null
            && (EnemyControls.CanConfigure || RoomAdmins.Instance?.CanRequest == true));
        SetSliderReadout(multiplier, multiplierValue, RoomStateSync.Read(spawnMultiplier), FormatMultiplier);
        RefreshOrbToggle(merge, orbs.Merge, "orbMerge");
        RefreshOrbToggle(removeDropCap, orbs.RemoveDropCap, "orbDropCap");
    }

    private void RefreshOrbToggle(Toggle toggle, ConfigEntry<bool> setting, string captionKey)
    {
        bool? value = RoomStateSync.Read(setting);
        string? reason = orbs.BlockReason(setting);
        SetSwitchValue(toggle, value);
        SetControlEnabled(toggle, reason == null && value.HasValue);
        string key = reason == "midRunHostOnly" && !value.HasValue ? "roomSettingsPending"
            : reason ?? captionKey;
        toggle.tooltip = text[key];
    }

    private static string FormatMultiplier(int amount) => $"×{amount}";
}
