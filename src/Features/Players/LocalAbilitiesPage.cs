using System;
using System.Collections.Generic;
using System.Linq;
using RoomTools.Game;
using RoomTools.Localization;
using RoomTools.UI.Controls;
using RoomTools.UI.Controls.Fields;
using UnityEngine.UIElements;
using static RoomTools.UI.Controls.Fields.ToggleFields;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.Features.Players;

// 本机能力独立于在线玩家管理，客机只修改自己的本地偏好和输入状态。
internal sealed class LocalAbilitiesPage : VisualElement
{
    private readonly UiText text;
    private readonly PlayerAbilities abilities;
    private readonly Action<string, bool> notify;
    private readonly Toggle stamina;
    private readonly Toggle invincible;
    private readonly Toggle noStagger;
    private readonly Toggle flight;
    private readonly Label flightHint;
    private PlayerSummary? local;

    internal LocalAbilitiesPage(UiText text, PlayerAbilities abilities, ShortcutCapture shortcutCapture,
        Action<string, bool> notify)
    {
        this.text = text;
        this.abilities = abilities;
        this.notify = notify;
        style.flexGrow = 1;
        style.minHeight = 0;
        Add(new WorkspaceHeader(text["localAbilities"]));

        var card = new SectionCard(text["playerPersonalAbilities"]);
        Add(card);
        stamina = AddCompactSwitch(card.Body, text["playerUnlimitedStamina"], false,
            value => SetAbility(true, value));
        invincible = AddCompactSwitch(card.Body, text["playerInvincible"], false,
            value => SetAbility(false, value));
        noStagger = AddCompactSwitch(card.Body, text["playerNoStagger"], false, value =>
        {
            if (abilities.CanConfigure)
                abilities.SetNoStagger(value);
            Refresh();
        });
        noStagger.tooltip = text["playerNoStaggerHint"];

        var flightRow = new ActionToolbar();
        card.AddContent(flightRow);
        flight = AddCompactSwitch(flightRow, text["playerFlightToggle"], false, enabled =>
        {
            if (enabled == abilities.IsFlying)
                return;
            bool changed = abilities.ToggleFlight();
            notify(text[changed
                ? abilities.IsFlying ? "playerFlightStarted" : "playerFlightStopped"
                : "playerActionUnavailable"], changed);
            Refresh();
        });
        flight.tooltip = text["playerFlightProtection"] + "\n" + text["playerFlightControls"];
        flightRow.Add(shortcutCapture.CreateFixedField(text["playerFlightShortcut"], abilities.FlightShortcut));

        flightHint = MakeLabel(text["playerFlightControls"], SmallText, Muted);
        flightHint.style.whiteSpace = WhiteSpace.Normal;
        card.AddContent(flightHint);

        Refresh();
        RegisterCallback<AttachToPanelEvent>(_ => Refresh());
        schedule.Execute(Refresh).Every(500);
    }

    private void Refresh()
    {
        var players = new List<PlayerSummary>();
        PlayerRoster.ReadInto(players);
        local = players.FirstOrDefault(PlayerAbilities.IsLocal);
        var values = local is { } player ? abilities.Read(player) : null;
        SetSwitchValue(stamina, values?.Stamina);
        SetSwitchValue(invincible, values?.Invincible);
        SetSwitchValue(noStagger, abilities.NoStaggerValue);
        SetSwitchValue(flight, abilities.IsFlying);

        bool canEdit = abilities.CanConfigure && values.HasValue;
        SetControlEnabled(stamina, canEdit && !abilities.StaminaAssigned);
        SetControlEnabled(invincible, canEdit && !abilities.InvincibleAssigned);
        SetControlEnabled(noStagger, abilities.CanConfigure);
        SetControlEnabled(flight, abilities.IsFlying || abilities.CanFly);
        flightHint.text = abilities.IsFlying ? text["playerFlightProtection"] : text["playerFlightControls"];
    }

    private void SetAbility(bool staminaAbility, bool value)
    {
        if (local is not { } player || !abilities.Set(player, staminaAbility, value))
            notify(text["playerActionUnavailable"], false);
        Refresh();
    }
}
