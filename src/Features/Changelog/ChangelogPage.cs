using System;
using RoomTools.Localization;
using RoomTools.UI.Controls;
using UnityEngine;
using UnityEngine.UIElements;
using static RoomTools.UI.Controls.ListControls;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.Features.Changelog;

// 更新日志按版本倒序展示，进入页面即视为已读最新版本。
internal sealed class ChangelogPage : VisualElement
{
    private readonly UiText text;
    private readonly ChangelogDocument document;
    private readonly ChangelogUpdateCheck updateCheck;
    private readonly Label outdated;

    internal ChangelogPage(UiText text, ChangelogDocument document, ChangelogUpdateCheck updateCheck, Action onRead)
    {
        this.text = text;
        this.document = document;
        this.updateCheck = updateCheck;
        style.flexGrow = 1;
        style.minHeight = 0;

        outdated = MakeLabel(string.Empty, BodyText, Warning);
        outdated.style.marginBottom = 8;
        outdated.style.display = DisplayStyle.None;
        Add(outdated);

        var card = new SectionCard();
        card.style.flexGrow = 1;
        card.style.minHeight = 0;
        card.FillBody();
        Add(card);

        var rows = MakeScrollView();
        card.AddContent(rows);
        foreach (var entry in document.Entries)
            rows.Add(BuildEntry(entry));

        RegisterCallback<AttachToPanelEvent>(_ => onRead());
    }

    // 查询是异步的，页面打开后再刷新一次，拿到结果才显示新版本提示。
    internal void Refresh()
    {
        if (!updateCheck.HasUpdate)
        {
            outdated.style.display = DisplayStyle.None;
            return;
        }

        outdated.text = text.Format("changelogOutdated", updateCheck.LatestVersion);
        outdated.style.display = DisplayStyle.Flex;
    }

    private VisualElement BuildEntry(ChangelogEntry entry)
    {
        var block = new VisualElement();
        block.style.flexShrink = 0;
        block.style.marginBottom = 18;

        var header = MakeActionRow();
        header.style.flexShrink = 0;
        var version = MakeHeading(entry.version, SectionTitle);
        version.style.marginBottom = 0;
        header.Add(version);
        if (entry.date.Length > 0)
        {
            var date = MakeLabel(entry.date, SmallText, Muted);
            date.style.marginLeft = 8;
            header.Add(date);
        }
        if (entry.version == document.CurrentVersion)
            header.Add(new CapabilityBadge(text["changelogCurrent"], AccentBackground, Accent));
        block.Add(header);

        foreach (var section in entry.sections)
        {
            string caption = SectionName(section.kind);
            if (caption.Length > 0)
            {
                var title = MakeLabel(caption, SmallText, Accent);
                title.style.flexShrink = 0;
                title.style.marginTop = 6;
                title.style.marginBottom = 2;
                title.style.unityFontStyleAndWeight = FontStyle.Bold;
                block.Add(title);
            }

            foreach (var item in section.items)
            {
                var line = MakeLabel("· " + Describe(item), BodyText, Ink);
                line.style.flexShrink = 0;
                line.style.whiteSpace = WhiteSpace.Normal;
                line.style.marginBottom = 2;
                block.Add(line);
            }
        }

        return block;
    }

    private string Describe(ChangelogItem item)
    {
        if (text.Language == UiLanguage.Chinese)
            return item.zh;
        if (item.en.Length > 0)
            return item.en;
        return item.zh;
    }

    // 分组名由条目类型决定；未登记的类型只列条目，不加分组标题。
    private string SectionName(string kind)
    {
        if (kind == "added")
            return text["changelogAdded"];
        if (kind == "changed")
            return text["changelogChanged"];
        if (kind == "fixed")
            return text["changelogFixed"];
        return string.Empty;
    }
}
