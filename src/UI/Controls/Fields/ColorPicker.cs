using System;
using RoomTools.Localization;
using UnityEngine;
using UnityEngine.UIElements;
using static RoomTools.UI.Controls.Buttons;
using static RoomTools.UI.Controls.Fields.TextFields;
using static RoomTools.UI.Controls.ListControls;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.UI.Controls.Fields;

internal sealed class ColorPicker : VisualElement
{
    private static readonly Color32[] Presets =
    {
        new(255, 77, 77, 255), new(255, 150, 92, 255), new(255, 209, 107, 255), new(143, 233, 173, 255),
        new(121, 228, 230, 255), new(144, 201, 255, 255), new(213, 174, 255, 255),
        new(255, 157, 210, 255), new(255, 255, 255, 255)
    };

    private readonly VisualElement overlay;
    private readonly VisualElement swatch;
    private readonly VisualElement field;
    private readonly VisualElement colorMarker;
    private readonly VisualElement hueMarker;
    private readonly TextField hex;
    private readonly Action<Color>? changed;
    private Color selectedColor;
    private float hue;
    private float saturation;
    private float brightness;

    // 用宿主浮层承载调色板，选色时把当前值交给调用方。
    internal ColorPicker(UiText text, VisualElement host, string caption, Color initialColor,
        Color defaultColor, Action<Color>? changed = null)
    {
        this.changed = changed;
        selectedColor = initialColor;
        var row = MakeActionRow();
        Add(row);
        var label = MakeLabel(caption, 12, Ink);
        label.style.marginRight = 10;
        row.Add(label);
        var trigger = new Button { tooltip = text["labelsOpenPalette"] };
        trigger.style.height = 28;
        trigger.style.width = 48;
        trigger.style.flexDirection = FlexDirection.Row;
        trigger.style.alignItems = Align.Center;
        trigger.style.justifyContent = Justify.SpaceBetween;
        trigger.style.marginLeft = 0;
        trigger.style.paddingLeft = trigger.style.paddingRight = 8;
        trigger.style.backgroundColor = WindowBackground;
        Round(trigger, 6);
        Outline(trigger);
        row.Add(trigger);
        swatch = new VisualElement { pickingMode = PickingMode.Ignore };
        swatch.style.width = swatch.style.height = 14;
        Round(swatch, 3);
        Outline(swatch);
        trigger.Add(swatch);
        trigger.Add(MakeLabel("▾", 12, Muted));

        overlay = new VisualElement();
        overlay.StretchToParentSize();
        overlay.style.display = DisplayStyle.None;
        host.Add(overlay);

        var palette = MakeScrollView();
        palette.style.position = Position.Absolute;
        palette.style.flexGrow = 0;
        palette.style.overflow = Overflow.Hidden;
        palette.style.backgroundColor = Surface;
        palette.contentContainer.style.paddingTop = 5;
        palette.contentContainer.style.paddingBottom = 10;
        palette.contentContainer.style.paddingLeft = palette.contentContainer.style.paddingRight = 10;
        Round(palette, 8);
        Outline(palette);
        overlay.Add(palette);

        var header = MakeActionRow();
        header.style.justifyContent = Justify.SpaceBetween;
        header.style.marginBottom = 6;
        header.Add(MakeLabel(caption, 12, Ink));
        var close = MakeButton("×", Close);
        close.tooltip = text["close"];
        close.style.width = close.style.height = close.style.minWidth = 24;
        close.style.paddingLeft = close.style.paddingRight = 0;
        header.Add(close);
        palette.Add(header);

        trigger.clicked += () =>
        {
            palette.style.visibility = Visibility.Hidden;
            overlay.style.display = DisplayStyle.Flex;
            overlay.schedule.Execute(ArrangePalette);
        };
        overlay.RegisterCallback<ClickEvent>(evt =>
        {
            if (evt.target == overlay)
                Close();
        });
        overlay.RegisterCallback<GeometryChangedEvent>(_ => ArrangePalette());
        trigger.RegisterCallback<GeometryChangedEvent>(_ => ArrangePalette());
        RegisterCallback<DetachFromPanelEvent>(_ => Close());

        field = new VisualElement { tooltip = text["colorPickerSaturation"] };
        field.style.height = 98;
        Round(field, 5);
        field.style.overflow = Overflow.Hidden;
        field.generateVisualContent += context =>
        {
            Rect rect = field.contentRect;
            DrawGradient(context, rect, Color.white, new Color(1, 1, 1, 0), Color.white, new Color(1, 1, 1, 0));
            DrawGradient(context, rect, Color.clear, Color.clear, Color.black, Color.black);
        };
        colorMarker = MakeMarker(11, 11);
        field.Add(colorMarker);
        BindDrag(field, position =>
        {
            saturation = position.x;
            brightness = 1 - position.y;
            Refresh();
        }, CommitColor, RestoreColor);
        palette.Add(field);

        var spectrum = new VisualElement { tooltip = text["colorPickerHue"] };
        spectrum.style.height = 13;
        spectrum.style.marginTop = spectrum.style.marginBottom = 8;
        spectrum.style.overflow = Overflow.Hidden;
        Round(spectrum, 5);
        spectrum.generateVisualContent += context =>
        {
            Rect rect = spectrum.contentRect;
            float width = rect.width / 6;
            for (int band = 0; band < 6; band++)
            {
                Color left = Color.HSVToRGB(band / 6f, 1, 1);
                Color right = Color.HSVToRGB((band + 1) % 6 / 6f, 1, 1);
                DrawGradient(context, new Rect(rect.x + band * width, rect.y, width, rect.height), left, right, left, right);
            }
        };
        hueMarker = MakeMarker(8, 13);
        hueMarker.style.top = Length.Percent(50);
        spectrum.Add(hueMarker);
        BindDrag(spectrum, position =>
        {
            hue = position.x;
            Refresh();
        }, CommitColor, RestoreColor);
        palette.Add(spectrum);

        var actions = MakeActionRow();
        actions.style.flexDirection = FlexDirection.Column;
        actions.style.alignItems = Align.Stretch;
        palette.Add(actions);
        var presets = MakeActionRow();
        actions.Add(presets);
        foreach (var preset in Presets)
        {
            var chip = new Button(() => SelectColor(preset)) { tooltip = "#" + ColorUtility.ToHtmlStringRGB(preset) };
            chip.style.width = chip.style.height = 20;
            chip.style.marginLeft = chip.style.marginTop = chip.style.marginBottom = 0;
            chip.style.marginRight = 5;
            chip.style.paddingLeft = chip.style.paddingRight = 0;
            chip.style.backgroundColor = (Color)preset;
            Round(chip, 4);
            Outline(chip);
            presets.Add(chip);
        }

        var fields = MakeActionRow();
        fields.style.marginTop = 8;
        actions.Add(fields);
        hex = MakeTextField(82, TextAnchor.MiddleCenter);
        hex.isDelayed = true;
        hex.tooltip = text["labelsColorHint"];
        hex.RegisterValueChangedCallback(change =>
        {
            string value = "#" + change.newValue.Trim().TrimStart('#');
            if (value.Length == 7 && ColorUtility.TryParseHtmlString(value, out var color))
                SelectColor(color);
            else
                Refresh();
        });
        fields.Add(hex);
        var reset = new Button(() => SelectColor(defaultColor))
        {
            text = text["labelsColorReset"],
            tooltip = text["labelsColorResetHint"]
        };
        reset.style.height = 32;
        reset.style.marginLeft = 6;
        reset.style.marginTop = reset.style.marginBottom = 0;
        reset.style.paddingLeft = reset.style.paddingRight = 10;
        reset.style.paddingTop = reset.style.paddingBottom = 0;
        reset.style.minWidth = 50;
        reset.style.backgroundColor = Surface;
        reset.style.fontSize = BodyText;
        reset.style.unityTextAlign = TextAnchor.MiddleCenter;
        reset.style.unityFontStyleAndWeight = FontStyle.Normal;
        Round(reset, 6);
        Outline(reset);
        fields.Add(reset);
        RestoreColor();

        // 用页面坐标定位，优先放在触发按钮下方，空间不足时向上展开。
        void ArrangePalette()
        {
            const float edge = 6;
            const float preferredWidth = 292;
            const float preferredHeight = 240;
            Rect bounds = overlay.layout;
            if (overlay.style.display.value == DisplayStyle.None
                || !(bounds.width > edge * 2 && bounds.height > edge * 2))
                return;

            float width = Mathf.Min(preferredWidth, bounds.width - edge * 2);
            float height = Mathf.Min(preferredHeight, bounds.height - edge * 2);
            var top = overlay.WorldToLocal(trigger.worldBound.min);
            var bottom = overlay.WorldToLocal(trigger.worldBound.max);
            float below = bottom.y + edge;
            float above = top.y - edge - height;
            float y = below + height <= bounds.height - edge || above < edge ? below : above;
            palette.style.width = width;
            palette.style.height = height;
            palette.style.left = Mathf.Clamp(top.x, edge, bounds.width - edge - width);
            palette.style.top = Mathf.Clamp(y, edge, bounds.height - edge - height);
            palette.style.visibility = Visibility.Visible;
        }
    }

    internal void Close()
    {
        if (overlay.style.display.value == DisplayStyle.None)
            return;
        overlay.style.display = DisplayStyle.None;
        RestoreColor();
    }

    private void SelectColor(Color color)
    {
        Color.RGBToHSV(color, out hue, out saturation, out brightness);
        CommitColor();
    }

    private void CommitColor()
    {
        selectedColor = Refresh();
        changed?.Invoke(selectedColor);
    }

    private void RestoreColor()
    {
        Color.RGBToHSV(selectedColor, out hue, out saturation, out brightness);
        Refresh();
    }

    private Color Refresh()
    {
        Color color = Color.HSVToRGB(hue, saturation, brightness);
        hex.SetValueWithoutNotify("#" + ColorUtility.ToHtmlStringRGB(color));
        swatch.style.backgroundColor = color;
        field.style.backgroundColor = Color.HSVToRGB(hue, 1, 1);
        colorMarker.style.left = Length.Percent(saturation * 100);
        colorMarker.style.top = Length.Percent((1 - brightness) * 100);
        hueMarker.style.left = Length.Percent(hue * 100);
        return color;
    }

    private static VisualElement MakeMarker(int width, int height)
    {
        var marker = new VisualElement { pickingMode = PickingMode.Ignore };
        marker.style.position = Position.Absolute;
        marker.style.width = width;
        marker.style.height = height;
        marker.style.translate = new Translate(-width / 2f, -height / 2f);
        Round(marker, width / 2);
        Outline(marker);
        marker.style.borderTopColor = marker.style.borderBottomColor =
            marker.style.borderLeftColor = marker.style.borderRightColor = Surface;
        marker.style.backgroundColor = new Color(0, 0, 0, 0.25f);
        return marker;
    }

    // 拖动只更新面板预览，松手时保存，取消捕获时恢复最近一次选择。
    private static void BindDrag(VisualElement surface, Action<Vector2> preview, Action commit, Action restore)
    {
        surface.RegisterCallback<PointerDownEvent>(evt =>
        {
            if (evt.button != 0)
                return;
            var focus = surface.focusController?.focusedElement;
            focus?.Blur();
            surface.CapturePointer(evt.pointerId);
            Update(evt.position);
            evt.StopPropagation();
        });
        surface.RegisterCallback<PointerMoveEvent>(evt =>
        {
            if (surface.HasPointerCapture(evt.pointerId))
                Update(evt.position);
        });
        surface.RegisterCallback<PointerUpEvent>(evt =>
        {
            if (surface.HasPointerCapture(evt.pointerId))
            {
                Update(evt.position);
                commit();
                surface.ReleasePointer(evt.pointerId);
            }
        });
        surface.RegisterCallback<PointerCancelEvent>(evt =>
        {
            if (surface.HasPointerCapture(evt.pointerId))
                surface.ReleasePointer(evt.pointerId);
        });
        surface.RegisterCallback<PointerCaptureOutEvent>(_ => restore());

        void Update(Vector2 position)
        {
            var rect = surface.contentRect;
            if (rect.width <= 0 || rect.height <= 0)
                return;
            var point = surface.WorldToLocal(position) - rect.position;
            preview(new Vector2(Mathf.Clamp01(point.x / rect.width), Mathf.Clamp01(point.y / rect.height)));
        }
    }

    private static void DrawGradient(MeshGenerationContext context, Rect rect, Color32 upperLeft, Color32 upperRight,
        Color32 lowerLeft, Color32 lowerRight)
    {
        if (rect.width <= 0 || rect.height <= 0)
            return;
        var mesh = context.Allocate(4, 6);
        mesh.SetNextVertex(new Vertex { position = new Vector3(rect.xMin, rect.yMin, Vertex.nearZ), tint = upperLeft });
        mesh.SetNextVertex(new Vertex { position = new Vector3(rect.xMax, rect.yMin, Vertex.nearZ), tint = upperRight });
        mesh.SetNextVertex(new Vertex { position = new Vector3(rect.xMax, rect.yMax, Vertex.nearZ), tint = lowerRight });
        mesh.SetNextVertex(new Vertex { position = new Vector3(rect.xMin, rect.yMax, Vertex.nearZ), tint = lowerLeft });
        mesh.SetNextIndex(0);
        mesh.SetNextIndex(1);
        mesh.SetNextIndex(2);
        mesh.SetNextIndex(2);
        mesh.SetNextIndex(3);
        mesh.SetNextIndex(0);
    }
}
