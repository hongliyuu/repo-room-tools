using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using RoomTools.Game;
using RoomTools.Localization;
using RoomTools.UI.Controls;
using UnityEngine;
using UnityEngine.UIElements;
using static RoomTools.UI.Controls.Fields.TextFields;
using static RoomTools.UI.Controls.Fields.ToggleFields;
using static RoomTools.UI.Controls.ListControls;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.Features.Rooms;

internal sealed class ActivityPage : VisualElement
{
    private readonly UiText text;
    private readonly RoomActivity activity;
    private readonly TextField search;
    private readonly ScrollView rows;
    private int revision = -1;

    internal ActivityPage(UiText text, RoomActivity activity, ConfigEntry<bool> loadingPerformanceLog,
        ConfigEntry<bool> loadingPanelLog, ConfigEntry<bool> lateJoinLog, ConfigEntry<bool> minimapLog)
    {
        this.text = text;
        this.activity = activity;
        style.flexGrow = 1;
        style.minHeight = 0;
        var card = new SectionCard();
        card.style.flexGrow = 1;
        card.style.minHeight = 0;
        Add(card);
        var diagnostics = MakeActionRow();
        diagnostics.style.marginBottom = 8;
        diagnostics.style.flexWrap = Wrap.Wrap;
        card.AddContent(diagnostics);
        AddCompactSwitch(diagnostics, text["loadPerformanceLog"], loadingPerformanceLog.Value,
            enabled => loadingPerformanceLog.Value = enabled).tooltip = text["loadPerformanceLogHint"];
        AddCompactSwitch(diagnostics, text["loadPanelLog"], loadingPanelLog.Value,
            enabled => loadingPanelLog.Value = enabled).tooltip = text["loadPanelLogHint"];
        AddCompactSwitch(diagnostics, text["lateJoinLog"], lateJoinLog.Value,
            enabled => lateJoinLog.Value = enabled).tooltip = text["lateJoinLogHint"];
        AddCompactSwitch(diagnostics, text["minimapLog"], minimapLog.Value,
            enabled => minimapLog.Value = enabled).tooltip = text["minimapLogHint"];
        search = MakeTextField(250, TextAnchor.MiddleLeft);
        search.style.maxWidth = Length.Percent(100);
        search.textEdition.placeholder = text["activitySearch"];
        search.style.marginBottom = 8;
        card.AddContent(search);
        rows = MakeScrollView();
        card.AddContent(rows);
        search.RegisterValueChangedCallback(_ =>
        {
            Render();
            rows.scrollOffset = Vector2.zero;
        });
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
            var (map, area, point, targetName) = entry.Target;
            string target = map ? text.MapName(map) : area == null ? "" : text[area];
            if (!string.IsNullOrEmpty(targetName))
                target = target.Length > 0 ? $"{targetName} · {target}" : targetName;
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
            StyleListRow(row);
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
            if (entry.Changes is { } changes)
            {
                var lines = new List<string>(changes.Length + 1);
                if (result.Length > 0)
                    lines.Add(result);
                foreach (var (subject, field, beforeMin, beforeMax, afterMin, afterMax) in changes)
                {
                    string label = subject.Length == 0 ? text[field] : $"{text[subject]} · {text[field]}";
                    string before = FormatValue(field, beforeMin, beforeMax);
                    string after = FormatValue(field, afterMin, afterMax);
                    lines.Add($"{label}  {before} → {after}");
                }
                result = string.Join("\n", lines);
            }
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

    private string FormatValue(string field, int min, int max)
    {
        if (field == "upgradeShareItem")
            return text[min != 0 ? "activityEnabled" : "activityDisabled"];
        if (field == "upgradeLimit" && min == 0)
            return text["upgradeUnlimited"];
        return min == max ? $"{min}" : $"{min}–{max}";
    }
}
