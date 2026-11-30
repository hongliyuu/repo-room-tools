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
    private readonly Action<string, bool> notify;
    private readonly TextField search;
    private readonly Toggle[] filters;
    private readonly Label count;
    private readonly VisualElement protectionOptions;
    private readonly ScrollView rows;
    private readonly List<SceneItems.Entry> snapshot = new();
    private readonly List<SceneItems.Entry> items = new();
    private readonly Dictionary<Item, string> itemNames = new();
    private readonly List<(Toggle Checkbox, ConfigEntry<bool> Setting)> protectionChecks = new();
    private readonly List<(SceneItems.Entry Item, VisualElement Row, Button Name, Label Distance, Label Value,
        Button Move, Button? Extra, Button? Protect)> itemRows = new();
    private HashSet<PhysGrabObject> cartContents = new();
    private PhysGrabObject? selected;

    internal SceneItemsPage(UiText text, SceneItemProtection protection, ManualLogSource logger, Action<string, bool> notify)
    {
        this.text = text;
        this.logger = logger;
        this.protection = protection;
        this.notify = notify;
        style.flexGrow = 1;
        style.minHeight = 0;
        var protectionCard = MakeCard();
        protectionCard.style.flexShrink = 0;
        Add(protectionCard);
        protectionCard.Add(MakeHeading(text["sceneItemProtection"]));
        protectionOptions = MakeActionRow();
        protectionCard.Add(protectionOptions);
        AddProtectionOption("sceneItemsValuables", protection.Valuables);
        AddProtectionOption("sceneItemsOrbs", protection.Orbs);
        AddProtectionOption("sceneItemsCosmetics", protection.CosmeticBoxes);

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
        search.textEdition.placeholder = text["sceneItemSearch"];
        search.tooltip = text["sceneItemSearch"];
        search.style.flexShrink = 1;
        search.style.minWidth = 130;
        search.style.marginRight = 8;
        search.style.marginBottom = 4;
        toolbar.Add(search);
        filters = new[] { "sceneItemsEquipment", "sceneItemsValuables", "sceneItemsOrbs", "sceneItemsCosmetics" }
            .Select(key =>
            {
                var toggle = MakeCheckbox(text[key], _ => RenderRows());
                toggle.style.marginRight = 12;
                SetCheckboxValue(toggle, true);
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
        inventory.Add(rows);

        search.RegisterValueChangedCallback(_ => RenderRows());
        RegisterCallback<AttachToPanelEvent>(_ => Refresh());
        RenderRows();

        void AddProtectionOption(string key, ConfigEntry<bool> setting)
        {
            var checkbox = MakeCheckbox(text[key], enabled =>
            {
                if (!protection.CanConfigure)
                {
                    Refresh();
                    return;
                }

                setting.Value = enabled;
                logger.LogInfo($"Scene item protection {setting.Definition.Key}: {enabled}.");
            });
            checkbox.style.marginRight = 16;
            protectionOptions.Add(checkbox);
            protectionChecks.Add((checkbox, setting));
        }
    }

    internal void Refresh()
    {
        bool canConfigure = protection.CanConfigure;
        SetControlEnabled(protectionOptions, canConfigure);
        foreach (var (checkbox, setting) in protectionChecks)
            if (checkbox.value != setting.Value)
                SetCheckboxValue(checkbox, setting.Value);
        protectionOptions.tooltip = canConfigure ? string.Empty
            : text[protection.Available ? "midRunHostOnly" : "sceneItemProtectionUnavailable"];

        SceneItems.ReadInto(snapshot);
        var currentCargo = SceneItems.CanRead ? SceneItems.ReadCartContents() : new HashSet<PhysGrabObject>();
        foreach (var item in snapshot)
            if (SceneItems.IsInCart(item.Object))
                currentCargo.Add(item.Object);
        bool changed = !items.SequenceEqual(snapshot) || !cartContents.SetEquals(currentCargo);
        cartContents = currentCargo;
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
        string query = search.value?.Trim() ?? string.Empty;
        var available = items.Where(item => item.Object && !cartContents.Contains(item.Object)).ToArray();
        var visible = available.Where(item => filters[(int)item.Category].value)
            .Select(item => (Item: item, Name: ItemName(item)))
            .Where(row => row.Name.IndexOf(query, StringComparison.CurrentCultureIgnoreCase) >= 0
                || row.Item.Object.name.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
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
            row.Add(line);
            var identity = MakeActionRow();
            identity.style.flexGrow = 1;
            identity.style.flexBasis = 212;
            identity.style.minWidth = 154;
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
            var value = MakeLabel(string.Empty, BodyText, Muted);
            value.style.width = 72;
            value.style.flexShrink = 0;
            value.style.marginRight = 8;
            value.style.unityTextAlign = TextAnchor.MiddleRight;
            Truncate(value);
            identity.Add(value);
            var actions = MakeActionRow();
            actions.style.maxWidth = Length.Percent(100);
            actions.style.justifyContent = Justify.FlexEnd;
            actions.style.marginLeft = StyleKeyword.Auto;
            line.Add(actions);
            var move = AddAction(actions, "sceneItemMove", () => Run(item.Object, obj => SceneItems.TryMoveToHost(obj), "sceneItemMoved"));
            Button? extra = item.Category switch
            {
                SceneItems.Kind.Valuable or SceneItems.Kind.Orb => AddAction(actions, "sceneItemRestoreValue",
                    () => Run(item.Object, SceneItems.TryRestoreValue, "sceneItemValueRestored")),
                SceneItems.Kind.Equipment when item.Object.TryGetComponent<ItemBattery>(out _) =>
                    AddAction(actions, "sceneItemRecharge", () => Run(item.Object, SceneItems.TryRecharge, "sceneItemRecharged")),
                _ => null
            };
            var protect = item.Category != SceneItems.Kind.Equipment
                ? AddAction(actions, "sceneItemInvincible", () => ToggleProtection(item.Object))
                : null;
            itemRows.Add((item, row, title, distance, value, move, extra, protect));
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
        button.style.flexShrink = 0;
        button.style.marginRight = 4;
        line.Add(button);
        return button;
    }

    private void Select(PhysGrabObject obj)
    {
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
        foreach (var (item, row, title, distance, value, move, extra, protect) in itemRows)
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
            string amount = SceneItems.ReadValue(item.Object) is int dollars ? $"${SemiFunc.DollarGetString(dollars)}" : "—";
            if (value.text != amount)
                value.text = value.tooltip = amount;
            string? blocked = canMove ? SceneItems.MoveBlockReason(item.Object) : "sceneItemMoveUnavailable";
            SetControlEnabled(move, blocked == null);
            move.tooltip = blocked == null ? move.text : text[blocked];
            if (extra != null)
            {
                bool usable = item.Category == SceneItems.Kind.Equipment
                    ? item.Object && item.Object.TryGetComponent<ItemBattery>(out var battery) && battery.batteryActive && battery.batteryLife < 100f
                    : SceneItems.CanRestoreValue(item.Object);
                SetControlEnabled(extra, blocked == null && usable);
                extra.tooltip = blocked != null ? text[blocked]
                    : usable ? extra.text
                    : text[item.Category == SceneItems.Kind.Equipment ? "sceneItemRecharged" : "sceneItemValueFull"];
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
        }
    }

    private void ToggleProtection(PhysGrabObject obj)
    {
        bool enable = !protection.IsIndividuallyProtected(obj);
        Run(obj, item => protection.SetIndividualProtection(item, enable) ? null : "sceneItemMoveUnavailable",
            enable ? "sceneItemProtected" : "sceneItemProtectionRemoved");
    }

    private void Run(PhysGrabObject obj, Func<PhysGrabObject, string?> action, string success)
    {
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
        if (item.Definition is { } definition && definition)
        {
            if (!itemNames.TryGetValue(definition, out string? name))
                itemNames[definition] = name = text.LocalizedName(definition.itemNameLocalized, definition.itemName);
            if (!string.IsNullOrWhiteSpace(name))
                return name;
        }

        string objectName = item.Object.name;
        const string cloneSuffix = "(Clone)";
        if (objectName.EndsWith(cloneSuffix, StringComparison.Ordinal))
            objectName = objectName.Substring(0, objectName.Length - cloneSuffix.Length).TrimEnd();
        return item.Category switch
        {
            SceneItems.Kind.Valuable => text.ValuableName(objectName),
            SceneItems.Kind.Orb => text["sceneItemOrb"],
            SceneItems.Kind.CosmeticBox => text["sceneItemCosmeticBox"],
            _ => objectName
        };
    }

    private void UpdateCount(int matches, int total = 0) => count.text = !SceneItems.CanRead ? text["sceneItemsOutside"]
        : matches == 0 ? text["sceneItemsEmpty"] : text.Format("sceneItemsCount", matches, total);
}
