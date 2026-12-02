using System;
using RoomTools.Localization;
using UnityEngine;
using UnityEngine.UIElements;
using static RoomTools.UI.Controls.Buttons;
using static RoomTools.UI.Controls.Fields.SliderFields;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.Features.Display;

internal sealed class LabelColorPalette : VisualElement
{
    private static readonly string[] Presets =
    {
        "#FFFFFF", "#FF4D4D", "#FF965C", "#FFD16B", "#8FE9AD", "#79E4E6", "#90C9FF", "#D5AEFF", "#FF9DD2"
    };

    private readonly SliderInt red;
    private readonly SliderInt green;
    private readonly SliderInt blue;
    private readonly Label sample;
    private LabelSettings.Category? category;
    private Action? onColorChanged;

    internal LabelColorPalette(UiText text)
    {
        style.flexShrink = 0;
        style.marginBottom = 6;
        style.paddingTop = 8;
        style.paddingBottom = 4;
        style.paddingLeft = style.paddingRight = 10;
        style.backgroundColor = SidebarBackground;
        Round(this, 6);
        Outline(this);

        var toolbar = MakeActionRow();
        toolbar.style.justifyContent = Justify.SpaceBetween;
        Add(toolbar);
        sample = MakeLabel(string.Empty, BodyText, Color.white);
        sample.style.backgroundColor = Ink;
        sample.style.minHeight = 26;
        sample.style.paddingLeft = sample.style.paddingRight = 8;
        sample.style.unityTextAlign = TextAnchor.MiddleCenter;
        Round(sample, 4);
        toolbar.Add(sample);
        toolbar.Add(MakeButton(text["close"], Close, Surface, Muted));

        var swatches = MakeActionRow();
        swatches.style.marginTop = 8;
        Add(swatches);
        foreach (string preset in Presets)
        {
            LabelSettings.Category.TryReadColor(preset, out var tint);
            var swatch = MakeButton(string.Empty, () => Apply(tint), tint, Ink);
            swatch.style.width = swatch.style.height = 24;
            swatch.style.minWidth = 24;
            swatch.style.paddingLeft = swatch.style.paddingRight = 0;
            swatch.style.marginRight = 6;
            swatch.tooltip = preset;
            swatches.Add(swatch);
        }

        var channels = MakeActionRow();
        Add(channels);
        red = AddChannel(text["labelsRed"]);
        green = AddChannel(text["labelsGreen"]);
        blue = AddChannel(text["labelsBlue"]);

        SliderInt AddChannel(string label)
        {
            var slider = MakeNumberControl(label, 0, 0, 255, _ => Apply(DraftColor()));
            slider.style.width = 124;
            slider.style.marginRight = 12;
            slider.RegisterValueChangedCallback(_ => ShowPreview(DraftColor()));
            channels.Add(slider);
            return slider;
        }
    }

    internal void Toggle(VisualElement row, LabelSettings.Category target, Action refresh)
    {
        bool close = category == target;
        Close();
        if (close)
            return;

        category = target;
        onColorChanged = refresh;
        row.parent.Insert(row.parent.IndexOf(row) + 1, this);
        Refresh(target);
    }

    internal void Refresh(LabelSettings.Category target)
    {
        if (category != target)
            return;

        Color32 tint = target.Tint;
        red.value = tint.r;
        green.value = tint.g;
        blue.value = tint.b;
        ShowPreview(tint);
    }

    private Color DraftColor() => new Color32((byte)red.value, (byte)green.value, (byte)blue.value, 255);

    private void ShowPreview(Color color)
    {
        sample.text = "#" + ColorUtility.ToHtmlStringRGB(color);
        sample.style.color = color;
    }

    private void Apply(Color color)
    {
        if (category == null)
            return;

        category.TextColor.Value = "#" + ColorUtility.ToHtmlStringRGB(color);
        onColorChanged?.Invoke();
    }

    private void Close()
    {
        category = null;
        onColorChanged = null;
        RemoveFromHierarchy();
    }
}
