using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;
using BepInEx.Logging;
using Photon.Pun;
using RoomTools.Features.Players;
using RoomTools.Game;
using RoomTools.Localization;
using RoomTools.UI.Controls;
using UnityEngine;
using UnityEngine.UIElements;
using static RoomTools.UI.Controls.ListControls;
using static RoomTools.UI.Controls.SearchFilters;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.Features.Items;

internal sealed class SceneObjectsList : VisualElement
{
    // 装备与贵重物分成两个页签，下拉只列当前页签下的细分。
    private static readonly string[] EquipmentKinds =
    {
        "spawnGuns", "spawnMelee", "spawnLaunchers", "spawnGrenades", "spawnMines",
        "spawnMedical", "itemBatteryTools", "spawnUpgrades", "itemBatteryDrones", "spawnPower"
    };

    private static readonly string[] ValuableKinds = { "sceneItemsValuables", "sceneItemsOrbs", "sceneItemsCosmetics" };

    private readonly UiText text;
    private readonly ManualLogSource logger;
    private readonly Action<string, bool> notify;
    private readonly bool showVehicles;
    private readonly ConfigEntry<int>? categorySetting;
    private readonly ConfigEntry<int>? kindSetting;
    private readonly TextField search;
    private readonly DropdownField? category;
    private readonly Label count;
    private readonly ListView list;
    private readonly List<SceneItems.Entry> snapshot = new();
    private readonly List<SceneItems.Entry> objects = new();
    private readonly List<(SceneItems.Entry Item, string Name)> filtered = new();
    private readonly HashSet<SceneObjectRow> visibleRows = new();
    private bool compact;
    private bool valuables;
    private int kindTotal;
    private string[] subCategories = EquipmentKinds;
    private Vector3? origin;
    private int ActionWidth => (showVehicles ? 3 : 4) * ObjectListColumns.ActionSlotWidth;
    internal static int MaximumCategoryIndex => Math.Max(EquipmentKinds.Length, ValuableKinds.Length);

    internal SceneObjectsList(UiText text, ManualLogSource logger, Action<string, bool> notify,
        SceneItemProtection protection, ConfigEntry<int> categorySetting, ConfigEntry<int> kindSetting)
        : this(text, logger, notify, vehicles: false, protection, categorySetting, kindSetting)
    {
    }

    internal SceneObjectsList(UiText text, ManualLogSource logger, Action<string, bool> notify)
        : this(text, logger, notify, vehicles: true, protection: null, categorySetting: null, kindSetting: null)
    {
    }

    private SceneObjectsList(UiText text, ManualLogSource logger, Action<string, bool> notify, bool vehicles,
        SceneItemProtection? protection, ConfigEntry<int>? categorySetting, ConfigEntry<int>? kindSetting)
    {
        this.text = text;
        this.logger = logger;
        this.notify = notify;
        this.showVehicles = vehicles;
        this.categorySetting = categorySetting;
        this.kindSetting = kindSetting;
        style.flexGrow = 1;
        style.minHeight = 0;

        var card = new SectionCard();
        card.style.flexGrow = 1;
        card.style.flexBasis = 0;
        card.style.minHeight = 0;
        card.style.marginBottom = 0;
        card.FillBody();
        Add(card);

        var toolbar = new ActionToolbar();
        card.AddContent(toolbar);
        if (categorySetting == null)
        {
            search = AddSearch(toolbar, text["sceneVehicleSearch"]);
            toolbar.style.marginBottom = 4;
        }
        else
        {
            valuables = kindSetting!.Value == 1;
            subCategories = valuables ? ValuableKinds : EquipmentKinds;
            (search, category) = AddSearchAndCategory(toolbar, text["sceneItemSearch"], text["spawnCategory"],
                Choices(), Math.Clamp(categorySetting.Value, 0, subCategories.Length));
            var kinds = new TabStrip(valuables ? 1 : 0, index => SwitchKind(index == 1),
                text["sceneItemsEquipment"], text["sceneItemsValuables"]);
            kinds.style.marginRight = 8;
            kinds.style.marginBottom = 4;
            toolbar.Insert(0, kinds);
            category.RegisterValueChangedCallback(_ =>
            {
                categorySetting.Value = Math.Max(0, category.index);
                ApplyFilter();
            });
        }

        count = MakeLabel(string.Empty, SmallText, Muted);
        count.style.flexShrink = 0;
        count.style.marginBottom = 6;
        card.AddContent(count);

        var header = SceneObjectRow.MakeColumns(text, ActionWidth, heading: true);
        card.AddContent(header);
        list = new ListView
        {
            itemsSource = filtered,
            fixedItemHeight = ObjectListRowHeight,
            selectionType = SelectionType.None,
            makeItem = () => new SceneObjectRow(text, protection, Run, showVehicles, ActionWidth),
            bindItem = BindRow,
            unbindItem = UnbindRow
        };
        list.style.flexGrow = 1;
        list.style.flexBasis = 0;
        list.style.minHeight = 0;
        StyleListView(list);
        card.AddContent(list);

        // 载具与物品现在共用同一组读数列，宽度预算一致。
        header.FitToList(list, ActionWidth + 260, stacked =>
        {
            compact = stacked;
            foreach (var row in visibleRows)
                row.Cells.Arrange(compact);
        });
        search.RegisterValueChangedCallback(_ => ApplyFilter());
        RegisterCallback<AttachToPanelEvent>(_ => Refresh());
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

    private void ResetConfirmation() => ConfirmationOverlay.Dismiss(this);

    private void ApplyFilter()
    {
        ResetConfirmation();
        Filter();
        UpdateCount();
        list.Q<ScrollView>().scrollOffset = Vector2.zero;
    }

    // 页签切换后下拉重建为对应子类，避免「装备」页签里出现贵重物分类。
    private void SwitchKind(bool value)
    {
        if (valuables == value)
            return;
        valuables = value;
        subCategories = value ? ValuableKinds : EquipmentKinds;
        if (kindSetting != null)
            kindSetting.Value = value ? 1 : 0;
        if (category != null)
        {
            category.choices = Choices();
            category.SetValueWithoutNotify(category.choices[0]);
        }
        if (categorySetting != null)
            categorySetting.Value = 0;
        ApplyFilter();
    }

    private List<string> Choices() => new[] { text["spawnAll"] }
        .Concat(subCategories.Select(key => text[key])).ToList();

    private bool InKind(SceneItems.Entry item)
    {
        if (showVehicles)
            return item.Category == SceneItems.Kind.Vehicle;
        if (valuables)
            return item.Category is SceneItems.Kind.Valuable or SceneItems.Kind.Orb or SceneItems.Kind.CosmeticBox;
        return item.Category == SceneItems.Kind.Equipment;
    }

    private static bool MatchesCategory(SceneItems.Entry item, string key)
    {
        if (key == "sceneItemsValuables")
            return item.Category == SceneItems.Kind.Valuable;
        if (key == "sceneItemsOrbs")
            return item.Category == SceneItems.Kind.Orb;
        if (key == "sceneItemsCosmetics")
            return item.Category == SceneItems.Kind.CosmeticBox;
        if (item.Category != SceneItems.Kind.Equipment || item.Definition is not { } definition)
            return false;
        string group = definition.itemType switch
        {
            SemiFunc.itemType.gun => "spawnGuns",
            SemiFunc.itemType.melee => "spawnMelee",
            SemiFunc.itemType.launcher => "spawnLaunchers",
            SemiFunc.itemType.grenade => "spawnGrenades",
            SemiFunc.itemType.mine => "spawnMines",
            SemiFunc.itemType.healthPack => "spawnMedical",
            SemiFunc.itemType.drone => "itemBatteryDrones",
            SemiFunc.itemType.item_upgrade or SemiFunc.itemType.player_upgrade => "spawnUpgrades",
            SemiFunc.itemType.power_crystal => "spawnPower",
            _ => "itemBatteryTools"
        };
        return group == key;
    }

    private void Filter()
    {
        string query = search.value?.Trim() ?? string.Empty;
        string? filter = category is { index: > 0 } && category.index <= subCategories.Length
            ? subCategories[category.index - 1] : null;
        var matches = new List<(SceneItems.Entry Item, string Name)>(objects.Count);
        kindTotal = 0;
        foreach (var item in objects)
        {
            if (!item.Object || !InKind(item))
                continue;
            kindTotal++;
            if (filter != null && !MatchesCategory(item, filter))
                continue;
            string name = text.SceneItemName(item);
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
        : text.Format(showVehicles ? "sceneVehiclesCount" : "sceneItemsCount", filtered.Count,
            showVehicles ? objects.Count : kindTotal);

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
        // 前往目标是本地移动，管理员客机也直接执行；其余世界操作才发给房主。
        if (action.Method.Name != nameof(PlayerRoster.TryMoveNear)
            && RoomAdmins.Instance is { } admins && admins.CanRequest && AdminWorldAction(action) is { } worldAction
            && obj.TryGetComponent<PhotonView>(out var view) && view.ViewID != 0)
        {
            string result = admins.SendWorld(view.ViewID, worldAction);
            notify(text[result], result == "adminRequestSent");
            return;
        }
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

    private static RoomAdmins.WorldAction? AdminWorldAction(Func<PhysGrabObject, string?> action) =>
        action.Method.Name switch
        {
            nameof(SceneItems.TryMoveToHost) => RoomAdmins.WorldAction.MoveToHost,
            nameof(PlayerRoster.TryMoveNear) => RoomAdmins.WorldAction.GoToPlayer,
            nameof(SceneItems.TryRecharge) => RoomAdmins.WorldAction.Recharge,
            nameof(SceneItemActions.TryRestoreValue) => RoomAdmins.WorldAction.RestoreValue,
            nameof(SceneItemActions.TryDeleteEquipment) => RoomAdmins.WorldAction.DeleteEquipment,
            _ => null
        };
}
