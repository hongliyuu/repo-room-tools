using System;
using BepInEx.Configuration;
using BepInEx.Logging;
using RoomTools.Features.Spawning;
using RoomTools.Game;
using RoomTools.Localization;
using RoomTools.UI.Controls;
using UnityEngine.UIElements;

namespace RoomTools.Features.Items;

internal sealed class ItemsPage : VisualElement
{
    internal SceneObjectsList SceneList { get; }
    internal ItemRulesPage Protection { get; }
    internal ItemRulesPage Power { get; }
    internal SpawnPage Spawn { get; }
    internal PageTabs Tabs { get; }

    // 物品入口组合各页签，重建界面时恢复页签和生成目录。
    internal ItemsPage(UiText text, ConfigFile config, SceneItemProtection protection, EnemyOrbRules orbs,
        BatteryRules battery, ChargingStationRules station, ManualLogSource logger, Action<string, bool> notify, ItemsPage? previous)
    {
        style.flexGrow = 1;
        style.minHeight = 0;
        var category = config.Bind("SceneItemFilters", "Category", 0,
            new ConfigDescription("Category shown in the scene item list.",
                new AcceptableValueRange<int>(0, SceneObjectsList.MaximumCategoryIndex)));
        SceneList = new SceneObjectsList(text, logger, notify, protection, category);
        Protection = ItemRulesPage.Protection(text, protection, orbs);
        Power = ItemRulesPage.Power(text, battery, station);
        Spawn = new SpawnPage(text, previous?.Spawn.Kind ?? SpawnCatalog.Kind.Equipment, logger, notify);
        Tabs = new PageTabs(text["items"],
            (text["sceneItems"], SceneList), (text["spawnItems"], Spawn),
            (text["itemProtectionAndOrbs"], Protection), (text["itemPowerAndCharging"], Power));
        Tabs.Select(previous?.Tabs.Selected ?? 0);
        Add(Tabs);
    }
}
