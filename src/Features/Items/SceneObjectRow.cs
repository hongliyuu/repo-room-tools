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
    internal const int CompactHeight = 72;

    private readonly UiText text;
    private readonly SceneItemProtection? protection;
    private readonly InlineConfirmation confirmation;
    private readonly Button move;
    private readonly Button extra;
    private readonly Button? last;
    private SceneItems.Entry entry;
    private bool restoreValue;
    private bool rechargeable;
    private bool equipment;
    private bool protectable;

    internal Columns Cells { get; }

    internal SceneObjectRow(UiText text, SceneItemProtection? protection, InlineConfirmation confirmation,
        Action<PhysGrabObject, Func<PhysGrabObject, string?>, string> run, bool vehicles, int actionWidth)
    {
        this.text = text;
        this.protection = protection;
        this.confirmation = confirmation;
        Cells = new Columns(text, vehicles, actionWidth, heading: false);
        Cells.style.flexGrow = 1;
        Add(Cells);
        move = AddAction("sceneItemMove", () =>
        {
            if (entry.Object)
                run(entry.Object, SceneItems.TryMoveToHost, vehicles ? "sceneVehicleMoved" : "sceneItemMoved");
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
                if (confirmation.TryConfirm(itemAction) || SceneItemActions.DeleteEquipmentBlockReason(target) != null)
                    return;
                confirmation.Arm(itemAction, text["sceneEquipmentConfirmDelete"],
                    () => run(target, SceneItemActions.TryDeleteEquipment, "sceneEquipmentDeleted"), showCancel: false);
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
        rechargeable = (equipment || item.Category == SceneItems.Kind.Vehicle) && item.Object
            && item.Object.TryGetComponent<ItemBattery>(out _);
        Cells.NameLabel.text = Cells.NameLabel.tooltip = name;
        Cells.Arrange(compact);
        extra.style.visibility = restoreValue || rechargeable ? Visibility.Visible : Visibility.Hidden;
        extra.text = text[restoreValue ? "sceneItemRestoreValue" : "sceneItemRecharge"];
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
            confirmation.Reset(last);
        entry = default;
    }

    internal void Refresh(Vector3? origin)
    {
        var target = entry.Object;
        if (target is null || !target)
        {
            if (last != null)
            {
                confirmation.Reset(last);
                SetAvailability(last, "sceneItemGone");
            }
            Cells.Distance.text = "—";
            if (Cells.Value is { } emptyValue)
                emptyValue.text = emptyValue.tooltip = "—";
            SetAvailability(move, "sceneItemGone");
            SetAvailability(extra, "sceneItemGone");
            return;
        }
        Cells.Distance.text = origin is { } position
            ? text.Format("sceneItemDistance", Mathf.RoundToInt(Vector3.Distance(position, target.transform.position))) : "—";
        if (Cells.Value is { } value)
            value.text = value.tooltip = SceneItems.ReadValue(target) is int dollars
                ? "$" + SemiFunc.DollarGetString(dollars) : "—";
        SetAvailability(move, SceneItems.MoveToHostBlockReason(target));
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
                confirmation.Reset(last);
            if (!confirmation.IsArmed(last))
                last.text = text["sceneEquipmentDelete"];
            SetAvailability(last, blocked, "sceneEquipmentDeleteHint");
        }
        else if (protectable && protection != null)
        {
            bool active = protection.IsIndividuallyProtected(target);
            last.text = text[active ? "sceneItemRemoveProtection" : "sceneItemEnableProtection"];
            SetButtonSelected(last, active, Surface, AccentBackground);
            SetAvailability(last, protection.IndividualProtectionBlockReason(target));
        }
    }

    private Button AddAction(string key, Action? action = null)
    {
        var button = MakeButton(text[key], action, Surface, Accent);
        AddListActionSlot(Cells.Actions, button);
        return button;
    }

    private void SetAvailability(Button button, string? blocked, string? help = null)
    {
        SetControlEnabled(button, blocked == null);
        button.tooltip = (blocked ?? help) is { } key ? text[key] : button.text;
    }

    internal sealed class Columns : VisualElement
    {
        private readonly VisualElement identity;
        private readonly bool heading;
        internal Label NameLabel { get; }
        internal Label Distance { get; }
        internal Label? Value { get; }
        internal VisualElement Actions { get; }

        internal Columns(UiText text, bool vehicles, int actionWidth, bool heading)
        {
            this.heading = heading;
            StyleObjectListRow(this);
            style.alignItems = Align.Center;
            if (heading)
            {
                style.minHeight = 29;
                style.backgroundColor = WindowBackground;
            }

            identity = MakeActionRow();
            identity.style.flexWrap = Wrap.NoWrap;
            identity.style.minWidth = 0;
            Add(identity);
            NameLabel = MakeLabel(heading ? text["sceneObjectName"] : string.Empty, heading ? SmallText : BodyText,
                heading ? Muted : Ink);
            StyleObjectListName(NameLabel);
            identity.Add(NameLabel);
            Distance = MakeObjectListMetric(65);
            identity.Add(Distance);
            if (!vehicles)
            {
                Value = MakeObjectListMetric(76);
                identity.Add(Value);
            }

            Actions = MakeActionRow();
            Actions.style.flexWrap = Wrap.NoWrap;
            Actions.style.flexShrink = 0;
            Actions.style.width = actionWidth;
            Actions.style.maxWidth = Length.Percent(100);
            Add(Actions);

            if (heading)
            {
                Distance.text = text["sceneObjectDistance"];
                if (Value != null)
                    Value.text = text["sceneObjectValue"];
                var label = MakeLabel(text["sceneObjectActions"], SmallText, Muted);
                label.style.marginLeft = 4;
                Actions.Add(label);
            }
            Arrange(compact: false);
        }

        internal void Arrange(bool compact)
        {
            bool stacked = compact && !heading;
            style.flexDirection = stacked ? FlexDirection.Column : FlexDirection.Row;
            style.justifyContent = Justify.Center;
            identity.style.flexGrow = stacked ? 0 : 1;
            identity.style.flexBasis = stacked ? new StyleLength(StyleKeyword.Auto) : new StyleLength(0f);
            identity.style.width = stacked ? Length.Percent(100) : StyleKeyword.Auto;
            Actions.style.display = heading && compact ? DisplayStyle.None : DisplayStyle.Flex;
            Actions.style.alignSelf = stacked ? Align.FlexEnd : Align.Center;
            Actions.style.marginTop = stacked ? 4 : 0;
        }
    }
}
