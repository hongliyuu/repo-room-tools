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
using static RoomTools.UI.Controls.Fields.TextFields;
using static RoomTools.UI.Controls.ListControls;
using static RoomTools.UI.Controls.SearchFilters;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.Features.Items;

internal sealed class SceneObjectsList : VisualElement
{
    private static readonly (SceneItems.Kind? Kind, string Caption)[] Categories =
    {
        (null, "spawnAll"),
        (SceneItems.Kind.Equipment, "sceneItemsEquipment"),
        (SceneItems.Kind.Valuable, "sceneItemsValuables"),
        (SceneItems.Kind.Orb, "sceneItemsOrbs"),
        (SceneItems.Kind.CosmeticBox, "sceneItemsCosmetics")
    };

    private readonly UiText text;
    private readonly ManualLogSource logger;
    private readonly Action<string, bool> notify;
    private readonly bool showVehicles;
    private readonly TextField search;
    private readonly DropdownField? category;
    private readonly Label count;
    private readonly ListView list;
    private readonly InlineConfirmation confirmation;
    private readonly SceneObjectRow.Columns header;
    private readonly List<SceneItems.Entry> snapshot = new();
    private readonly List<SceneItems.Entry> objects = new();
    private readonly List<(SceneItems.Entry Item, string Name)> filtered = new();
    private readonly HashSet<SceneObjectRow> visibleRows = new();
    private bool compact;
    private Vector3? origin;
    private int ActionWidth => (showVehicles ? 2 : 3) * 114;
    internal static int MaximumCategoryIndex => Categories.Length - 1;

    internal SceneObjectsList(UiText text, ManualLogSource logger, Action<string, bool> notify,
        SceneItemProtection protection, ConfigEntry<int> categorySetting)
        : this(text, logger, notify, vehicles: false, protection, categorySetting)
    {
    }

    internal SceneObjectsList(UiText text, ManualLogSource logger, Action<string, bool> notify)
        : this(text, logger, notify, vehicles: true, protection: null, categorySetting: null)
    {
    }

    private SceneObjectsList(UiText text, ManualLogSource logger, Action<string, bool> notify, bool vehicles,
        SceneItemProtection? protection, ConfigEntry<int>? categorySetting)
    {
        this.text = text;
        this.logger = logger;
        this.notify = notify;
        showVehicles = vehicles;
        confirmation = new InlineConfirmation(text["cancel"]);
        style.flexGrow = 1;
        style.minHeight = 0;

        var card = MakeCard();
        card.style.flexGrow = 1;
        card.style.flexBasis = 0;
        card.style.minHeight = 0;
        card.style.marginBottom = 0;
        Add(card);

        var toolbar = MakeActionRow();
        toolbar.style.flexShrink = 0;
        card.Add(toolbar);
        if (categorySetting == null)
        {
            search = MakeTextField(252, TextAnchor.MiddleLeft);
            search.textEdition.placeholder = search.tooltip = text["sceneVehicleSearch"];
            toolbar.style.marginBottom = 4;
            toolbar.Add(search);
        }
        else
        {
            (search, category) = AddSearchAndCategory(toolbar, text["sceneItemSearch"], text["spawnCategory"],
                Categories.Select(entry => text[entry.Caption]).ToList(), categorySetting.Value);
            category.RegisterValueChangedCallback(_ =>
            {
                categorySetting.Value = Math.Max(0, category.index);
                ApplyFilter();
            });
        }

        count = MakeLabel(string.Empty, SmallText, Muted);
        count.style.flexShrink = 0;
        count.style.marginBottom = 6;
        card.Add(count);

        header = new SceneObjectRow.Columns(text, showVehicles, ActionWidth, heading: true);
        card.Add(header);
        list = new ListView
        {
            itemsSource = filtered,
            fixedItemHeight = ObjectListRowHeight,
            selectionType = SelectionType.None,
            makeItem = () => new SceneObjectRow(text, protection, confirmation, Run, showVehicles, ActionWidth),
            bindItem = BindRow,
            unbindItem = UnbindRow
        };
        list.style.flexGrow = 1;
        list.style.flexBasis = 0;
        list.style.minHeight = 0;
        StyleListView(list);
        card.Add(list);

        // 数据区实际宽度会扣掉可见滚动条，表头也使用同一个宽度。
        list.Q<ScrollView>().contentViewport.RegisterCallback<GeometryChangedEvent>(change =>
        {
            float width = change.newRect.width;
            if (width <= 0)
                return;
            header.style.width = width;
            bool next = width < ActionWidth + (showVehicles ? 180 : 260);
            header.Arrange(next);
            if (compact == next)
                return;
            compact = next;
            foreach (var row in visibleRows)
                row.Cells.Arrange(compact);
            list.fixedItemHeight = compact ? SceneObjectRow.CompactHeight : ObjectListRowHeight;
        });
        search.RegisterValueChangedCallback(_ => ApplyFilter());
        RegisterCallback<AttachToPanelEvent>(_ => Refresh());
        RegisterCallback<DetachFromPanelEvent>(_ => ResetConfirmation());
    }

    // 名单变化才重新绑定列表。距离、价格和按钮状态只刷新已生成的行。
    internal void Refresh()
    {
        SceneItems.ReadInto(snapshot);
        snapshot.RemoveAll(item => !item.Object || item.Object.dead || (item.Category == SceneItems.Kind.Vehicle) != showVehicles);
        if (!showVehicles && snapshot.Count != 0)
        {
            var cargo = SceneItems.ReadCartContents();
            snapshot.RemoveAll(item => cargo.Contains(item.Object) || SceneItems.IsInCart(item.Object));
        }
        var local = SceneItems.CanRead ? SemiFunc.PlayerAvatarLocal() : null;
        origin = local && PlayerRoster.GetLife(local) == PlayerLife.Alive ? local.transform.position : null;
        if (!objects.SequenceEqual(snapshot))
        {
            objects.Clear();
            objects.AddRange(snapshot);
            Filter();
        }
        UpdateCount();
        foreach (var row in visibleRows)
            row.Refresh(origin);
    }

    internal void Reset()
    {
        ResetConfirmation();
        snapshot.Clear();
        objects.Clear();
        origin = null;
        Filter();
        UpdateCount();
    }

    internal void ResetConfirmation() => confirmation.Reset();

    private void ApplyFilter()
    {
        ResetConfirmation();
        Filter();
        UpdateCount();
        list.Q<ScrollView>().scrollOffset = Vector2.zero;
    }

    private void Filter()
    {
        string query = search.value?.Trim() ?? string.Empty;
        var kind = category is { index: > 0 } ? Categories[category.index].Kind : null;
        var matches = new List<(SceneItems.Entry Item, string Name)>(objects.Count);
        foreach (var item in objects)
        {
            if (!item.Object || (kind != null && item.Category != kind))
                continue;
            string name = ItemName(item);
            if (query.Length == 0 || name.Contains(query, StringComparison.CurrentCultureIgnoreCase)
                || item.Object.name.Contains(query, StringComparison.OrdinalIgnoreCase)
                || (item.Definition && item.Definition.itemName?.Contains(query, StringComparison.OrdinalIgnoreCase) == true))
                matches.Add((item, name));
        }
        var sorted = matches.OrderBy(row => row.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
        // 同名物品显示编号，操作目标仍使用场景中的实际实例。
        var duplicates = sorted.GroupBy(row => row.Name).Where(group => group.Count() > 1)
            .ToDictionary(group => group.Key, _ => 0);
        for (int i = 0; i < sorted.Length; i++)
        {
            var (item, name) = sorted[i];
            if (duplicates.ContainsKey(name))
                sorted[i] = (item, $"{name} ({++duplicates[name]})");
        }
        if (!filtered.SequenceEqual(sorted))
        {
            ResetConfirmation();
            filtered.Clear();
            filtered.AddRange(sorted);
            list.RefreshItems();
        }
    }

    private void UpdateCount() => count.text = !SceneItems.CanRead ? text["sceneItemsOutside"]
        : filtered.Count == 0 ? text[showVehicles ? "sceneVehiclesEmpty" : "sceneItemsEmpty"]
        : text.Format(showVehicles ? "sceneVehiclesCount" : "sceneItemsCount", filtered.Count, objects.Count);

    // 重新绑定时先更新目标。按钮回调始终从行读取当前物品。
    private void BindRow(VisualElement element, int index)
    {
        var row = (SceneObjectRow)element;
        var (item, name) = filtered[index];
        row.Bind(item, name, compact, origin);
        visibleRows.Add(row);
    }

    private void UnbindRow(VisualElement element, int index)
    {
        var row = (SceneObjectRow)element;
        visibleRows.Remove(row);
        row.Unbind();
    }

    private void Run(PhysGrabObject obj, Func<PhysGrabObject, string?> action, string success)
    {
        ResetConfirmation();
        string? errorKey;
        try
        {
            errorKey = action(obj);
            if (errorKey == null && obj)
                logger.LogInfo($"Scene item action {success}: {obj.name}.");
        }
        catch (Exception error)
        {
            errorKey = "sceneItemMoveUnavailable";
            logger.LogWarning($"Could not apply a scene item action: {error}");
        }
        notify(text[errorKey ?? success], errorKey == null);
        Refresh();
    }

    private string ItemName(SceneItems.Entry item)
    {
        string prefab = SceneItems.PrefabName(item.Object);
        if (item.Definition)
            return text.ItemName(prefab, item.Definition);

        return item.Category switch
        {
            SceneItems.Kind.Valuable => text.ItemName(prefab, null),
            SceneItems.Kind.Orb => text["sceneItemOrb"],
            SceneItems.Kind.CosmeticBox => text["sceneItemCosmeticBox"],
            SceneItems.Kind.Vehicle => text[item.Object.TryGetComponent<ItemVehicle>(out _)
                ? "itemDriveableVehicles" : "itemHandCarts"],
            _ => prefab
        };
    }
}
