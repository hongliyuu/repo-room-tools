#if ROOMTOOLS_MOUSE_DIAGNOSTICS
using System.Collections.Generic;
using System.Linq;
using BepInEx.Logging;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace RoomTools.UI.Menu;

internal sealed class MouseDiagnostics
{
    private readonly ManualLogSource logger;
    private readonly VisualElement root;
    private readonly List<RaycastResult> hits = new();

    internal MouseDiagnostics(ManualLogSource logger, VisualElement root)
    {
        this.logger = logger;
        this.root = root;
        root.RegisterCallback<PointerDownEvent>(evt =>
            Log($"UI Toolkit down at {evt.position} on {ElementName(evt.target)}"), TrickleDown.TrickleDown);
        root.RegisterCallback<PointerUpEvent>(evt =>
            Log($"UI Toolkit up at {evt.position} on {ElementName(evt.target)}"), TrickleDown.TrickleDown);
        root.RegisterCallback<NavigationSubmitEvent>(evt =>
            Log($"UI Toolkit submit on {ElementName(evt.target)}"), TrickleDown.TrickleDown);
    }

    internal void Poll()
    {
        var mouse = Mouse.current;
        bool legacyClick = Input.GetMouseButtonDown(0);
        bool deviceClick = mouse?.leftButton.wasPressedThisFrame == true;
        if (!legacyClick && !deviceClick)
            return;

        Vector2 legacyPosition = Input.mousePosition;
        Vector2 screenPosition = mouse?.position.ReadValue() ?? legacyPosition;
        var uiPanel = root.panel;
        var localPosition = uiPanel == null ? Vector2.zero : RuntimePanelUtils.ScreenToPanel(
            uiPanel, new Vector2(screenPosition.x, Screen.height - screenPosition.y));
        var eventSystem = EventSystem.current;
        hits.Clear();
        if (eventSystem)
            eventSystem.RaycastAll(new PointerEventData(eventSystem) { position = screenPosition }, hits);

        Log($"Raw down legacy={legacyClick} at {legacyPosition}, device={deviceClick} at {screenPosition}, " +
            $"cursor={UnityEngine.Cursor.lockState}, screen={Screen.width}x{Screen.height}, " +
            $"panel={localPosition}, picked={ElementName(uiPanel?.Pick(localPosition))}, " +
            $"module={eventSystem?.currentInputModule?.GetType().Name ?? "none"}, " +
            $"raycasters={string.Join(", ", hits.Take(4).Select(hit => $"{hit.module.GetType().Name}/{hit.gameObject.name}"))}");
    }

    private void Log(string message) => logger.LogInfo($"[MouseDiag] frame={Time.frameCount} {message}");

    private static string ElementName(IEventHandler? target) =>
        target is VisualElement element ? $"{element.GetType().Name}/{element.name}" : "none";
}
#endif
