using System;
using RoomTools.Game;
using RoomTools.Localization;
using UnityEngine;
using UnityEngine.UIElements;
using static RoomTools.UI.UiStyle;

namespace RoomTools.Features.Rooms;

internal sealed class ActivityPage : VisualElement
{
    private readonly UiText text;
    private readonly RoomActivity activity;
    private readonly TextField search;
    private readonly ScrollView rows;
    private int revision = -1;

    internal ActivityPage(UiText text, RoomActivity activity)
    {
        this.text = text;
        this.activity = activity;
        style.flexGrow = 1;
        style.minHeight = 0;
        Add(MakePageTitle(text["activity"]));
        var card = MakeCard();
        card.style.flexGrow = 1;
        card.style.minHeight = 0;
        Add(card);
        search = MakeTextField(250, TextAnchor.MiddleLeft);
        search.style.maxWidth = Length.Percent(100);
        search.textEdition.placeholder = text["activitySearch"];
        card.Add(search);
        rows = MakeScrollView();
        card.Add(rows);
        search.RegisterValueChangedCallback(_ => Render());
        RegisterCallback<AttachToPanelEvent>(_ => Refresh());
    }

    internal void Refresh()
    {
        if (panel != null && revision != activity.Revision)
            Render();
    }

    private void Render()
    {
        revision = activity.Revision;
        rows.Clear();
        string query = search.value?.Trim() ?? string.Empty;
        for (int index = activity.Entries.Count - 1; index >= 0; index--)
        {
            var entry = activity.Entries[index];
            string operatorName = entry.Operator;
            var (map, area, point) = entry.Target;
            string target = map ? text.MapName(map) : area == null ? "" : text[area];
            if (point > 0)
                target = target.Length > 0 ? $"{target} · {text.Format("extractionPointNumber", point)}"
                    : text.Format("extractionPointNumber", point);
            string name = string.IsNullOrWhiteSpace(entry.Name)
                ? text[target.Length > 0 ? "activityLocalPlayer" : "unnamed"] : entry.Name;
            if (!name.Contains(query, StringComparison.CurrentCultureIgnoreCase)
                && !entry.Account.Contains(query, StringComparison.OrdinalIgnoreCase)
                && !operatorName.Contains(query, StringComparison.CurrentCultureIgnoreCase)
                && !target.Contains(query, StringComparison.CurrentCultureIgnoreCase))
                continue;
            var row = new VisualElement();
            row.style.flexShrink = 0;
            row.style.borderBottomWidth = 1;
            row.style.borderBottomColor = Divider;
            row.style.paddingTop = row.style.paddingBottom = 6;
            var title = MakeLabel($"{entry.Time:HH:mm:ss}  ·  {text[entry.Action]}  ·  {name}", BodyText, Ink);
            title.style.whiteSpace = WhiteSpace.Normal;
            title.tooltip = entry.Account;
            row.Add(title);
            string result = entry.Stage.Length > 0 ? text.Format("activityWaitDetail", text[entry.Stage], entry.Seconds)
                : string.Empty;
            if (entry.Result.Length > 0)
                result += (result.Length > 0 ? " · " : "") + text[entry.Result];
            if (target.Length > 0)
                result = target + (result.Length > 0 ? " · " + result : "");
            if (operatorName.Length > 0)
                result = text.Format("activityOperator", operatorName) + (result.Length > 0 ? " · " + result : "");
            if (result.Length > 0)
            {
                var detail = MakeLabel(result, SmallText, Muted);
                detail.style.whiteSpace = WhiteSpace.Normal;
                row.Add(detail);
            }
            rows.Add(row);
        }
        if (rows.childCount == 0)
            rows.Add(MakeLabel(text["activityEmpty"], BodyText, Muted));
    }
}
