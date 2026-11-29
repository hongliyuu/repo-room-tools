using System;
using UnityEngine;
using UnityEngine.TextCore.Text;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;
using static RoomTools.UI.UiStyle;

namespace RoomTools.UI;

internal sealed class RoomToolsWindow : IDisposable
{
    private readonly GameObject documentObject;
    private readonly PanelSettings panelSettings;
    private readonly FontAsset? font;
    private readonly VisualElement root;
    private readonly VisualElement panel;
    private readonly Button close;
    private Vector2 position;
    private Vector2 size = new(600, 440);
    private bool positioned;
    private int mouseSampleFrame = -1;
    private int buttonsPressedInWindow;
    private bool blocksMouseThisFrame;

    public RoomToolsWindow(Transform parent, string closeCaption, string playersCaption,
        string settingsCaption, VisualElement players, VisualElement settings)
    {
        panelSettings = ScriptableObject.CreateInstance<PanelSettings>();
        panelSettings.name = "RoomTools";
        panelSettings.sortingOrder = 1000;
        panelSettings.scaleMode = PanelScaleMode.ScaleWithScreenSize;
        panelSettings.referenceResolution = new Vector2Int(1600, 900);
        panelSettings.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
        panelSettings.match = 1f;
        font = FontAsset.CreateFontAsset("Microsoft YaHei UI", "Regular", 36);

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
        root.style.fontSize = 16;

        panel = new VisualElement();
        panel.style.position = Position.Absolute;
        panel.style.backgroundColor = WindowBackground;
        panel.style.overflow = Overflow.Hidden;
        Round(panel, 12);
        Outline(panel);
        root.Add(panel);

        var header = new VisualElement();
        header.style.flexDirection = FlexDirection.Row;
        header.style.alignItems = Align.Center;
        header.style.justifyContent = Justify.SpaceBetween;
        header.style.height = 52;
        header.style.flexShrink = 0;
        header.style.paddingLeft = 22;
        header.style.paddingRight = 16;
        header.style.backgroundColor = Surface;
        panel.Add(header);

        var brand = MakeLabel("RoomTools", 18, Ink);
        header.Add(brand);
        close = MakeButton(closeCaption, Close, Surface, Muted);
        close.name = "close-window";
        Outline(close);
        header.Add(close);
        EnableDrag(header, resize: false);

        var navigation = new VisualElement();
        navigation.style.flexDirection = FlexDirection.Row;
        navigation.style.alignItems = Align.Center;
        navigation.style.height = 44;
        navigation.style.flexShrink = 0;
        navigation.style.paddingLeft = 22;
        navigation.style.backgroundColor = Surface;
        navigation.style.borderBottomWidth = 1;
        navigation.style.borderBottomColor = Divider;
        panel.Add(navigation);

        var body = new VisualElement();
        var playersTab = MakeButton(playersCaption, null, AccentBackground, Accent);
        var settingsTab = MakeButton(settingsCaption, null, Surface, Muted);
        playersTab.name = "players-tab";
        settingsTab.name = "settings-tab";
        playersTab.style.marginRight = 6;
        navigation.Add(playersTab);
        navigation.Add(settingsTab);
        playersTab.clicked += () => ShowPage(players);
        settingsTab.clicked += () => ShowPage(settings);

        body.style.flexGrow = 1;
        body.style.paddingLeft = 22;
        body.style.paddingRight = 22;
        body.style.paddingTop = 16;
        body.style.paddingBottom = 22;
        panel.Add(body);
        body.Add(players);

        var resizeGrip = MakeLabel("◢", 16, Muted);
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

        root.RegisterCallback<GeometryChangedEvent>(_ => Arrange());
        panel.style.display = DisplayStyle.None;

        void ShowPage(VisualElement page)
        {
            if (page.parent == body)
                return;

            bool showingSettings = page == settings;
            playersTab.style.backgroundColor = showingSettings ? Surface : AccentBackground;
            playersTab.style.color = showingSettings ? Muted : Accent;
            settingsTab.style.backgroundColor = showingSettings ? AccentBackground : Surface;
            settingsTab.style.color = showingSettings ? Accent : Muted;
            body.Clear();
            body.Add(page);
        }
    }

    public bool IsOpen { get; private set; }
    public event Action? Closed;

#if ROOMTOOLS_MOUSE_DIAGNOSTICS
    internal VisualElement DiagnosticRoot => root;
#endif

    public void Open()
    {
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
        close.Blur();
        panel.style.display = DisplayStyle.None;
        Closed?.Invoke();
    }

    internal bool BlocksMouseInput()
    {
        if (!IsOpen && buttonsPressedInWindow == 0 && !blocksMouseThisFrame)
            return false;

        int frame = Time.frameCount;
        if (mouseSampleFrame == frame)
            return blocksMouseThisFrame;

        mouseSampleFrame = frame;
        bool pointerInside = false;
        if (IsOpen && panel.panel is { } runtimePanel)
        {
            Vector2 mouse = Input.mousePosition;
            Vector2 pointer = RuntimePanelUtils.ScreenToPanel(runtimePanel, new Vector2(mouse.x, Screen.height - mouse.y));
            pointerInside = panel.worldBound.Contains(pointer);
        }

        // Game code may read input before UI Toolkit dispatches the corresponding pointer event.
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

        size.x = Mathf.Clamp(size.x, Mathf.Min(340, availableWidth), availableWidth);
        size.y = Mathf.Clamp(size.y, Mathf.Min(230, availableHeight), availableHeight);
        if (!positioned)
        {
            position = new Vector2((availableWidth - size.x) / 2, (availableHeight - size.y) / 2);
            positioned = true;
        }
        position.x = Mathf.Clamp(position.x, 0, availableWidth - size.x);
        position.y = Mathf.Clamp(position.y, 0, availableHeight - size.y);
        panel.style.left = position.x;
        panel.style.top = position.y;
        panel.style.width = size.x;
        panel.style.height = size.y;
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
            startValue = resize ? size : position;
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
                size.x = Mathf.Min(updated.x, root.layout.width - position.x);
                size.y = Mathf.Min(updated.y, root.layout.height - position.y);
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

    public void Dispose()
    {
        documentObject.SetActive(false);
        Object.Destroy(documentObject);
        Object.Destroy(panelSettings);
        if (font)
            Object.Destroy(font);
    }
}
