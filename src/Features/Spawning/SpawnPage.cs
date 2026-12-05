using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;
using BepInEx.Logging;
using RoomTools.Features.Players;
using RoomTools.Game;
using RoomTools.Localization;
using RoomTools.UI.Controls;
using UnityEngine;
using UnityEngine.UIElements;
using static RoomTools.UI.Controls.Buttons;
using static RoomTools.UI.Controls.Fields.SliderFields;
using static RoomTools.UI.Controls.SearchFilters;
using static RoomTools.UI.Controls.Fields.DropdownFields;
using static RoomTools.UI.Controls.ListControls;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.Features.Spawning;

internal sealed partial class SpawnPage : VisualElement
{
    private readonly UiText text;
    private SpawnCatalog.Kind kind;
    private readonly ManualLogSource logger;
    private readonly Action<string, bool> notify;
    private readonly TextField search;
    private readonly DropdownField category;
    private readonly Label count;
    private readonly ListView list;
    private readonly Label chosen;
    private readonly Label status;
    private readonly SliderInt quantity;
    private readonly Label quantityValue;
    private readonly DropdownField location;
    private readonly DropdownField teammate;
    private readonly DropdownField enemyVariant;
    private readonly Button spawn;
    private readonly ConfigEntry<int>? enemySpawnMultiplier;
    private readonly SliderInt? enemyMultiplier;
    private readonly Label? enemyMultiplierValue;
    private readonly List<PlayerSummary> roster = new();
    private PlayerSummary[] teammates = Array.Empty<PlayerSummary>();
    private readonly List<(SpawnCatalog.Entry Entry, string Name, string[] SearchNames, string Type)> catalog = new();
    private readonly List<(SpawnCatalog.Entry[] Entries, string Name, string Category)> matches = new();
    private string[] categories = Array.Empty<string>();
    private object? source;
    private AssetManager? valuableAssets;
    private ValuableDirector? cosmeticCatalog;
    private LevelGenerator? scene;
    private SpawnCatalog.Entry? selection;

    internal SpawnCatalog.Kind Kind => kind;

    internal SpawnPage(UiText text, SpawnCatalog.Kind kind, ManualLogSource logger, Action<string, bool> notify,
        ConfigEntry<int>? enemySpawnMultiplier = null)
    {
        this.text = text;
        this.kind = kind;
        this.enemySpawnMultiplier = enemySpawnMultiplier;
        this.logger = logger;
        this.notify = notify;
        style.flexGrow = 1;
        style.minHeight = 0;

        if (kind == SpawnCatalog.Kind.Enemies && enemySpawnMultiplier != null)
        {
            var multiplierCard = new SectionCard(text["enemySpawnRules"]);
            multiplierCard.style.flexShrink = 0;
            Add(multiplierCard);
            (enemyMultiplier, enemyMultiplierValue) = AddSliderRow(multiplierCard.Body,
                text["enemySpawnMultiplier"], enemySpawnMultiplier.Value, 1,
                EnemyControls.MaximumMultiplier, FormatMultiplier, value =>
                {
                    if (EnemyControls.SpawnMultiplier != null && EnemyControls.CanConfigure)
                        enemySpawnMultiplier.Value = value;
                }, first: true);
            enemyMultiplier.tooltip = text["enemySpawnNextLevel"];
            var hint = MakeLabel(text["enemySpawnNextLevel"], SmallText, Muted);
            hint.style.whiteSpace = WhiteSpace.Normal;
            multiplierCard.AddContent(hint);
        }

        var directory = new SectionCard();
        directory.style.flexGrow = 1;
        directory.style.flexBasis = 0;
        directory.style.minHeight = 0;
        directory.FillBody();
        Add(directory);

        var toolbar = new ActionToolbar();
        directory.AddContent(toolbar);

        (search, category) = AddSearchAndCategory(toolbar, text["spawnSearch"], text["spawnCategory"],
            new List<string> { text["spawnAll"] }, 0);
        count = MakeLabel(string.Empty, SmallText, Muted);
        count.style.marginBottom = 5;
        Truncate(count);
        directory.AddContent(count);

        list = new ListView
        {
            itemsSource = matches,
            fixedItemHeight = ObjectListRowHeight,
            selectionType = SelectionType.Single,
            makeItem = MakeRow,
            bindItem = BindRow
        };
        list.style.flexGrow = 1;
        list.style.minHeight = 0;
        StyleListView(list);
        directory.AddContent(list);

        if (kind is SpawnCatalog.Kind.Equipment or SpawnCatalog.Kind.Valuables)
        {
            var kinds = new TabStrip(kind == SpawnCatalog.Kind.Equipment ? 0 : 1,
                index => SelectKind(index == 0 ? SpawnCatalog.Kind.Equipment : SpawnCatalog.Kind.Valuables),
                text["sceneItemsEquipment"], text["sceneItemsValuables"]);
            kinds.style.marginRight = 8;
            kinds.style.marginBottom = 4;
            toolbar.Insert(0, kinds);

            void SelectKind(SpawnCatalog.Kind next)
            {
                if (this.kind == next)
                    return;
                this.kind = next;
                selection = null;
                category.SetValueWithoutNotify(category.choices[0]);
                Refresh(reloadCatalog: true);
                if (matches.Count > 0)
                    list.ScrollToItem(0);
            }
        }

        var footer = new SectionCard();
        footer.style.flexShrink = 0;
        footer.style.marginBottom = 0;
        Add(footer);
        chosen = MakeHeading(text["spawnChoose"]);
        Truncate(chosen);
        footer.AddContent(chosen);

        var controls = MakeActionRow();
        controls.style.alignItems = Align.Center;
        footer.AddContent(controls);
        enemyVariant = MakeDropdown(new List<string> { text["spawnCategory"] }, 0, 160);
        enemyVariant.style.marginRight = 8;
        enemyVariant.style.marginBottom = 4;
        enemyVariant.style.display = DisplayStyle.None;
        enemyVariant.tooltip = text["spawnEnemyVariant"];
        controls.Add(enemyVariant);
        var amount = MakeActionRow();
        amount.style.flexWrap = Wrap.NoWrap;
        amount.style.marginRight = 12;
        amount.style.marginBottom = 4;
        controls.Add(amount);
        var quantityLabel = MakeLabel(text["spawnQuantity"], BodyText, Muted);
        quantityLabel.style.marginRight = 6;
        amount.Add(quantityLabel);
        quantity = MakeNumberControl(string.Empty, 1, 1, SceneSpawning.Maximum(kind));
        quantity.style.width = 96;
        quantity.style.marginTop = 0;
        quantity.labelElement.style.display = DisplayStyle.None;
        quantity.tooltip = text["spawnQuantity"];
        amount.Add(quantity);
        quantityValue = MakeLabel("1", BodyText, Ink);
        quantityValue.style.width = 24;
        quantityValue.style.unityTextAlign = TextAnchor.MiddleRight;
        amount.Add(quantityValue);

        var locations = new List<string> { text["spawnNearHost"], text["spawnNearTeammate"] };
        if (kind != SpawnCatalog.Kind.Enemies)
            locations.Add(text["spawnInTruck"]);
        location = MakeDropdown(locations, 0, 160);
        location.style.marginRight = 8;
        location.style.marginBottom = 4;
        location.tooltip = text["spawnLocation"];
        controls.Add(location);
        teammate = MakeDropdown(new List<string> { text["spawnChooseTeammate"] }, 0, 152);
        teammate.style.marginRight = 8;
        teammate.style.marginBottom = 4;
        controls.Add(teammate);
        spawn = MakeButton(text["spawn"], Run, ButtonTone.Primary);
        spawn.style.marginBottom = 4;
        controls.Add(spawn);
        status = MakeLabel(string.Empty, SmallText, Muted);
        Truncate(status);
        footer.AddContent(status);

        search.RegisterValueChangedCallback(_ => Filter());
        category.RegisterValueChangedCallback(_ => Filter());
        quantity.RegisterValueChangedCallback(change => quantityValue.text = change.newValue.ToString());
        location.RegisterValueChangedCallback(_ => Refresh());
        teammate.RegisterValueChangedCallback(_ => RefreshControls());
        enemyVariant.RegisterValueChangedCallback(_ =>
        {
            if ((uint)list.selectedIndex < (uint)matches.Count
                && (uint)enemyVariant.index < (uint)matches[list.selectedIndex].Entries.Length)
                selection = matches[list.selectedIndex].Entries[enemyVariant.index];
            RefreshControls();
        });
        list.selectionChanged += _ =>
        {
            SelectMatch(list.selectedIndex, null);
            list.RefreshItems();
            RefreshControls();
        };
        RegisterCallback<AttachToPanelEvent>(_ => Refresh());
        RefreshControls();
    }

    internal void Refresh(bool reloadCatalog = false)
    {
        if (enemyMultiplier != null && enemyMultiplierValue != null && enemySpawnMultiplier != null)
        {
            SetControlEnabled(enemyMultiplier, EnemyControls.SpawnMultiplier != null
                && (EnemyControls.CanConfigure || RoomAdmins.Instance?.CanRequest == true));
            SetSliderReadout(enemyMultiplier, enemyMultiplierValue, RoomStateSync.Read(enemySpawnMultiplier), FormatMultiplier);
        }
        object? currentSource = kind switch
        {
            SpawnCatalog.Kind.Equipment or SpawnCatalog.Kind.Vehicles =>
                StatsManager.instance ? StatsManager.instance.itemDictionary : null,
            SpawnCatalog.Kind.Valuables => RunManager.instance ? RunManager.instance.levels : null,
            _ => EnemyDirector.instance ? EnemyDirector.instance : null
        };
        var currentScene = LevelGenerator.Instance;
        var currentValuableAssets = kind == SpawnCatalog.Kind.Valuables ? AssetManager.instance : null;
        var currentCosmeticCatalog = kind == SpawnCatalog.Kind.Valuables ? ValuableDirector.instance : null;
        if (reloadCatalog || !ReferenceEquals(source, currentSource) || !ReferenceEquals(scene, currentScene)
            || !ReferenceEquals(valuableAssets, currentValuableAssets)
            || !ReferenceEquals(cosmeticCatalog, currentCosmeticCatalog)
            || (catalog.Count == 0 && currentSource != null && currentScene && currentScene.Generated))
        {
            source = currentSource;
            scene = currentScene;
            valuableAssets = currentValuableAssets;
            cosmeticCatalog = currentCosmeticCatalog;
            ReadCatalog();
        }
        if (location.index == (int)SceneSpawning.Destination.Teammate)
            RefreshTeammates();
        RefreshControls();
    }

    private static string FormatMultiplier(int amount) => $"×{amount}";

}
