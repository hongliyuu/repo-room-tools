using System;
using RoomTools.Game;
using RoomTools.Localization;
using RoomTools.UI.Controls;
using UnityEngine;
using UnityEngine.UIElements;
using static RoomTools.UI.Controls.Buttons;
using static RoomTools.UI.Controls.ListControls;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.Features.Items;

internal sealed class SceneObjectRow : VisualElement
{
    private readonly UiText text;
    private readonly bool vehicles;
    private readonly SceneItemProtection? protection;
    private readonly Button move;
    private readonly Button movePlayer;
    private readonly Button extra;
    private readonly Button? last;
    private SceneItems.Entry entry;
    private bool restoreValue;
    private bool rechargeable;
    private bool equipment;
    private bool protectable;

    internal ObjectListColumns Cells { get; }
    private Label Distance => Cells.Metrics[0];
    private Label? Value => Cells.Metrics.Length > 1 ? Cells.Metrics[1] : null;

    internal SceneObjectRow(UiText text, SceneItemProtection? protection,
        Action<PhysGrabObject, Func<PhysGrabObject, string?>, string> run, bool vehicles, int actionWidth)
    {
        this.text = text;
        this.vehicles = vehicles;
        this.protection = protection;
        Cells = MakeColumns(text, actionWidth, heading: false);
        Cells.style.flexGrow = 1;
        Add(Cells);
        move = AddAction("sceneItemMove", () =>
        {
            if (entry.Object)
                run(entry.Object, SceneItems.TryMoveToHost, vehicles ? "sceneVehicleMoved" : "sceneItemMoved");
        }, ButtonTone.Primary);
        movePlayer = AddAction("sceneObjectGoTo", () =>
        {
            if (entry.Object)
                run(entry.Object, PlayerRoster.TryMoveNear, "playerMoveSent");
        });
        extra = AddAction("sceneItemRecharge", () =>
        {
            if (!entry.Object)
                return;
            if (restoreValue)
                run(entry.Object, SceneItemActions.TryRestoreValue, "sceneItemValueRestored");
            else if (rechargeable)
                run(entry.Object, SceneItems.TryRecharge, "sceneItemRecharged");
        });
        if (protection == null)
            return;

        var itemAction = AddAction("sceneItemEnableProtection");
        last = itemAction;
        itemAction.clicked += () =>
        {
            var target = entry.Object;
            if (!target)
                return;
            if (equipment)
            {
                if (SceneItemActions.DeleteEquipmentBlockReason(target) != null)
                    return;
                bool shopItem = SceneItems.IsShopItem(target.GetComponent<ItemAttributes>());
                ConfirmationOverlay.Show(itemAction, text["sceneEquipmentConfirmDelete"],
                    () => run(target, SceneItemActions.TryDeleteEquipment, shopItem ? "sceneShopItemDeleted" : "sceneEquipmentDeleted"),
                    text.Format(shopItem ? "sceneShopItemDeletePrompt" : "sceneEquipmentDeletePrompt", Cells.NameLabel.text));
                return;
            }
            if (protectable)
            {
                bool enable = !protection.IsIndividuallyProtected(target);
                run(target, item => protection.SetIndividualProtection(item, enable),
                    enable ? "sceneItemProtected" : "sceneItemProtectionRemoved");
            }
        };
    }

    // 行复用时重置确认和按钮样式，避免按钮仍指向上一个物品。
    internal void Bind(SceneItems.Entry item, string name, bool compact, Vector3? origin)
    {
        Unbind();
        entry = item;
        equipment = item.Category == SceneItems.Kind.Equipment;
        restoreValue = item.Category is SceneItems.Kind.Valuable or SceneItems.Kind.Orb;
        protectable = restoreValue || item.Category == SceneItems.Kind.CosmeticBox;
        movePlayer.style.display = DisplayStyle.Flex;
        rechargeable = (equipment || item.Category == SceneItems.Kind.Vehicle) && item.Object
            && item.Object.TryGetComponent<ItemBattery>(out _);
        Cells.NameLabel.text = Cells.NameLabel.tooltip = name;
        Cells.Arrange(compact);
        extra.style.visibility = restoreValue || rechargeable ? Visibility.Visible : Visibility.Hidden;
        extra.text = text[restoreValue ? "sceneItemRestoreValue" : "sceneItemRecharge"];
        // 修复货值用警示色，充电用主操作色。
        extra.style.backgroundColor = restoreValue ? WarningBackground : Accent;
        extra.style.color = restoreValue ? Warning : Surface;
        if (last != null)
        {
            last.style.visibility = equipment || protectable ? Visibility.Visible : Visibility.Hidden;
            last.style.color = equipment ? Danger : Accent;
            SetButtonSelected(last, false, equipment ? DangerBackground : Surface);
        }
        Refresh(origin);
    }

    internal void Unbind()
    {
        if (last != null)
            ConfirmationOverlay.Dismiss(last);
        entry = default;
    }

    internal void Refresh(Vector3? origin)
    {
        var target = entry.Object;
        if (target is null || !target)
        {
            if (last != null)
            {
                ConfirmationOverlay.Dismiss(last);
                SetAvailability(last, "sceneItemGone");
            }
            Distance.text = "—";
            if (Value is { } emptyValue)
                emptyValue.text = emptyValue.tooltip = "—";
            SetAvailability(move, "sceneItemGone");
            SetAvailability(movePlayer, "sceneItemGone");
            SetAvailability(extra, "sceneItemGone");
            return;
        }
        Distance.text = origin is { } position
            ? text.Format("sceneItemDistance", Mathf.RoundToInt(Vector3.Distance(position, target.transform.position))) : "—";
        if (Value is { } value)
            value.text = value.tooltip = (vehicles
                ? SceneItems.ReadStoredValue(target) : SceneItems.ReadValue(target)) is int dollars
                ? "$" + SemiFunc.DollarGetString(dollars) : "—";
        SetAvailability(move, SceneItems.MoveToHostBlockReason(target));
        SetAvailability(movePlayer, PlayerRoster.CanMoveNear(target) || RoomAdmins.Instance?.CanRequest == true
            ? null : "sceneItemMoveUnavailable");
        if (restoreValue)
            SetAvailability(extra, SceneItemActions.RestoreValueBlockReason(target));
        else if (rechargeable)
            SetAvailability(extra, SceneItems.RechargeBlockReason(target, out _));
        if (last == null)
            return;
        if (equipment)
        {
            string? blocked = SceneItemActions.DeleteEquipmentBlockReason(target);
            if (blocked != null)
                ConfirmationOverlay.Dismiss(last);
            last.text = text["sceneEquipmentDelete"];
            string hint = target.TryGetComponent<ItemAttributes>(out var attributes) && SceneItems.IsShopItem(attributes)
                ? "sceneShopItemDeleteHint" : "sceneEquipmentDeleteHint";
            SetAvailability(last, blocked, hint);
        }
        else if (protectable && protection != null)
        {
            bool active = protection.IsIndividuallyProtected(target);
            last.text = text[active ? "sceneItemRemoveProtection" : "sceneItemEnableProtection"];
            SetButtonSelected(last, active, Surface, AccentBackground);
            SetAvailability(last, protection.IndividualProtectionBlockReason(target));
        }
    }

    private Button AddAction(string key, Action? action = null, ButtonTone tone = ButtonTone.Standard)
    {
        var button = MakeButton(text[key], action, tone);
        AddListActionSlot(Cells.Actions, button);
        return button;
    }

    private void SetAvailability(Button button, string? blocked, string? help = null)
    {
        SetControlEnabled(button, blocked == null);
        button.tooltip = (blocked ?? help) is { } key ? text[key] : button.text;
    }

    // 表头和数据行使用相同的读数列：距离、货值。
    internal static ObjectListColumns MakeColumns(UiText text, int actionWidth, bool heading)
    {
        var distance = (65, heading ? text["sceneObjectDistance"] : string.Empty);
        var metrics = new[] { distance, (76, heading ? text["sceneObjectValue"] : "") };
        return new ObjectListColumns(actionWidth, heading, heading ? text["sceneObjectName"] : "",
            heading ? text["sceneObjectActions"] : "", metrics);
    }
}
