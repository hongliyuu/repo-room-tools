using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;
using BepInEx.Logging;
using RoomTools.Features.Players;
using RoomTools.Game;
using RoomTools.Localization;
using RoomTools.UI;
using UnityEngine;
using UnityEngine.UIElements;
using static RoomTools.UI.UiStyle;

namespace RoomTools.Features.Items;

internal sealed class SceneItemsPage : VisualElement
{
    private readonly UiText text;
    private readonly ManualLogSource logger;
    private readonly SceneItemProtection protection;
    private readonly bool vehiclesOnly;
    private readonly Action<string, bool> notify;
    private readonly TextField search;
    private readonly Toggle[] filters;
    private readonly Label count;
    private readonly ScrollView rows;
    private readonly InlineConfirmation deleteConfirmation;
    private readonly List<SceneItems.Entry> snapshot = new();
    private readonly List<SceneItems.Entry> items = new();
    private readonly Dictionary<(Item Definition, string PrefabName), string> itemNames = new();
    private readonly List<(Toggle Checkbox, ConfigEntry<bool> Setting, Func<string?> BlockReason)> ruleChecks = new();
    private readonly List<(SceneItems.Entry Item, VisualElement Row, Button Name, Label Distance, Label? Value,
        Button Move, Button? Extra, Button? Protect, Button? Delete)> itemRows = new();
    private HashSet<PhysGrabObject> cartContents = new();
    private PhysGrabObject? selected;
    private bool compactRows = true;

    internal SceneItemsPage(UiText text, SceneItemProtection protection, ConfigFile config, ManualLogSource logger,
        Action<string, bool> notify, bool vehiclesOnly = false, EnemyOrbRules? orbRules = null)
    {
        this.text = text;
        this.logger = logger;
        this.protection = protection;
        this.notify = notify;
        this.vehiclesOnly = vehiclesOnly;
        deleteConfirmation = new InlineConfirmation(text["cancel"]);
        style.flexGrow = 1;
        style.minHeight = 0;
        if (!vehiclesOnly)
        {
            var protectionCard = MakeCard();
            protectionCard.style.flexShrink = 0;
            Add(protectionCard);
            protectionCard.Add(MakeHeading(text["sceneItemProtection"]));
            var protectionOptions = MakeActionRow();
            protectionCard.Add(protectionOptions);
            AddRule(protectionOptions, "sceneItemsValuables", protection.Valuables, ProtectionBlockReason);
            AddRule(protectionOptions, "sceneItemsOrbs", protection.Orbs, ProtectionBlockReason);
            AddRule(protectionOptions, "sceneItemsCosmetics", protection.CosmeticBoxes, ProtectionBlockReason);

            if (orbRules != null)
            {
                var heading = MakeHeading(text["sceneItemsOrbs"]);
                heading.style.marginTop = 6;
                protectionCard.Add(heading);
                var orbOptions = MakeActionRow();
                protectionCard.Add(orbOptions);
                AddRule(orbOptions, "orbMerge", orbRules.Merge, () => orbRules.BlockReason(orbRules.Merge));
                AddRule(orbOptions, "orbDropCap", orbRules.RemoveDropCap, () => orbRules.BlockReason(orbRules.RemoveDropCap));
            }
        }

        var inventory = MakeCard();
        inventory.style.flexGrow = 1;
        inventory.style.flexBasis = 0;
        inventory.style.minHeight = 0;
        inventory.style.minWidth = 0;
        inventory.style.marginBottom = 0;
        Add(inventory);

        var toolbar = MakeActionRow();
        toolbar.style.flexShrink = 0;
        toolbar.style.marginBottom = 4;
        inventory.Add(toolbar);
        search = MakeTextField(230, TextAnchor.MiddleLeft);
        string searchHint = text[vehiclesOnly ? "sceneVehicleSearch" : "sceneItemSearch"];
        search.textEdition.placeholder = searchHint;
        search.tooltip = searchHint;
        search.style.flexShrink = 1;
        search.style.minWidth = 130;
        search.style.marginRight = 8;
        search.style.marginBottom = 4;
        toolbar.Add(search);
        filters = vehiclesOnly ? Array.Empty<Toggle>() : new[]
        {
            ("sceneItemsEquipment", "ShowEquipment"), ("sceneItemsValuables", "ShowValuables"),
            ("sceneItemsOrbs", "ShowOrbs"), ("sceneItemsCosmetics", "ShowCosmeticBoxes")
        }
            .Select(filter =>
            {
                var setting = config.Bind("SceneItemFilters", filter.Item2, true);
                var toggle = MakeCheckbox(text[filter.Item1], enabled =>
                {
                    setting.Value = enabled;
                    RenderRows();
                });
                toggle.style.marginRight = 12;
                SetCheckboxValue(toggle, setting.Value);
                toolbar.Add(toggle);
                return toggle;
            }).ToArray();

        count = MakeLabel(string.Empty, SmallText, Muted);
        count.style.flexShrink = 0;
        count.style.marginBottom = 6;
        inventory.Add(count);
        rows = MakeScrollView();
        rows.style.flexBasis = 0;
        rows.contentViewport.parent.style.flexBasis = 0;
        rows.contentContainer.style.flexShrink = 0;
        rows.contentContainer.style.paddingBottom = 4;
        rows.contentViewport.RegisterCallback<GeometryChangedEvent>(change =>
        {
            bool compact = change.newRect.width < 530;
            if (compactRows == compact)
                return;
            compactRows = compact;
            foreach (var entry in itemRows)
                ArrangeRow(entry.Row[0]);
        });
        inventory.Add(rows);

        search.RegisterValueChangedCallback(_ => RenderRows());
        RegisterCallback<AttachToPanelEvent>(_ => Refresh());
        RegisterCallback<DetachFromPanelEvent>(_ => ResetConfirmation());
        RenderRows();

        string? ProtectionBlockReason() => protection.CanConfigure ? null
            : protection.Available ? "midRunHostOnly" : "sceneItemProtectionUnavailable";

        void AddRule(VisualElement parent, string key, ConfigEntry<bool> setting, Func<string?> blockReason)
        {
            var checkbox = MakeCheckbox(text[key], enabled =>
            {
                if (blockReason() != null)
                {
                    Refresh();
                    return;
                }

                setting.Value = enabled;
                logger.LogInfo($"Scene item rule {setting.Definition.Key}: {enabled}.");
            });
            checkbox.style.marginRight = 16;
            parent.Add(checkbox);
            ruleChecks.Add((checkbox, setting, blockReason));
        }
    }

    internal void Refresh()
    {
        foreach (var (checkbox, setting, blockReason) in ruleChecks)
        {
            string? reason = blockReason();
            SetControlEnabled(checkbox, reason == null);
            if (checkbox.value != setting.Value)
                SetCheckboxValue(checkbox, setting.Value);
            checkbox.tooltip = reason == null ? string.Empty : text[reason];
        }

        SceneItems.ReadInto(snapshot);
        snapshot.RemoveAll(item => (item.Category == SceneItems.Kind.Vehicle) != vehiclesOnly);
        bool changed = !items.SequenceEqual(snapshot);
        if (!vehiclesOnly)
        {
            var currentCargo = SceneItems.CanRead ? SceneItems.ReadCartContents() : new HashSet<PhysGrabObject>();
            foreach (var item in snapshot)
                if (SceneItems.IsInCart(item.Object))
                    currentCargo.Add(item.Object);
            changed |= !cartContents.SetEquals(currentCargo);
            cartContents = currentCargo;
        }
        if (changed)
        {
            items.Clear();
            items.AddRange(snapshot);
            RenderRows();
        }
        else
        {
            if (items.Count == 0)
                UpdateCount(0);
            RefreshRows();
        }
    }

    internal void Reset()
    {
        items.Clear();
        snapshot.Clear();
        itemNames.Clear();
        selected = null;
        cartContents.Clear();
        RenderRows();
    }

    private void RenderRows()
    {
        ResetConfirmation();
        string query = search.value?.Trim() ?? string.Empty;
        var available = items.Where(item => item.Object && !cartContents.Contains(item.Object)).ToArray();
        var visible = available.Where(item => vehiclesOnly || filters[(int)item.Category].value)
            .Select(item => (Item: item, Name: ItemName(item)))
            .Where(row => row.Name.IndexOf(query, StringComparison.CurrentCultureIgnoreCase) >= 0
                || row.Item.Object.name.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0
                || (row.Item.Definition is { } definition && definition
                    && definition.itemName?.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0))
            .OrderBy(row => row.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
        rows.Clear();
        itemRows.Clear();
        var repeated = visible.GroupBy(row => row.Name).Where(group => group.Count() > 1)
            .ToDictionary(group => group.Key, _ => 0);
        foreach (var (item, name) in visible)
        {
            string caption = repeated.ContainsKey(name) ? $"{name} ({++repeated[name]})" : name;
            var row = new VisualElement();
            row.style.flexShrink = 0;
            row.style.borderBottomWidth = 1;
            row.style.borderBottomColor = Divider;
            row.style.paddingTop = row.style.paddingBottom = 3;
            var line = MakeActionRow();
            line.style.flexWrap = Wrap.NoWrap;
            line.style.flexShrink = 0;
            line.style.alignItems = Align.Stretch;
            row.Add(line);
            var identity = MakeActionRow();
            identity.style.minWidth = 0;
            identity.style.flexShrink = 0;
            identity.style.flexWrap = Wrap.NoWrap;
            line.Add(identity);
            var title = MakeButton(caption, () => Select(item.Object), Surface, Ink);
            title.style.flexGrow = 1;
            title.style.minWidth = 0;
            title.style.unityTextAlign = TextAnchor.MiddleLeft;
            title.style.marginRight = 6;
            title.tooltip = caption;
            Truncate(title);
            identity.Add(title);
            var distance = MakeLabel(string.Empty, BodyText, Muted);
            distance.style.width = 50;
            distance.style.flexShrink = 0;
            distance.style.marginRight = 8;
            distance.style.unityTextAlign = TextAnchor.MiddleRight;
            Truncate(distance);
            identity.Add(distance);
            Label? value = null;
            if (!vehiclesOnly)
            {
                value = MakeLabel(string.Empty, BodyText, Muted);
                value.style.width = 72;
                value.style.flexShrink = 0;
                value.style.marginRight = 8;
                value.style.unityTextAlign = TextAnchor.MiddleRight;
                Truncate(value);
                identity.Add(value);
            }
            var actions = MakeActionRow();
            actions.style.flexShrink = 0;
            actions.style.flexWrap = Wrap.NoWrap;
            line.Add(actions);
            string moveResult = item.Category == SceneItems.Kind.Vehicle ? "sceneVehicleMoved" : "sceneItemMoved";
            var move = AddAction(actions, "sceneItemMove", () => Run(item.Object, SceneItems.TryMoveToHost, moveResult));
            Button? extra = item.Category switch
            {
                SceneItems.Kind.Valuable or SceneItems.Kind.Orb => AddAction(actions, "sceneItemRestoreValue",
                    () => Run(item.Object, SceneItems.TryRestoreValue, "sceneItemValueRestored")),
                SceneItems.Kind.Equipment or SceneItems.Kind.Vehicle when item.Object.TryGetComponent<ItemBattery>(out _) =>
                    AddAction(actions, "sceneItemRecharge", () => Run(item.Object, SceneItems.TryRecharge, "sceneItemRecharged")),
                _ => null
            };
            if (extra == null)
                AddEmptyAction(actions);
            Button? protect = null;
            Button? delete = null;
            if (item.Category == SceneItems.Kind.Equipment)
            {
                var button = MakeButton(text["sceneEquipmentDelete"], null, DangerBackground, Danger);
                button.clicked += () => AskDelete(item.Object, button);
                AddActionSlot(actions, button);
                delete = button;
            }
            else if (item.Category != SceneItems.Kind.Vehicle)
                protect = AddAction(actions, "sceneItemInvincible", () => ToggleProtection(item.Object));

            ArrangeRow(line);
            itemRows.Add((item, row, title, distance, value, move, extra, protect, delete));
            rows.Add(row);
        }
        if (!visible.Any(row => row.Item.Object == selected))
            selected = null;
        UpdateCount(visible.Length, available.Length);
        RefreshRows();
    }

    private Button AddAction(VisualElement line, string key, Action action)
    {
        var button = MakeButton(text[key], action, Surface, Accent);
        AddActionSlot(line, button);
        return button;
    }

    private static void AddEmptyAction(VisualElement line) => AddActionSlot(line, new VisualElement { pickingMode = PickingMode.Ignore });

    private static void AddActionSlot(VisualElement line, VisualElement slot)
    {
        slot.style.flexBasis = 0;
        slot.style.flexGrow = 1;
        slot.style.minWidth = 0;
        slot.style.marginLeft = 4;
        if (slot is Button button)
        {
            button.style.paddingLeft = button.style.paddingRight = 4;
            Truncate(button);
        }
        line.Add(slot);
    }

    private void ArrangeRow(VisualElement line)
    {
        line.style.flexDirection = compactRows ? FlexDirection.Column : FlexDirection.Row;
        line[0].style.flexGrow = compactRows ? 0 : 1;
        line[0].style.flexBasis = compactRows ? new StyleLength(StyleKeyword.Auto) : new StyleLength(0f);
        line[1].style.width = compactRows ? Length.Percent(100) : new Length(vehiclesOnly ? 216 : 324);
        line[1].style.marginTop = compactRows ? 4 : 0;
    }

    private void Select(PhysGrabObject obj)
    {
        ResetConfirmation();
        selected = obj;
        RefreshRows();
    }

    private void RefreshRows()
    {
        if (itemRows.Count == 0)
            return;

        bool canMove = SceneItems.CanMoveItems;
        var localPlayer = SemiFunc.PlayerAvatarLocal();
        Vector3? origin = localPlayer && PlayerRoster.GetLife(localPlayer) == PlayerLife.Alive
            ? localPlayer.transform.position : null;
        foreach (var (item, row, title, distance, value, move, extra, protect, delete) in itemRows)
        {
            bool active = item.Object == selected;
            row.style.backgroundColor = active ? AccentBackground : Surface;
            SetButtonSelected(title, active, Surface, AccentBackground);
            title.style.color = active ? Accent : Ink;
            var obj = item.Object;
            string range = origin is { } position && obj
                ? text.Format("sceneItemDistance", Mathf.RoundToInt(Vector3.Distance(position, obj.transform.position)))
                : "—";
            if (distance.text != range)
                distance.text = range;
            if (value != null)
            {
                string amount = SceneItems.ReadValue(item.Object) is int dollars ? $"${SemiFunc.DollarGetString(dollars)}" : "—";
                if (value.text != amount)
                    value.text = value.tooltip = amount;
            }
            string? blocked = canMove ? SceneItems.MoveBlockReason(item.Object) : "sceneItemMoveUnavailable";
            SetControlEnabled(move, blocked == null);
            move.tooltip = blocked == null ? move.text : text[blocked];
            if (extra != null)
            {
                string? extraBlocked = item.Category is SceneItems.Kind.Equipment or SceneItems.Kind.Vehicle
                    ? SceneItems.RechargeBlockReason(item.Object, out _)
                    : blocked ?? (SceneItems.CanRestoreValue(item.Object) ? null : "sceneItemValueFull");
                SetControlEnabled(extra, extraBlocked == null);
                extra.tooltip = extraBlocked == null ? extra.text : text[extraBlocked];
            }
            if (protect != null)
            {
                bool protectedItem = protection.IsIndividuallyProtected(item.Object);
                bool canProtect = protection.CanSetIndividualProtection(item.Object);
                SetButtonSelected(protect, protectedItem, Surface, AccentBackground);
                SetControlEnabled(protect, canProtect);
                protect.tooltip = canProtect ? text[protectedItem ? "sceneItemRemoveProtection" : "sceneItemInvincible"]
                    : text[protection.Available ? "sceneItemMoveUnavailable" : "sceneItemProtectionUnavailable"];
            }
            if (delete != null)
            {
                string? deletionBlock = SceneItems.DeleteEquipmentBlockReason(item.Object);
                SetControlEnabled(delete, deletionBlock == null);
                delete.tooltip = text[deletionBlock ?? "sceneEquipmentDeleteHint"];
            }
        }
    }

    internal void ResetConfirmation() => deleteConfirmation.Reset();

    private void AskDelete(PhysGrabObject obj, Button button)
    {
        if (deleteConfirmation.TryConfirm(button) || SceneItems.DeleteEquipmentBlockReason(obj) != null)
            return;
        selected = obj;
        deleteConfirmation.Arm(button, text["sceneEquipmentConfirmDelete"],
            () => Run(obj, SceneItems.TryDeleteEquipment, "sceneEquipmentDeleted"), showCancel: false);
        RefreshRows();
    }

    private void ToggleProtection(PhysGrabObject obj)
    {
        bool enable = !protection.IsIndividuallyProtected(obj);
        Run(obj, item => protection.SetIndividualProtection(item, enable) ? null : "sceneItemMoveUnavailable",
            enable ? "sceneItemProtected" : "sceneItemProtectionRemoved");
    }

    private void Run(PhysGrabObject obj, Func<PhysGrabObject, string?> action, string success)
    {
        ResetConfirmation();
        selected = obj;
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
        RefreshRows();
    }

    private string ItemName(SceneItems.Entry item)
    {
        string objectName = SceneItems.PrefabName(item.Object);

        if (item.Definition is { } definition && definition)
        {
            var key = (definition, objectName);
            if (!itemNames.TryGetValue(key, out string? name))
                itemNames[key] = name = text.ItemName(objectName, definition);
            return name;
        }

        return item.Category switch
        {
            SceneItems.Kind.Valuable => text.ItemName(objectName, null),
            SceneItems.Kind.Orb => text["sceneItemOrb"],
            SceneItems.Kind.CosmeticBox => text["sceneItemCosmeticBox"],
            SceneItems.Kind.Vehicle => text[item.Object.TryGetComponent<ItemVehicle>(out _) ? "itemDriveableVehicles" : "itemHandCarts"],
            _ => objectName
        };
    }

    private void UpdateCount(int matches, int total = 0) => count.text = !SceneItems.CanRead ? text["sceneItemsOutside"]
        : matches == 0 ? text[vehiclesOnly ? "sceneVehiclesEmpty" : "sceneItemsEmpty"]
        : text.Format(vehiclesOnly ? "sceneVehiclesCount" : "sceneItemsCount", matches, total);
}
