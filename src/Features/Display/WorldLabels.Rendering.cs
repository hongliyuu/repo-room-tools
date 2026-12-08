using System.Collections.Generic;
using System.Linq;
using RoomTools.Features.Players;
using RoomTools.Game;
using RoomTools.Localization;
using UnityEngine;
using UnityEngine.UIElements;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.Features.Display;

internal sealed partial class WorldLabels
{
    private void UpdateLabels()
    {
        // Paint nearby and higher-priority labels last when their screen positions overlap.
        int used = 0;
        for (int index = Mathf.Min(LabelLimit, visibleTargets.Count) - 1; index >= 0; index--)
        {
            var (target, position, distance, always, scan) = visibleTargets[index];
            string info = FormatInfo(target, distance, always, scan);
            var (container, title, summary) = LabelAt(used);
            bool hasInfo = info.Length > 0;
            float width = Mathf.Clamp(Mathf.Max(TextWidth(title, target.Name), hasInfo ? TextWidth(summary, info) : 0)
                + 8, 32, LabelWidth);
            float height = hasInfo ? LineHeight * 2 : LineHeight;
            if (title.text != target.Name)
                title.text = target.Name;
            if (summary.text != info)
                summary.text = info;
            var mode = scan ? settings.Scan : settings.Always;
            // 死亡/倒地队友固定使用危险色，避免与存活队友的自定义颜色混淆。
            var tint = target.Kind == LabelSettings.Kind.Teammate
                && (target.Life is PlayerLife.Dead or PlayerLife.Dying)
                ? Danger
                : mode.Categories[(int)target.Kind].Tint;
            title.style.color = summary.style.color = tint;
            summary.style.display = hasInfo ? DisplayStyle.Flex : DisplayStyle.None;
            container.style.width = width;
            container.style.left = position.x - width * 0.5f;
            container.style.top = position.y - height;
            container.style.display = DisplayStyle.Flex;
            used++;
        }
        for (int index = used; index < labels.Count; index++)
            labels[index].Container.style.display = DisplayStyle.None;

        static float TextWidth(Label label, string caption) =>
            label.MeasureTextSize(caption, LabelWidth, MeasureMode.AtMost, 0, MeasureMode.Undefined).x;
    }

    private (VisualElement Container, Label Name, Label Info) LabelAt(int index)
    {
        if (index < labels.Count)
            return labels[index];
        var container = new VisualElement { pickingMode = PickingMode.Ignore };
        container.style.position = Position.Absolute;
        Add(container);
        var label = (container, AddLine(BodyText), AddLine(SmallText));
        labels.Add(label);
        return label;

        Label AddLine(int fontSize)
        {
            var line = MakeLabel(string.Empty, fontSize, Color.white);
            line.style.height = LineHeight;
            line.style.marginLeft = line.style.marginRight = line.style.marginTop = line.style.marginBottom = 0;
            line.style.unityTextAlign = TextAnchor.MiddleCenter;
            line.style.textShadow = new TextShadow { offset = new Vector2(1, 1), blurRadius = 2, color = Color.black };
            Truncate(line);
            container.Add(line);
            return line;
        }
    }

    private string FormatInfo(Target target, float distance, bool always, bool scanning)
    {
        details.Clear();
        var continuous = settings.Always.Categories[(int)target.Kind];
        var scan = settings.Scan.Categories[(int)target.Kind];
        bool Shows(LabelSettings.Detail field) => always && continuous.Shows(field) || scanning && scan.Shows(field);

        if (Shows(LabelSettings.Detail.Status) && target.Status is { } status)
            details.Add(status);
        if (Shows(LabelSettings.Detail.Health))
        {
            if (target.Source is PlayerAvatar avatar && PlayerRoster.TryReadHealth(avatar) is { } hp)
                details.Add(text.Format("labelsHealthValue", hp.Current, hp.Max));
            else if (target.Health is { } enemyHealth && enemyHealthSync.Read(enemyHealth) is { } enemyHp)
                details.Add(text.Format("labelsHealthValue", enemyHp.Current, enemyHp.Max));
        }
        if (Shows(LabelSettings.Detail.Value))
        {
            if (target.StoredValue is { } stored)
                details.Add("$" + SemiFunc.DollarGetString(stored));
            else if (target.Source is PhysGrabObject obj && SceneItems.ReadValue(obj) is { } value)
                details.Add("$" + SemiFunc.DollarGetString(value));
        }
        if (Shows(LabelSettings.Detail.Battery) && target.Source is PhysGrabObject item
            && item.TryGetComponent<ItemBattery>(out var battery))
            details.Add(text.Format("labelsBatteryValue", Mathf.RoundToInt(battery.batteryLife)));
        if (Shows(LabelSettings.Detail.Distance))
            details.Add(text.Format("sceneItemDistance", Mathf.RoundToInt(distance)));
        return string.Join(" · ", details);
    }
}
