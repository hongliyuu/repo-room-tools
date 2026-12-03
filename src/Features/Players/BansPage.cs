using System;
using System.Linq;
using RoomTools.Game;
using RoomTools.Localization;
using RoomTools.UI.Controls;
using UnityEngine;
using UnityEngine.UIElements;
using static RoomTools.UI.Controls.Buttons;
using static RoomTools.UI.Controls.Fields.TextFields;
using static RoomTools.UI.Controls.ListControls;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.Features.Players;

internal sealed class BansPage : VisualElement
{
    private readonly UiText text;
    private readonly PlayerBans bans;
    private readonly RoomAdmins admins;
    private readonly TextField search;
    private readonly Action<string, bool> notify;
    private readonly ScrollView rows;
    private int revision = -1;
    private int adminRevision = -1;
    private bool canManage;
    private float nextRemoteRequest;

    internal BansPage(UiText text, PlayerBans bans, RoomAdmins admins, Action<string, bool> notify)
    {
        this.text = text;
        this.bans = bans;
        this.admins = admins;
        this.notify = notify;
        style.flexGrow = 1;
        style.minHeight = 0;
        var card = MakeCard();
        card.style.flexGrow = 1;
        card.style.minHeight = 0;
        Add(card);
        search = MakeTextField(250, TextAnchor.MiddleLeft);
        search.style.maxWidth = Length.Percent(100);
        search.textEdition.placeholder = text["playerSearch"];
        card.Add(search);
        search.style.marginBottom = 8;
        rows = MakeScrollView();
        card.Add(rows);
        search.RegisterValueChangedCallback(_ => Render());
        RegisterCallback<AttachToPanelEvent>(_ => Render());
    }

    internal void Refresh()
    {
        if (RoomAdmins.CanAdminRequest && Time.unscaledTime >= nextRemoteRequest)
        {
            nextRemoteRequest = Time.unscaledTime + 3f;
            admins.SendBanList();
        }
        if (panel != null && (revision != bans.Revision || adminRevision != admins.Revision || canManage != bans.CanUnban(true)))
            Render();
    }

    private void Render()
    {
        rows.Clear();
        string query = search.value?.Trim() ?? string.Empty;
        rows.Add(MakeHeading(text["banList"]));
        int beforeBans = rows.childCount;
        foreach (var ban in bans.ReadBans().OrderBy(entry => entry.Permanent).ThenBy(entry => entry.Name).ToArray())
        {
            AddEntry(ban.Name, ban.Account, text[ban.Permanent ? "banPermanent" : "banRoom"], text["banRemove"],
                text["banConfirmRemove"], bans.CanUnban(ban.Permanent), () => bans.Unban(ban.Account, ban.Permanent));
        }
        if (rows.childCount == beforeBans)
            rows.Add(MakeLabel(text["banEmpty"], BodyText, Muted));
        if (admins.CanEditSaved)
        {
            var heading = MakeHeading(text["adminSaved"]);
            heading.style.marginTop = 12;
            rows.Add(heading);
            int before = rows.childCount;
            foreach (var entry in admins.Saved.OrderBy(entry => entry.Value).ToArray())
                AddEntry(entry.Value, entry.Key, text["adminRole"], text["adminRevoke"],
                    text["adminConfirmRevoke"], true, () => admins.Revoke(entry.Key));
            if (rows.childCount == before)
                rows.Add(MakeLabel(text["adminEmpty"], BodyText, Muted));
        }
        revision = bans.Revision;
        adminRevision = admins.Revision;
        canManage = bans.CanUnban(true);

        void AddEntry(string player, string account, string scope, string caption, string confirm, bool enabled, Func<string> action)
        {
            string name = string.IsNullOrWhiteSpace(player) ? text["unnamed"] : player;
            if (!name.Contains(query, StringComparison.CurrentCultureIgnoreCase)
                && !account.Contains(query, StringComparison.OrdinalIgnoreCase))
                return;
            var row = MakeControlRow(rows, string.Empty, first: rows.childCount == 0);
            row[0].RemoveFromHierarchy();
            var identity = new VisualElement();
            identity.style.flexGrow = 1;
            identity.style.minWidth = 100;
            identity.style.flexShrink = 1;
            var title = MakeLabel(name, BodyText, Ink);
            Truncate(title);
            title.tooltip = name;
            identity.Add(title);
            var detail = MakeLabel(scope + " · " + account, SmallText, Muted);
            Truncate(detail);
            detail.tooltip = detail.text;
            identity.Add(detail);
            row.Add(identity);
            var actions = MakeActionRow();
            row.Add(actions);
            var unban = MakeButton(caption, null, Surface, Accent);
            actions.Add(unban);
            SetControlEnabled(unban, enabled);
            unban.clicked += () => ConfirmationOverlay.Show(unban, confirm, () =>
            {
                string result = RoomAdmins.Instance is { } admin && admin.CanRequest
                    ? admin.SendUnban(account, scope == text["banPermanent"])
                    : action();
                notify(text[result], result is "banRemoved" or "banOtherScopeRemains" or "adminRequestSent");
                Render();
            }, name, caution: true);
        }
    }
}
