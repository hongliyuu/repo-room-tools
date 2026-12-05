using BepInEx.Configuration;
using RoomTools.Game;
using RoomTools.Localization;
using RoomTools.UI.Controls;
using UnityEngine.UIElements;
using static RoomTools.UI.Controls.Fields.SliderFields;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.Features.Enemies;

internal sealed class EnemySettingsPage : VisualElement
{
    private readonly ConfigEntry<int> spawnMultiplier;
    private readonly SliderInt multiplier;
    private readonly Label multiplierValue;

    internal EnemySettingsPage(UiText text, ConfigEntry<int> spawnMultiplier)
    {
        this.spawnMultiplier = spawnMultiplier;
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
        RegisterCallback<AttachToPanelEvent>(_ => Refresh());
    }

    internal void Refresh()
    {
        SetControlEnabled(multiplier, EnemyControls.SpawnMultiplier != null
            && (EnemyControls.CanConfigure || RoomAdmins.Instance?.CanRequest == true));
        SetSliderReadout(multiplier, multiplierValue, RoomStateSync.Read(spawnMultiplier), FormatMultiplier);
    }

    private static string FormatMultiplier(int amount) => $"×{amount}";
}
