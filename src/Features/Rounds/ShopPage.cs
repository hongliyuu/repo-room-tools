using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using BepInEx.Configuration;
using BepInEx.Logging;
using RoomTools.Game;
using RoomTools.Localization;
using RoomTools.UI.Controls;
using UnityEngine;
using UnityEngine.UIElements;
using static RoomTools.UI.Controls.Buttons;
using static RoomTools.UI.Controls.Fields.SliderFields;
using static RoomTools.UI.Controls.Fields.DropdownFields;
using static RoomTools.UI.Controls.Fields.TextFields;
using static RoomTools.UI.Controls.Fields.ToggleFields;
using static RoomTools.UI.Controls.ListControls;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.Features.Rounds;

internal sealed class ShopPage : ScrollView
{
    private const int ActionWidth = 112;
    private static readonly ShopDrawRules.TokenType[] TokenTypes =
    {
        ShopDrawRules.TokenType.Latest,
        ShopDrawRules.TokenType.Common,
        ShopDrawRules.TokenType.Uncommon,
        ShopDrawRules.TokenType.Rare,
        ShopDrawRules.TokenType.UltraRare
    };
    private readonly UiText text;
    private readonly ManualLogSource logger;
    private readonly Label balance;
    private readonly TextField targetBalance;
    private readonly Button applyBalance;
    private readonly Label balanceFeedback;
    private readonly SliderInt stock;
    private readonly ConfigEntry<int> stockPercentage;
    private readonly DropdownField shopPicker;
    private readonly InlineConfirmation reloadConfirmation;
    private readonly Button reload;
    private readonly Label reloadPrompt;
    private readonly Label hint;
    private readonly ShopDrawRules drawRules;
    private readonly RoomActivity activity;
    private readonly DropdownField drawCurrency;
    private readonly DropdownField drawToken;
    private readonly SliderInt drawQuantity;
    private readonly Toggle unlimitedDraws;
    private readonly Label drawQuantityValue;
    private Level? currentShop;
    private Level[] shops = Array.Empty<Level>();

    internal ShopPage(UiText text, ManualLogSource logger, ConfigEntry<int> stockPercentage, ShopDrawRules drawRules,
        RoomActivity activity)
    {
        this.text = text;
        this.logger = logger;
        this.stockPercentage = stockPercentage;
        this.drawRules = drawRules;
        this.activity = activity;
        reloadConfirmation = new InlineConfirmation(text["cancel"]);
        StyleScrollView(this, page: true);
        var card = MakeCard();
        card.style.paddingTop = 2;
        Add(card);

        balance = MakeLabel("—", BodyText, Ink);
        MakeControlRow(card, text["shopBalance"], first: true).Add(balance);

        var balanceActions = AddActions("shopSetBalance", 230);
        balanceActions.style.flexWrap = Wrap.NoWrap;
        targetBalance = MakeTextField(110, TextAnchor.MiddleRight);
        targetBalance.style.minWidth = 0;
        targetBalance.style.flexShrink = 1;
        targetBalance.tooltip = text["shopBalanceInputHint"];
        balanceActions.Add(targetBalance);
        applyBalance = AddAction(balanceActions, "applyCapacityShort", ApplyBalance, ButtonTone.Primary);
        balanceFeedback = MakeLabel(string.Empty, SmallText, Muted);
        balanceFeedback.style.whiteSpace = WhiteSpace.Normal;
        balanceFeedback.style.display = DisplayStyle.None;
        card.Add(balanceFeedback);
        targetBalance.RegisterValueChangedCallback(_ =>
        {
            ResetBalanceFeedback();
            RefreshBalanceEditor();
        });

        var stockActions = AddActions("shopStock", 200);
        var group = MakeActionRow();
        group.style.flexWrap = Wrap.NoWrap;
        group.style.width = 200;
        group.style.maxWidth = Length.Percent(100);
        stockActions.Add(group);
        stock = MakeNumberControl(string.Empty, ShopStock.ToMultiplier(stockPercentage.Value), 1, ShopStock.MaximumMultiplier, value =>
        {
            if (CanConfigure())
                stockPercentage.Value = value * ShopStock.PercentPerMultiplier;
        });
        stock.tooltip = text["shopStock"];
        stock.style.flexGrow = 1;
        stock.style.minWidth = 32;
        stock.style.marginTop = 0;
        stock.labelElement.style.display = DisplayStyle.None;
        group.Add(stock);
        var multiplier = MakeLabel(FormatMultiplier(stock.value), BodyText, Ink);
        multiplier.style.minWidth = 44;
        multiplier.style.marginLeft = 8;
        multiplier.style.unityTextAlign = TextAnchor.MiddleRight;
        group.Add(multiplier);
        stock.RegisterValueChangedCallback(change =>
        {
            multiplier.text = FormatMultiplier(change.newValue);
            ResetConfirmation();
        });
        stock.schedule.Execute(() => SetSliderReadout(stock, multiplier,
            RoomStateSync.Read(stockPercentage) is int percent ? ShopStock.ToMultiplier(percent) : null,
            FormatMultiplier)).Every(500);

        var shopActions = AddActions("shopMap", 320);
        shopPicker = MakeDropdown(new List<string> { text["noMaps"] }, 0, 192);
        shopPicker.style.flexShrink = 1;
        shopActions.Add(shopPicker);
        reload = AddAction(shopActions, "shopReload", AskReload, ButtonTone.Caution);
        reloadPrompt = MakeLabel(string.Empty, SmallText, Warning);
        reloadPrompt.style.whiteSpace = WhiteSpace.Normal;
        reloadPrompt.style.display = DisplayStyle.None;
        card.Add(reloadPrompt);
        shopPicker.RegisterValueChangedCallback(_ => UpdateReloadButton());

        hint = MakeLabel(string.Empty, SmallText, Muted);
        hint.style.whiteSpace = WhiteSpace.Normal;
        card.Add(hint);

        var drawCard = MakeCard();
        Add(drawCard);
        drawCard.Add(MakeHeading(text["shopDrawRules"]));
        drawCurrency = MakeDropdown(new List<string> { text["shopDrawTokens"], text["shopBalance"] },
            (int)drawRules.Payment.Value, 160);
        MakeControlRow(drawCard, text["shopDrawCurrency"], first: true).Add(drawCurrency);
        drawCurrency.RegisterValueChangedCallback(_ =>
        {
            if (drawRules.CanConfigure)
                drawRules.Payment.Value = (ShopDrawRules.Currency)drawCurrency.index;
            RefreshDrawRules();
        });
        drawToken = MakeDropdown(TokenTypes.Select(token => ShopDrawRules.TokenName(text, token)).ToList(),
            Math.Max(0, Array.IndexOf(TokenTypes, drawRules.Token.Value)), 160);
        MakeControlRow(drawCard, text["shopDrawTokenType"]).Add(drawToken);
        drawToken.RegisterValueChangedCallback(_ =>
        {
            if (drawRules.CanConfigure && drawToken.index >= 0)
                drawRules.Token.Value = TokenTypes[drawToken.index];
        });
        var quantityRow = MakeActionRow();
        quantityRow.style.width = 200;
        quantityRow.style.maxWidth = Length.Percent(100);
        quantityRow.style.flexWrap = Wrap.NoWrap;
        MakeControlRow(drawCard, text["shopDrawQuantity"]).Add(quantityRow);
        drawQuantity = MakeNumberControl(string.Empty, drawRules.Quantity.Value, 1, ShopDrawRules.MaximumQuantity, value =>
        {
            if (drawRules.CanConfigure)
                drawRules.Quantity.Value = value;
        });
        drawQuantity.style.flexGrow = 1;
        drawQuantity.style.minWidth = 32;
        drawQuantity.style.marginTop = 0;
        drawQuantity.labelElement.style.display = DisplayStyle.None;
        quantityRow.Add(drawQuantity);
        drawQuantityValue = MakeLabel(string.Empty, SmallText, Ink);
        drawQuantityValue.style.width = 45;
        drawQuantityValue.style.unityTextAlign = TextAnchor.MiddleRight;
        quantityRow.Add(drawQuantityValue);
        drawQuantity.RegisterValueChangedCallback(change => drawQuantityValue.text = change.newValue.ToString());
        unlimitedDraws = MakeCheckbox(text["shopDrawUnlimited"], value =>
        {
            if (drawRules.CanConfigure)
                drawRules.Unlimited.Value = value;
            RefreshDrawRules();
        });
        unlimitedDraws.SetValueWithoutNotify(drawRules.Unlimited.Value);
        drawCard.Add(unlimitedDraws);
        var drawHint = MakeLabel(text["shopDrawHint"], SmallText, Muted);
        drawHint.style.whiteSpace = WhiteSpace.Normal;
        drawCard.Add(drawHint);

        RegisterCallback<AttachToPanelEvent>(_ => Refresh());
        RegisterCallback<DetachFromPanelEvent>(_ => ResetConfirmation());

        VisualElement AddActions(string key, int width)
        {
            var actions = MakeActionRow();
            actions.style.justifyContent = Justify.FlexEnd;
            actions.style.width = width;
            actions.style.maxWidth = Length.Percent(100);
            actions.style.flexShrink = 0;
            actions.style.marginLeft = StyleKeyword.Auto;
            MakeControlRow(card, text[key]).Add(actions);
            return actions;
        }

        Button AddAction(VisualElement actions, string key, Action run, ButtonTone tone)
        {
            var button = MakeButton(text[key], run, tone);
            button.style.minWidth = ActionWidth;
            button.style.flexShrink = 0;
            button.style.marginLeft = 8;
            button.style.marginRight = 0;
            actions.Add(button);
            return button;
        }
    }

    internal void Refresh()
    {
        balance.text = RoundControls.Currency is { } amount
            ? text.Format("shopBalanceAmount", SemiFunc.DollarGetString(amount)) : "—";
        RefreshBalanceEditor();
        SetControlEnabled(stock, CanConfigure());
        RefreshShops();
        bool canReload = RoundControls.CanReloadShop && SelectedShop;
        SetControlEnabled(shopPicker, canReload && shops.Length > 1);
        SetControlEnabled(reload, canReload);
        if (!canReload)
            ResetConfirmation();
        hint.text = text[!ShopStock.Available ? "shopStockUnavailable" : !CanConfigure() ? "midRunHostOnly" : "shopStockHint"];
        RefreshDrawRules();
    }

    private void RefreshDrawRules()
    {
        bool canConfigure = drawRules.CanConfigure;
        var roomFree = RoomStateSync.Read(drawRules.Unlimited);
        var payment = RoomStateSync.Read(drawRules.Payment);
        var quantity = RoomStateSync.Read(drawRules.Quantity);
        var token = RoomStateSync.Read(drawRules.Token);
        bool free = roomFree ?? drawRules.UnlimitedForLocal;
        SetCheckboxValue(unlimitedDraws, roomFree ?? (free ? true : (bool?)null));
        SetControlEnabled(unlimitedDraws, canConfigure);
        drawCurrency.SetValueWithoutNotify(payment is { } currency && (uint)currency < drawCurrency.choices.Count
            ? drawCurrency.choices[(int)currency] : "—");
        drawToken.SetValueWithoutNotify(token is { } rarity ? ShopDrawRules.TokenName(text, rarity) : "—");
        SetControlEnabled(drawCurrency, canConfigure && !free);
        SetControlEnabled(drawToken, canConfigure && !free && drawRules.Payment.Value == ShopDrawRules.Currency.Tokens);
        SetControlEnabled(drawQuantity, canConfigure);
        SetSliderReadout(drawQuantity, drawQuantityValue, quantity, amount => amount.ToString());
    }

    private Level? SelectedShop => shopPicker.index >= 0 && shopPicker.index < shops.Length
        ? shops[shopPicker.index] : null;

    private void RefreshShops()
    {
        var run = RunManager.instance;
        var maps = run ? run.levelShop : null;
        var shop = run && run.levelCurrent && maps?.Contains(run.levelCurrent) == true ? run.levelCurrent : null;
        var available = shop && maps != null
            ? maps.Where(level => level && !string.IsNullOrEmpty(level.name)).Distinct().ToArray()
            : Array.Empty<Level>();
        if (shop == currentShop && shops.SequenceEqual(available))
            return;

        var preferred = shop == currentShop ? SelectedShop : shop;
        currentShop = shop;
        shops = available;
        var names = shops.Select(text.MapName).ToList();
        var repeated = names.GroupBy(name => name).Where(group => group.Count() > 1)
            .Select(group => group.Key).ToHashSet();
        for (int index = 0; index < names.Count; index++)
            if (repeated.Contains(names[index]))
                names[index] = $"{names[index]} ({index + 1})";

        shopPicker.choices = names.Count > 0 ? names : new List<string> { text["noMaps"] };
        int selectedIndex = Array.IndexOf(shops, preferred);
        if (selectedIndex < 0)
            selectedIndex = Array.IndexOf(shops, shop);
        shopPicker.index = Math.Max(0, selectedIndex);
        UpdateReloadButton();
    }

    private void UpdateReloadButton()
    {
        ResetConfirmation();
        var target = SelectedShop;
        reload.text = text[target && target != currentShop ? "shopSwitch" : "shopReload"];
    }

    private static bool CanConfigure() => ShopStock.Available
        && (RoomControls.CurrentRoom == null || RoomControls.HostRoom != null);

    private static string FormatMultiplier(int multiplier) => $"×{multiplier}";

    private void RefreshBalanceEditor()
    {
        bool available = RoundControls.CanSetShopCurrency;
        SetControlEnabled(targetBalance, available);
        SetControlEnabled(applyBalance, available && TryReadBalance(out int amount) && amount != RoundControls.Currency);
    }

    private bool TryReadBalance(out int amount) =>
        int.TryParse(targetBalance.value, NumberStyles.None, CultureInfo.InvariantCulture, out amount);

    private void ApplyBalance()
    {
        if (!TryReadBalance(out int amount) || amount == RoundControls.Currency)
            return;

        bool applied = false;
        try
        {
            applied = RoundControls.TrySetShopCurrency(amount);
        }
        catch (Exception error)
        {
            logger.LogWarning($"Could not set team shop balance: {error}");
        }

        if (applied)
            targetBalance.SetValueWithoutNotify(string.Empty);
        balanceFeedback.text = text[applied ? "shopBalanceApplied" : "shopBalanceRejected"];
        balanceFeedback.style.color = applied ? Positive : Danger;
        balanceFeedback.style.display = DisplayStyle.Flex;
        Refresh();
    }

    private void AskReload()
    {
        if (reloadConfirmation.TryConfirm(reload) || !RoundControls.CanReloadShop)
            return;

        var origin = RunManager.instance.levelCurrent;
        var target = SelectedShop;
        if (target == null || !target)
            return;

        reloadConfirmation.Arm(reload, text[target == origin ? "shopConfirmReload" : "shopConfirmSwitch"],
            () => ReloadShop(origin, target), reloadPrompt,
            text.Format("shopReloadPrompt", shopPicker.value, stock.value), caution: true);
    }

    private void ReloadShop(Level origin, Level target)
    {
        string action = target == origin ? "shopReload" : "shopSwitch";
        bool accepted = false;
        try
        {
            if (RoundControls.CanReloadShop && RunManager.instance.levelCurrent == origin)
            {
                stockPercentage.Value = stock.value * ShopStock.PercentPerMultiplier;
                accepted = RoundControls.TryReloadShop(origin, target);
            }
        }
        catch (Exception error)
        {
            logger.LogWarning($"Could not load the selected shop: {error}");
        }

        activity.AddRoundAction(action, accepted, target, "roomShop");
        if (accepted)
        {
            logger.LogInfo($"Shop load requested for {target.name} with stock multiplier {FormatMultiplier(stock.value)}.");
            Refresh();
            return;
        }
        reloadPrompt.text = text["shopReloadRejected"];
        reloadPrompt.style.display = DisplayStyle.Flex;
    }

    internal void ResetConfirmation()
    {
        reloadConfirmation.Reset();
        reloadPrompt.style.display = DisplayStyle.None;
    }

    internal void Reset()
    {
        currentShop = null;
        targetBalance.SetValueWithoutNotify(string.Empty);
        ResetBalanceFeedback();
    }

    private void ResetBalanceFeedback() => balanceFeedback.style.display = DisplayStyle.None;
}
