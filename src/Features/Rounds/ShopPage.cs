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
    private readonly SliderInt stock;
    private readonly Label stockValue;
    private readonly ConfigEntry<int> stockPercentage;
    private readonly DropdownField shopPicker;
    private readonly Button reload;
    private readonly ShopDrawRules drawRules;
    private readonly RoomActivity activity;
    private readonly Action<string, bool> notify;
    private readonly DropdownField drawCurrency;
    private readonly DropdownField drawToken;
    private readonly SliderInt drawQuantity;
    private readonly Toggle unlimitedDraws;
    private readonly Label drawQuantityValue;
    private Level? currentShop;
    private Level[] shops = Array.Empty<Level>();

    internal ShopPage(UiText text, ManualLogSource logger, ConfigEntry<int> stockPercentage, ShopDrawRules drawRules,
        RoomActivity activity, Action<string, bool> notify)
    {
        this.text = text;
        this.logger = logger;
        this.stockPercentage = stockPercentage;
        this.drawRules = drawRules;
        this.activity = activity;
        this.notify = notify;
        StyleScrollView(this, page: true);
        var drawCard = MakeCard();
        drawCard.style.flexShrink = 0;
        Add(drawCard);
        var drawHeader = MakeActionRow();
        drawHeader.style.justifyContent = Justify.SpaceBetween;
        drawHeader.style.marginBottom = 6;
        var drawHeading = MakeHeading(text["shopDrawRules"]);
        drawHeading.style.marginBottom = 0;
        drawHeading.style.marginRight = 12;
        drawHeader.Add(drawHeading);
        drawCard.Add(drawHeader);
        unlimitedDraws = AddCompactSwitch(drawHeader, text["shopDrawUnlimited"], drawRules.Unlimited.Value, value =>
        {
            if (drawRules.CanConfigure)
                drawRules.Unlimited.Value = value;
            RefreshDrawRules();
        });
        unlimitedDraws.style.marginRight = 0;
        (drawQuantity, drawQuantityValue) = AddSliderRow(drawCard, text["shopDrawQuantity"],
            drawRules.Quantity.Value, 1, ShopDrawRules.MaximumQuantity, amount => amount.ToString(), value =>
        {
            if (drawRules.CanConfigure)
                drawRules.Quantity.Value = value;
        });
        drawCurrency = MakeDropdown(new List<string> { text["shopDrawTokens"], text["shopBalance"] },
            (int)drawRules.Payment.Value, 224);
        MakeControlRow(drawCard, text["shopDrawCurrency"]).Add(drawCurrency);
        drawCurrency.RegisterValueChangedCallback(_ =>
        {
            if (drawRules.CanConfigure && !drawRules.Unlimited.Value && drawCurrency.index >= 0)
                drawRules.Payment.Value = (ShopDrawRules.Currency)drawCurrency.index;
            RefreshDrawRules();
        });
        drawToken = MakeDropdown(TokenTypes.Select(token => ShopDrawRules.TokenName(text, token)).ToList(),
            Math.Max(0, Array.IndexOf(TokenTypes, drawRules.Token.Value)), 224);
        MakeControlRow(drawCard, text["shopDrawTokenType"]).Add(drawToken);
        drawToken.RegisterValueChangedCallback(_ =>
        {
            if (drawRules.CanConfigure && !drawRules.Unlimited.Value
                && drawRules.Payment.Value == ShopDrawRules.Currency.Tokens && drawToken.index >= 0)
                drawRules.Token.Value = TokenTypes[drawToken.index];
        });
        drawCurrency.tooltip = text["shopDrawHint"];

        var balanceCard = MakeCard();
        balanceCard.style.flexShrink = 0;
        Add(balanceCard);
        var balanceHeader = MakeActionRow();
        balanceHeader.style.justifyContent = Justify.SpaceBetween;
        balanceHeader.style.marginBottom = 6;
        var balanceHeading = MakeHeading(text["shopBalance"]);
        balanceHeading.style.marginBottom = 0;
        balanceHeading.style.marginRight = 12;
        balanceHeader.Add(balanceHeading);
        balance = MakeLabel("—", SectionTitle, Ink);
        balanceHeader.Add(balance);
        balanceCard.Add(balanceHeader);
        var balanceActions = AddActions(balanceCard, "shopSetBalance", 224);
        balanceActions.style.flexWrap = Wrap.NoWrap;
        targetBalance = MakeTextField(104, TextAnchor.MiddleRight);
        targetBalance.style.minWidth = 0;
        targetBalance.style.flexShrink = 1;
        targetBalance.tooltip = text["shopBalanceInputHint"];
        balanceActions.Add(targetBalance);
        applyBalance = AddAction(balanceActions, "applyCapacityShort", ApplyBalance, ButtonTone.Primary);
        targetBalance.RegisterValueChangedCallback(_ => RefreshBalanceEditor());

        var inventoryCard = MakeCard();
        inventoryCard.style.flexShrink = 0;
        inventoryCard.Add(MakeHeading(text["shopInventoryAndMap"]));
        Add(inventoryCard);
        (stock, stockValue) = AddSliderRow(inventoryCard, text["shopStock"], ShopStock.ToMultiplier(stockPercentage.Value),
            1, ShopStock.MaximumMultiplier, FormatMultiplier, value =>
        {
            if (CanConfigure())
                stockPercentage.Value = value * ShopStock.PercentPerMultiplier;
        }, first: true);
        stock.RegisterValueChangedCallback(_ => ResetConfirmation());

        var shopActions = AddActions(inventoryCard, "shopMap", 320);
        shopPicker = MakeDropdown(new List<string> { text["noMaps"] }, 0, 192);
        shopPicker.style.flexShrink = 1;
        shopActions.Add(shopPicker);
        reload = AddAction(shopActions, "shopReload", AskReload, ButtonTone.Caution);
        shopPicker.RegisterValueChangedCallback(_ => UpdateReloadButton());

        RegisterCallback<AttachToPanelEvent>(_ => Refresh());

        VisualElement AddActions(VisualElement card, string key, int width)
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

    // 同步设置的读数和可编辑状态一起更新，拖动中的滑条交给公共控件保护。
    internal void Refresh()
    {
        balance.text = RoundControls.Currency is { } amount
            ? text.Format("shopBalanceAmount", SemiFunc.DollarGetString(amount)) : "—";
        RefreshBalanceEditor();
        bool canConfigureStock = CanConfigure();
        SetControlEnabled(stock, canConfigureStock);
        stock.tooltip = text[!ShopStock.Available ? "shopStockUnavailable" : !canConfigureStock ? "midRunHostOnly" : "shopStockHint"];
        SetSliderReadout(stock, stockValue,
            RoomStateSync.Read(stockPercentage) is int percent ? ShopStock.ToMultiplier(percent) : null, FormatMultiplier);
        RefreshShops();
        bool canReload = (RoundControls.CanReloadShop || RoomAdmins.CanAdminRequest) && SelectedShop;
        SetControlEnabled(shopPicker, canReload && shops.Length > 1);
        SetControlEnabled(reload, canReload);
        if (!canReload)
            ResetConfirmation();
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
        SetSwitchValue(unlimitedDraws, roomFree ?? (free ? true : (bool?)null));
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
        && (RoomControls.CurrentRoom == null || RoomControls.HostRoom != null || RoomAdmins.CanAdminRequest);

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
        notify(text[applied ? "shopBalanceApplied" : "shopBalanceRejected"], applied);
        Refresh();
    }

    private void AskReload()
    {
        if (!RoundControls.CanReloadShop && !RoomAdmins.CanAdminRequest)
            return;

        var origin = RunManager.instance.levelCurrent;
        var target = SelectedShop;
        if (target == null || !target)
            return;

        int multiplier = stock.value;
        ConfirmationOverlay.Show(reload, text[target == origin ? "shopConfirmReload" : "shopConfirmSwitch"],
            () => ReloadShop(origin, target, multiplier),
            text.Format("shopReloadPrompt", shopPicker.value, multiplier), caution: true);
    }

    private void ReloadShop(Level origin, Level target, int multiplier)
    {
        if (RoomAdmins.Instance is { } admins && admins.CanRequest)
        {
            string sent = admins.SendTransition(target == origin ? "shopReload" : "shopSwitch", target.name);
            notify(text[sent], sent == "adminRequestSent");
            return;
        }
        string action = target == origin ? "shopReload" : "shopSwitch";
        bool accepted = false;
        try
        {
            if (RoundControls.CanReloadShop && RunManager.instance.levelCurrent == origin)
            {
                stockPercentage.Value = multiplier * ShopStock.PercentPerMultiplier;
                accepted = RoundControls.TryReloadShop(origin, target);
            }
        }
        catch (Exception error)
        {
            logger.LogWarning($"Could not load the selected shop: {error}");
        }

        activity.AddRoundAction(action, accepted, target, "roomShop");
        if (accepted)
            logger.LogInfo($"Shop load requested for {target.name} with stock multiplier {FormatMultiplier(multiplier)}.");
        notify(text[accepted ? "roundTransitionRequested" : "shopReloadRejected"], accepted);
        Refresh();
    }

    private void ResetConfirmation() => ConfirmationOverlay.Dismiss(reload);

    internal void Reset()
    {
        currentShop = null;
        targetBalance.SetValueWithoutNotify(string.Empty);
    }
}
