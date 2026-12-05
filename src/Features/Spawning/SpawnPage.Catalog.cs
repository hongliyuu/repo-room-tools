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

internal sealed partial class SpawnPage
{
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

}
