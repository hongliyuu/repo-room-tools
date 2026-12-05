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

// 封禁和管理员名单使用同一搜索栏、两块并排名单，减少纵向滚动和混淆。
internal sealed class BansPage : VisualElement
{
    private readonly UiText text;
    private readonly PlayerBans bans;
    private readonly RoomAdmins admins;
    private readonly TextField search;
    private readonly Action<string, bool> notify;
    private readonly ScrollView banRows;
    private readonly ScrollView adminRows;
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
        Add(new WorkspaceHeader(text["playersBans"]));

        var toolbar = new ActionToolbar();
        search = MakeTextField(280, TextAnchor.MiddleLeft);
        search.style.maxWidth = Length.Percent(100);
        search.textEdition.placeholder = text["playerSearch"];
        toolbar.AddControl(search);
        Add(toolbar);

        var workspace = new SplitWorkspace();
        Add(workspace);
        var bansCard = new SectionCard(text["banList"]);
        var adminsCard = new SectionCard(text["adminSaved"]);
        bansCard.style.marginBottom = adminsCard.style.marginBottom = 0;
        bansCard.FillBody();
        adminsCard.FillBody();
        workspace.ListPane.Add(bansCard);
        workspace.DetailPane.Add(adminsCard);
        banRows = MakeScrollView();
        adminRows = MakeScrollView();
        bansCard.AddContent(banRows);
        adminsCard.AddContent(adminRows);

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
        banRows.Clear();
        adminRows.Clear();
        string query = search.value?.Trim() ?? string.Empty;
        int visibleBans = 0;
        foreach (var ban in bans.ReadBans().OrderBy(entry => entry.Permanent).ThenBy(entry => entry.Name).ToArray())
            if (AddEntry(banRows, ban.Name, ban.Account, text[ban.Permanent ? "banPermanent" : "banRoom"],
                    text["banRemove"], text["banConfirmRemove"], bans.CanUnban(ban.Permanent),
                    () => bans.Unban(ban.Account, ban.Permanent), ban.Permanent, query))
                visibleBans++;
        if (visibleBans == 0)
            banRows.Add(MakeLabel(text["banEmpty"], BodyText, Muted));

        int visibleAdmins = 0;
        if (admins.CanEditSaved)
            foreach (var entry in admins.Saved.OrderBy(entry => entry.Value).ToArray())
                if (AddEntry(adminRows, entry.Value, entry.Key, text["adminRole"], text["adminRevoke"],
                        text["adminConfirmRevoke"], true, () => admins.Revoke(entry.Key), false, query))
                    visibleAdmins++;
        if (visibleAdmins == 0)
            adminRows.Add(MakeLabel(text["adminEmpty"], BodyText, Muted));

        revision = bans.Revision;
        adminRevision = admins.Revision;
        canManage = bans.CanUnban(true);
    }

    private bool AddEntry(VisualElement parent, string player, string account, string scope, string caption,
        string confirm, bool enabled, Func<string> action, bool permanent, string query)
    {
        string name = string.IsNullOrWhiteSpace(player) ? text["unnamed"] : player;
        if (!name.Contains(query, StringComparison.CurrentCultureIgnoreCase)
            && !account.Contains(query, StringComparison.OrdinalIgnoreCase))
            return false;

        var row = MakeActionRow();
        row.style.flexWrap = Wrap.NoWrap;
        row.style.minHeight = 48;
        row.style.flexShrink = 0;
        row.style.paddingTop = row.style.paddingBottom = 5;
        row.style.borderBottomWidth = 1;
        row.style.borderBottomColor = Divider;
        var identity = new VisualElement();
        identity.style.flexGrow = 1;
        identity.style.minWidth = 0;
        var title = MakeLabel(name, BodyText, Ink);
        Truncate(title);
        title.tooltip = name;
        identity.Add(title);
        var detail = MakeLabel(scope + " · " + account, SmallText, Muted);
        Truncate(detail);
        detail.tooltip = detail.text;
        identity.Add(detail);
        row.Add(identity);
        var remove = MakeButton(caption, null, Surface, Accent);
        remove.style.flexShrink = 0;
        row.Add(remove);
        parent.Add(row);
        SetControlEnabled(remove, enabled);
        remove.clicked += () => ConfirmationOverlay.Show(remove, confirm, () =>
        {
            string result = RoomAdmins.Instance is { } admin && admin.CanRequest
                ? admin.SendUnban(account, permanent) : action();
            notify(text[result], result is "banRemoved" or "banOtherScopeRemains" or "adminRequestSent");
            Render();
        }, name, caution: true);
        return true;
    }
}
