using System;
using System.Collections.Generic;
using System.Linq;
using RoomTools.Features.Rooms;
using RoomTools.Localization;
using RoomTools.UI.Controls;
using UnityEngine;
using UnityEngine.TextCore.Text;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;
using static RoomTools.UI.Controls.Buttons;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.UI.Menu;

internal sealed class RoomToolsWindow : IDisposable
{
    internal const float BaseInterfaceScale = 0.81f;
    private readonly GameObject documentObject;
    private readonly PanelSettings panelSettings;
    private readonly ThemeStyleSheet theme;
    private const string FontAssetName = "hongliyuu.roomtools.UIFont";
    private static readonly Dictionary<string, FontAsset> SharedFonts = new(StringComparer.OrdinalIgnoreCase);
    private readonly VisualElement root;
    private readonly VisualElement panel;
    private readonly LoadingPanel loading;
    private readonly Button close;
    private readonly SidebarNavigation navigation;
    private readonly VisualElement body;
    private readonly VisualElement[] routes;
    private readonly Label roomStatus;
    private readonly Label notification;
    private readonly ConfirmationOverlay confirmation;
    private IVisualElementScheduledItem? hideNotification;
    private Vector2 position;
    private Vector2 size = new(1080, 660);
    private Vector2 visibleSize;
    private bool positioned;
    private int mouseSampleFrame = -1;
    private int buttonsPressedInWindow;
    private bool blocksMouseThisFrame;

    public RoomToolsWindow(Transform parent, UiText text, LoadingPanel loading, VisualElement roomStatusOverlay,
        VisualElement worldLabels, (Vector2 Position, Vector2 Size, int Page)? layout, int scalePercent,
        params (string Caption, string Icon, VisualElement Page)[] pages)
    {
        this.loading = loading;
        if (layout is { } previous)
        {
            position = previous.Position;
            size = previous.Size;
            positioned = true;
        }

        panelSettings = ScriptableObject.CreateInstance<PanelSettings>();
        panelSettings.name = "RoomTools";
        // Runtime dropdowns locate their popup host through the attached theme.
        theme = ScriptableObject.CreateInstance<ThemeStyleSheet>();
        panelSettings.themeStyleSheet = theme;
        panelSettings.sortingOrder = 1000;
        panelSettings.scaleMode = PanelScaleMode.ScaleWithScreenSize;
        panelSettings.scale = BaseInterfaceScale * scalePercent / 100f;
        panelSettings.referenceResolution = new Vector2Int(1600, 900);
        panelSettings.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
        panelSettings.match = 1f;
        var font = GetSharedFont(text.Language);

        documentObject = new GameObject("RoomTools UI");
        documentObject.SetActive(false);
        documentObject.transform.SetParent(parent, false);
        var document = documentObject.AddComponent<UIDocument>();
        document.panelSettings = panelSettings;
        documentObject.SetActive(true);

        root = document.rootVisualElement;
        root.pickingMode = PickingMode.Ignore;
        root.StretchToParentSize();
        if (font != null)
            root.style.unityFontDefinition = FontDefinition.FromSDFFont(font);
        root.style.color = Ink;
        root.style.fontSize = BodyText;
        root.Add(worldLabels);
        root.Add(roomStatusOverlay);

        panel = new VisualElement();
        panel.style.position = Position.Absolute;
        panel.style.backgroundColor = WindowBackground;
        panel.style.overflow = Overflow.Hidden;
        Round(panel, 12);
        Outline(panel);
        root.Add(panel);
        root.Add(loading);

        var header = new VisualElement();
        header.style.flexDirection = FlexDirection.Row;
        header.style.alignItems = Align.Center;
        header.style.justifyContent = Justify.SpaceBetween;
        header.style.height = 50;
        header.style.flexShrink = 0;
        header.style.paddingLeft = 16;
        header.style.paddingRight = 12;
        header.style.backgroundColor = Surface;
        header.style.borderBottomWidth = 1;
        header.style.borderBottomColor = Divider;
        panel.Add(header);

        var brand = MakeLabel("RoomTools", 16, Ink);
        header.Add(brand);
        close = MakeButton(text["close"], Close, Surface, Muted);
        close.name = "close-window";
        header.Add(close);
        EnableDrag(header, resize: false);

        var workspace = new VisualElement();
        workspace.style.flexGrow = 1;
        workspace.style.flexDirection = FlexDirection.Row;
        workspace.style.minHeight = 0;
        workspace.style.alignItems = Align.Stretch;
        panel.Add(workspace);

        navigation = new SidebarNavigation(Array.ConvertAll(pages, page => (page.Caption, page.Icon)), ShowPage);
        workspace.Add(navigation);

        body = new VisualElement();
        routes = Array.ConvertAll(pages, page => page.Page);

        body.style.flexGrow = 1;
        body.style.flexBasis = 0;
        body.style.alignItems = Align.Stretch;
        body.style.minHeight = 0;
        body.style.minWidth = 0;
        body.style.paddingLeft = body.style.paddingRight = 16;
        body.style.paddingTop = 14;
        body.style.paddingBottom = 12;
        workspace.Add(body);
        ShowPage(layout?.Page ?? 0);

        roomStatus = MakeLabel(string.Empty, SmallText, Muted);
        Truncate(roomStatus);
        roomStatus.style.height = 30;
        roomStatus.style.paddingLeft = 16;
        roomStatus.style.paddingRight = 28;
        roomStatus.style.unityTextAlign = TextAnchor.MiddleLeft;
        roomStatus.style.flexShrink = 0;
        roomStatus.style.backgroundColor = Surface;
        roomStatus.style.borderTopWidth = 1;
        roomStatus.style.borderTopColor = Divider;
        panel.Add(roomStatus);

        var resizeGrip = MakeLabel("◢", SectionTitle, Muted);
        resizeGrip.name = "resize-window";
        resizeGrip.pickingMode = PickingMode.Position;
        resizeGrip.style.unityTextAlign = TextAnchor.LowerRight;
        resizeGrip.style.position = Position.Absolute;
        resizeGrip.style.right = 4;
        resizeGrip.style.bottom = 3;
        resizeGrip.style.width = 22;
        resizeGrip.style.height = 22;
        panel.Add(resizeGrip);
        EnableDrag(resizeGrip, resize: true);

        var notificationLayer = new VisualElement { pickingMode = PickingMode.Ignore };
        notificationLayer.style.position = Position.Absolute;
        notificationLayer.style.top = 18;
        notificationLayer.style.left = notificationLayer.style.right = 12;
        notificationLayer.style.alignItems = Align.Center;
        root.Add(notificationLayer);
        notification = MakeLabel(string.Empty, BodyText, Positive);
        notification.style.paddingLeft = notification.style.paddingRight = 16;
        notification.style.paddingTop = notification.style.paddingBottom = 9;
        notification.style.maxWidth = Length.Percent(100);
        notification.style.whiteSpace = WhiteSpace.Normal;
        notification.style.display = DisplayStyle.None;
        Round(notification, 8);
        Outline(notification);
        notificationLayer.Add(notification);
        confirmation = new ConfirmationOverlay(text["cancel"]);
        root.Add(confirmation);

        root.RegisterCallback<GeometryChangedEvent>(_ => Arrange());
        panel.style.display = DisplayStyle.None;
    }

    internal void ShowPage(int selected)
    {
        var page = routes[selected];
        if (page.parent == body)
            return;

        currentPage = selected;
        navigation.Select(selected);
        body.Clear();
        body.Add(page);
    }

    public bool IsOpen { get; private set; }
    public event Action? Closed;
    private int currentPage;
    internal (Vector2 Position, Vector2 Size, int Page)? Layout =>
        positioned ? (position, size, currentPage) : null;

    internal bool IsEditingText => root.focusController?.focusedElement is VisualElement focus
        && (focus is TextField || focus.GetFirstAncestorOfType<TextField>() != null);

    internal void SetRoomStatus(string status) => roomStatus.text = status;

    internal bool DismissConfirmation() => confirmation.Dismiss();

    internal void Notify(string message, bool success, bool duringGameplay = false)
    {
        if (!IsOpen && !duringGameplay)
            return;

        notification.text = message;
        notification.style.color = success ? Positive : Danger;
        notification.style.backgroundColor = success ? AccentBackground : DangerBackground;
        notification.style.display = DisplayStyle.Flex;
        hideNotification ??= notification.schedule.Execute(() => notification.style.display = DisplayStyle.None);
        hideNotification.ExecuteLater(2500);
    }

    internal void SetScale(int percent)
    {
        float nextScale = BaseInterfaceScale * percent / 100f;
        if (nextScale == panelSettings.scale)
            return;

        if (positioned)
        {
            Vector2 center = position + visibleSize / 2;
            position = center * (panelSettings.scale / nextScale) - size / 2;
        }
        // The root geometry callback clamps the window once the panel has rescaled.
        panelSettings.scale = nextScale;
    }

#if ROOMTOOLS_MOUSE_DIAGNOSTICS
    internal VisualElement DiagnosticRoot => root;
#endif

    public void Open()
    {
        confirmation.Dismiss();
        IsOpen = true;
        panel.style.display = DisplayStyle.Flex;
        Arrange();
        close.Focus();
    }

    public void Close()
    {
        if (!IsOpen)
            return;

        IsOpen = false;
        confirmation.Dismiss();
        root.focusController?.focusedElement?.Blur();
        root.panel?.visualTree.Q(className: GenericDropdownMenu.ussClassName)?.RemoveFromHierarchy();
        panel.style.display = DisplayStyle.None;
        hideNotification?.Pause();
        notification.style.display = DisplayStyle.None;
        Closed?.Invoke();
    }

    internal bool LoadingOwnsInput => loading.Interactive;

    // 每帧统一判断窗口、下拉框和加载看板的输入占用，拖出窗口时仍拦截对应的松手。
    internal bool BlocksMouseInput()
    {
        bool loadingInteractive = LoadingOwnsInput;
        if (!IsOpen && !loadingInteractive && buttonsPressedInWindow == 0 && !blocksMouseThisFrame)
            return false;

        int frame = Time.frameCount;
        if (mouseSampleFrame == frame)
            return blocksMouseThisFrame;

        mouseSampleFrame = frame;
        bool pointerInside = false;
        if ((IsOpen || loadingInteractive) && root.panel is { } runtimePanel)
        {
            Vector2 mouse = Input.mousePosition;
            Vector2 pointer = RuntimePanelUtils.ScreenToPanel(runtimePanel, new Vector2(mouse.x, Screen.height - mouse.y));
            pointerInside = confirmation.ContainsPointer(pointer) || (loadingInteractive && loading.worldBound.Contains(pointer));
            if (IsOpen && !pointerInside)
            {
                var dropdown = runtimePanel.visualTree.Q(className: GenericDropdownMenu.containerOuterUssClassName);
                pointerInside = panel.worldBound.Contains(pointer) || dropdown?.worldBound.Contains(pointer) == true;
            }
        }

        // 游戏可能先于 UI Toolkit 的指针事件读取鼠标，先用当前指针和已按下的按钮判断是否拦截。
        blocksMouseThisFrame = pointerInside || buttonsPressedInWindow != 0;
        if (blocksMouseThisFrame)
        {
            for (int button = 0; button < 3; button++)
            {
                int mask = 1 << button;
                if (pointerInside && Input.GetMouseButtonDown(button))
                    buttonsPressedInWindow |= mask;
                if (!Input.GetMouseButton(button))
                    buttonsPressedInWindow &= ~mask;
            }
        }

        return blocksMouseThisFrame;
    }

    private void Arrange()
    {
        float availableWidth = root.layout.width;
        float availableHeight = root.layout.height;
        if (float.IsNaN(availableWidth) || float.IsNaN(availableHeight) || availableWidth <= 0 || availableHeight <= 0)
            return;

        visibleSize.x = Mathf.Clamp(size.x, Mathf.Min(400, availableWidth), availableWidth);
        visibleSize.y = Mathf.Clamp(size.y, Mathf.Min(330, availableHeight), availableHeight);
        if (!positioned)
        {
            position = new Vector2((availableWidth - visibleSize.x) / 2, (availableHeight - visibleSize.y) / 2);
            positioned = true;
        }
        position.x = Mathf.Clamp(position.x, 0, availableWidth - visibleSize.x);
        position.y = Mathf.Clamp(position.y, 0, availableHeight - visibleSize.y);
        panel.style.left = position.x;
        panel.style.top = position.y;
        panel.style.width = visibleSize.x;
        panel.style.height = visibleSize.y;
        navigation.SetCompact(visibleSize.x < 650);
    }

    private void EnableDrag(VisualElement handle, bool resize)
    {
        Vector2 startPointer = default;
        Vector2 startValue = default;
        handle.RegisterCallback<PointerDownEvent>(evt =>
        {
            if (evt.button != 0 || evt.target == close)
                return;
            startPointer = evt.position;
            startValue = resize ? visibleSize : position;
            handle.CapturePointer(evt.pointerId);
            evt.StopPropagation();
        });
        handle.RegisterCallback<PointerMoveEvent>(evt =>
        {
            if (!handle.HasPointerCapture(evt.pointerId))
                return;
            Vector2 updated = startValue + (Vector2)evt.position - startPointer;
            if (resize)
            {
                size.x = Mathf.Clamp(updated.x, 400, Mathf.Max(400, root.layout.width - position.x));
                size.y = Mathf.Clamp(updated.y, 330, Mathf.Max(330, root.layout.height - position.y));
            }
            else
            {
                position = updated;
            }
            Arrange();
            evt.StopPropagation();
        });
        handle.RegisterCallback<PointerUpEvent>(evt => EndDrag(evt.pointerId));
        handle.RegisterCallback<PointerCancelEvent>(evt => EndDrag(evt.pointerId));

        void EndDrag(int pointerId)
        {
            if (handle.HasPointerCapture(pointerId))
                handle.ReleasePointer(pointerId);
        }
    }

    // 相同回退顺序共用图集，热重载后按该顺序找回。当前语言字体优先，其他语言字体补足下拉框的字形。
    private static FontAsset? GetSharedFont(UiLanguage language)
    {
        var families = language.FontFamilies.Concat(UiLanguage.Options.SelectMany(option => option.FontFamilies))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        string fontOrder = string.Join("|", families);
        if (SharedFonts.TryGetValue(fontOrder, out var cached) && cached)
            return cached;

        var existing = Resources.FindObjectsOfTypeAll<FontAsset>();
        var fonts = new List<FontAsset>();
        foreach (string family in families)
        {
            string name = $"{FontAssetName}.{fontOrder}.{family}";
            var font = GetOrCreate(family, "Regular", name);
            if (!font)
                continue;

            // 使用系统粗体字形，避免汉字描粗后堵住笔画。
            var bold = GetOrCreate(family, "Bold", name + ".Bold");
            font!.boldStyleWeight = font.boldStyleSpacing = 0;
            if (bold && bold!.faceInfo.styleName.Contains("Bold", StringComparison.OrdinalIgnoreCase))
            {
                font.fontWeightTable[7].regularTypeface = bold;
                font.ReadFontAssetDefinition();
            }
            fonts.Add(font);
        }
        if (fonts.Count == 0)
            return null;

        var primary = fonts[0];
        fonts.RemoveAt(0);
        primary.fallbackFontAssetTable = fonts;
        return SharedFonts[fontOrder] = primary;

        FontAsset? GetOrCreate(string family, string face, string name) =>
            Array.Find(existing, font => font.name == name) ?? CreateFont(family, face, name);
    }

    private static FontAsset? CreateFont(string family, string face, string assetName)
    {
        var font = FontAsset.CreateFontAsset(family, face, 36);
        if (font == null)
            return null;

        font.name = assetName;
        font.hideFlags = HideFlags.HideAndDontSave;
        return font;
    }

    public void Dispose()
    {
        confirmation.Dismiss();
        documentObject.SetActive(false);
        navigation.Dispose();
        Object.Destroy(documentObject);
        Object.Destroy(panelSettings);
        Object.Destroy(theme);
    }
}
