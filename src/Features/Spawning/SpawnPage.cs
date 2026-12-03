using System;
using System.Collections.Generic;
using System.Linq;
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

internal sealed class SpawnPage : VisualElement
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

    internal SpawnPage(UiText text, SpawnCatalog.Kind kind, ManualLogSource logger, Action<string, bool> notify)
    {
        this.text = text;
        this.kind = kind;
        this.logger = logger;
        this.notify = notify;
        style.flexGrow = 1;
        style.minHeight = 0;

        var directory = MakeCard();
        directory.style.flexGrow = 1;
        directory.style.flexBasis = 0;
        directory.style.minHeight = 0;
        Add(directory);

        var toolbar = MakeActionRow();
        toolbar.style.flexShrink = 0;
        toolbar.style.marginBottom = 6;
        directory.Add(toolbar);

        (search, category) = AddSearchAndCategory(toolbar, text["spawnSearch"], text["spawnCategory"],
            new List<string> { text["spawnAll"] }, 0);
        count = MakeLabel(string.Empty, SmallText, Muted);
        count.style.marginBottom = 5;
        Truncate(count);
        directory.Add(count);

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
        directory.Add(list);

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

        var footer = MakeCard();
        footer.style.flexShrink = 0;
        footer.style.marginBottom = 0;
        Add(footer);
        chosen = MakeHeading(text["spawnChoose"]);
        Truncate(chosen);
        footer.Add(chosen);

        var controls = MakeActionRow();
        controls.style.alignItems = Align.Center;
        footer.Add(controls);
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
        footer.Add(status);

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

    private static VisualElement MakeRow()
    {
        var row = MakeActionRow();
        row.style.flexWrap = Wrap.NoWrap;
        StyleObjectListRow(row);
        var title = MakeLabel(string.Empty, BodyText, Ink);
        StyleObjectListName(title);
        row.Add(title);
        var type = MakeLabel(string.Empty, SmallText, Muted);
        type.style.marginLeft = 8;
        type.style.maxWidth = Length.Percent(40);
        Truncate(type);
        row.Add(type);
        var value = MakeLabel(string.Empty, SmallText, Muted);
        value.style.marginLeft = 8;
        value.style.width = 90;
        value.style.flexShrink = 0;
        value.style.unityTextAlign = UnityEngine.TextAnchor.MiddleRight;
        row.Add(value);
        return row;
    }

    private void BindRow(VisualElement row, int index)
    {
        var item = matches[index];
        var title = (Label)row[0];
        title.text = row.tooltip = item.Name;
        ((Label)row[1]).text = item.Category;
        ((Label)row[2]).text = ValueText(item.Entries[0]);
        row.style.backgroundColor = index == list.selectedIndex ? AccentBackground : Surface;
    }

    private static string ValueText(SpawnCatalog.Entry entry)
    {
        if (entry.Kind != SpawnCatalog.Kind.Valuables)
            return string.Empty;
        var valuable = entry.Prefabs
            .Select(prefab => prefab.Prefab ? prefab.Prefab.GetComponent<ValuableObject>() : null)
            .FirstOrDefault(component => component);
        if (!valuable)
            return string.Empty;
        if (!valuable.valuePreset)
            return string.Empty;
        int minimum = Mathf.RoundToInt(valuable.valuePreset.valueMin);
        int maximum = Mathf.RoundToInt(valuable.valuePreset.valueMax);
        return minimum == maximum
            ? "$" + SemiFunc.DollarGetString(minimum)
            : "$" + SemiFunc.DollarGetString(minimum) + "–" + SemiFunc.DollarGetString(maximum);
    }

    internal void Refresh(bool reloadCatalog = false)
    {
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

    private void ReadCatalog()
    {
        catalog.Clear();
        var otherLanguages = UiLanguage.Options.Where(language => language != text.Language)
            .Select(language => new UiText(language)).ToArray();
        foreach (var entry in SpawnCatalog.Read(kind))
            catalog.Add((entry, entry.DisplayName(text), otherLanguages.Select(entry.DisplayName).ToArray(),
                kind == SpawnCatalog.Kind.Enemies ? entry.EnemyType : entry.Prefabs[0].ResourcePath));
        string? previous = (uint)(category.index - 1) < (uint)categories.Length ? categories[category.index - 1] : null;
        categories = catalog.Select(row => row.Entry.Category).Distinct()
            .OrderBy(key => text[key], StringComparer.CurrentCultureIgnoreCase).ToArray();
        category.choices = new[] { text["spawnAll"] }.Concat(categories.Select(key => text[key])).ToList();
        category.SetValueWithoutNotify(category.choices[Array.IndexOf(categories, previous) + 1]);
        Filter();
    }

    private void Filter()
    {
        string query = search.value?.Trim() ?? string.Empty;
        int filter = category.index - 1;
        var previous = selection;
        matches.Clear();
        bool allCategories = (uint)filter >= (uint)categories.Length;
        var eligible = catalog.Where(row => (allCategories || row.Entry.Category == categories[filter])
            && (Matches(row.Name) || row.SearchNames.Any(Matches) || Matches(row.Entry.Name)));
        string? previousType = previous == null ? null : kind == SpawnCatalog.Kind.Enemies
            ? previous.EnemyType : previous.Prefabs[0].ResourcePath;
        int index = -1;
        foreach (var group in eligible.GroupBy(row => row.Type, StringComparer.OrdinalIgnoreCase)
                     .OrderBy(group => group.First().Name, StringComparer.CurrentCultureIgnoreCase))
        {
            var row = group.First();
            if (StringComparer.OrdinalIgnoreCase.Equals(group.Key, previousType))
                index = matches.Count;
            string label = string.Join(" / ", group.Select(entry => entry.Entry.Category).Distinct().Select(key => text[key]));
            var entries = group.Select(entry => entry.Entry)
                .GroupBy(VariantKey, StringComparer.OrdinalIgnoreCase)
                .Select(variants => variants.First()).ToArray();
            matches.Add((entries, row.Name, label));
        }
        SelectMatch(index, previous);
        list.SetSelectionWithoutNotify(index < 0 ? Array.Empty<int>() : new[] { index });
        list.RefreshItems();
        count.text = catalog.Count == 0 ? text["spawnCatalogUnavailable"]
            : matches.Count == 0 ? text["spawnEmpty"]
            : text.Format("spawnCount", matches.Count, catalog.Select(row => row.Type).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        RefreshControls();

        bool Matches(string value) => value.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static string VariantKey(SpawnCatalog.Entry entry) =>
        string.Join("\n", entry.Prefabs.Select(prefab => prefab.ResourcePath));

    private void SelectMatch(int index, SpawnCatalog.Entry? previous)
    {
        selection = null;
        if ((uint)index >= (uint)matches.Count)
        {
            enemyVariant.style.display = DisplayStyle.None;
            return;
        }

        var entries = matches[index].Entries;
        int selected = previous == null ? 0 : Math.Max(0, Array.FindIndex(entries,
            entry => string.Equals(VariantKey(entry), VariantKey(previous), StringComparison.OrdinalIgnoreCase)));
        selection = entries[selected];
        enemyVariant.style.display = entries.Length > 1 ? DisplayStyle.Flex : DisplayStyle.None;
        if (entries.Length <= 1)
            return;

        var captions = entries.Select(entry => text.Format("spawnEnemyVariantCount", text[entry.Category], entry.Prefabs.Length)).ToArray();
        var duplicates = captions.GroupBy(caption => caption).Where(group => group.Count() > 1)
            .Select(group => group.Key).ToHashSet();
        enemyVariant.choices = captions.Select((caption, slot) => duplicates.Contains(caption)
            ? $"{caption} ({slot + 1})" : caption).ToList();
        enemyVariant.SetValueWithoutNotify(enemyVariant.choices[selected]);
    }

    private void RefreshTeammates()
    {
        PlayerRoster.ReadInto(roster);
        var present = roster.Where(player => !player.IsHost && player.Life == PlayerLife.Alive && player.AvatarId != 0)
            .OrderBy(player => player.ActorNumber).ToArray();
        if (teammates.Select(PlayerChoice).SequenceEqual(present.Select(PlayerChoice))
            && teammates.Select(player => player.AvatarId).SequenceEqual(present.Select(player => player.AvatarId)))
            return;

        var previous = SelectedTeammate;
        teammates = present;
        teammate.choices = new[] { text["spawnChooseTeammate"] }.Concat(teammates.Select(PlayerChoice)).ToList();
        int index = previous is { } selected ? Array.FindIndex(teammates,
            player => player.ActorNumber == selected.ActorNumber && player.AvatarId == selected.AvatarId) : -1;
        teammate.SetValueWithoutNotify(teammate.choices[index + 1]);

        static string PlayerChoice(PlayerSummary player) => $"{player.Name} · #{player.ActorNumber}";
    }

    private PlayerSummary? SelectedTeammate => (uint)(teammate.index - 1) < (uint)teammates.Length
        ? teammates[teammate.index - 1] : null;

    private void RefreshControls()
    {
        var destination = (SceneSpawning.Destination)location.index;
        string? blocked = SceneSpawning.BlockReason(kind);
        bool canEdit = blocked == null;
        bool useTeammate = destination == SceneSpawning.Destination.Teammate;
        teammate.style.display = useTeammate ? DisplayStyle.Flex : DisplayStyle.None;
        SetControlEnabled(teammate, canEdit && teammates.Length > 0);
        SetControlEnabled(quantity, canEdit);
        SetControlEnabled(location, canEdit);
        SetControlEnabled(enemyVariant, canEdit);
        chosen.text = chosen.tooltip = (uint)list.selectedIndex >= (uint)matches.Count ? text["spawnChoose"]
            : matches[list.selectedIndex].Name;
        if (canEdit && useTeammate && teammates.Length == 0)
            blocked = "spawnNoTeammate";
        else if (canEdit && useTeammate && SelectedTeammate == null)
            blocked = "spawnChooseTeammate";
        else if (canEdit && SceneSpawning.FindAnchor(kind, destination, SelectedTeammate) == null)
            blocked = "spawnLocationUnavailable";
        SetControlEnabled(spawn, blocked == null && selection != null);
        spawn.tooltip = text[blocked ?? (selection == null ? "spawnChoose" : "spawn")];
        status.text = status.tooltip = blocked == null ? string.Empty : text[blocked];
        status.style.display = blocked == null ? DisplayStyle.None : DisplayStyle.Flex;
    }

    private void Run()
    {
        if (selection is not { } entry)
            return;

        if (RoomAdmins.Instance is { } admins && admins.CanRequest)
        {
            string path = entry.Prefabs.FirstOrDefault()?.ResourcePath ?? string.Empty;
            string sent = admins.SendSpawn((int)entry.Kind, entry.Name, path, quantity.value, location.index,
                SelectedTeammate?.ActorNumber ?? 0);
            notify(text[sent], sent == "adminRequestSent");
            return;
        }

        var (created, error) = SceneSpawning.Spawn(entry, quantity.value, (SceneSpawning.Destination)location.index,
            SelectedTeammate, logger);
        if (created > 0)
            logger.LogInfo($"Spawned {created}/{quantity.value} of {entry.Name} ({entry.Kind}) at {location.index}.");
        string result = error == null ? string.Format(text["spawnCreated"], created, chosen.text)
            : created == 0 ? text[error] : string.Format(text["spawnPartial"], created, quantity.value, text[error]);
        notify(result, error == null);
    }
}
