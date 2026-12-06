using System.Linq;
using System.Reflection;
using BepInEx.Logging;
using HarmonyLib;
using RoomTools.Game;
using UnityEngine;
using UnityEngine.UIElements;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.Features.Display;

// 直接把原版地图相机（Dirt Finder Map Camera）的 RenderTexture 显示在 HUD 上。
// 画面、颜色和标记都来自游戏本身，不再自绘房间或标记；位置和大小由设置决定。
internal sealed class Minimap : VisualElement
{
    private const string MapCameraName = "Dirt Finder Map Camera";
    private static readonly FieldInfo? ToolActive = AccessTools.Field(typeof(MapToolController), "Active");
    private readonly MinimapSettings settings;
    private readonly ManualLogSource logger;
    private Camera? mapCamera;
    private RenderTexture? texture;
    private RenderTexture? originalTarget;
    private bool cameraConfigured;
    private bool replacedTarget;
    private bool originalEnabled;
    private bool originalActive;
    private Vector3 originalPosition;
    private Quaternion originalRotation;
    private bool originalOrthographic;
    private float originalOrthoSize;
    private int originalCullingMask;
    private float originalNear;
    private float originalFar;
    private float nextCameraSearch;
    private bool forcedActive;
    private string? lastState;

    internal Minimap(MinimapSettings settings, ManualLogSource logger)
    {
        this.settings = settings;
        this.logger = logger;
        pickingMode = PickingMode.Ignore;
        style.position = Position.Absolute;
        style.overflow = Overflow.Hidden;
        Outline(this);
        Round(this, 10);
        style.display = DisplayStyle.None;
    }

    // 原生地图画面只在正式关卡的主游戏阶段显示。
    internal void Reset()
    {
        lastState = null;
        Disable(restoreMap: true);
    }

    internal void Refresh(bool gameplay)
    {
        if (!settings.Enabled.Value || !gameplay || !SemiFunc.RunIsLevel()
            || !GameDirector.instance || GameDirector.instance.currentState != GameDirector.gameState.Main
            || !LevelGenerator.Instance)
        {
            LogState($"off enabled={settings.Enabled.Value} gameplay={gameplay} level={SemiFunc.RunIsLevel()}");
            Disable(restoreMap: true);
            return;
        }

        // 玩家自己打开原版地图时让位，避免 HUD 和全屏地图同时出现。
        bool toolActive = MapToolController.instance
            && ToolActive?.GetValue(MapToolController.instance) is true;
        if (toolActive)
        {
            LogState("native-tab");
            Disable(restoreMap: false);
            return;
        }

        if (!Map.Instance)
        {
            LogState("no-map");
            Disable(restoreMap: true);
            return;
        }
        // 地图相机的画面只有在地图激活时才更新；HUD 开启期间保持地图激活。
        if (!Map.Instance.Active)
        {
            Map.Instance.ActiveSet(true);
            forcedActive = true;
        }
        // 地图仪未举起时 PlayerLayer 不会更新，楼层可能留在 -5；按玩家高度手动对齐当前楼层。
        if (SemiFunc.PlayerAvatarLocal() is { } avatar)
            Map.Instance.PlayerLayer = Map.Instance.GetLayerParent(avatar.transform.position.y + 0.01f).layer;

        EnsureCamera();
        var cameraTexture = ConfigureCamera();
        FrameCamera();
        var sample = Map.Instance.MapModules.FirstOrDefault(module => module && module.graphic);
        var sampleRenderer = sample ? sample.graphic.GetComponentInChildren<Renderer>() : null;
        string sampleState = sampleRenderer
            ? $"{sampleRenderer.gameObject.name} layer={sampleRenderer.gameObject.layer}"
              + $"({LayerMask.LayerToName(sampleRenderer.gameObject.layer)}) active={sampleRenderer.gameObject.activeInHierarchy}"
            : "none";
        string layerPositions = string.Join("/", Map.Instance.Layers.Select(layer => $"{layer.layer}:{layer.transform.localPosition.y:0.0}"));
        LogState($"map active={Map.Instance.Active} playerLayer={Map.Instance.PlayerLayer} "
            + $"activeParent={Map.Instance.ActiveParent?.activeSelf} culling={mapCamera?.cullingMask} "
            + $"layers={layerPositions} sample={sampleState} "
            + $"camera={mapCamera?.name ?? "none"} enabled={mapCamera?.enabled} ortho={mapCamera?.orthographic} "
            + $"size={mapCamera?.orthographicSize:0.0} pos={(mapCamera ? mapCamera.transform.position.ToString() : "none")} "
            + $"inHierarchy={mapCamera?.gameObject.activeInHierarchy} "
            + $"original={(originalTarget ? originalTarget.name : "none")} "
            + $"target={(mapCamera?.targetTexture ? mapCamera.targetTexture.name : "none")} "
            + $"texture={(cameraTexture ? $"{cameraTexture.width}x{cameraTexture.height}" : "none")} "
            + $"display={style.display}");
        if (!mapCamera || !cameraTexture)
        {
            Disable(restoreMap: true);
            return;
        }

        ApplyLayout();
        style.backgroundImage = new StyleBackground(Background.FromRenderTexture(cameraTexture));
        style.display = DisplayStyle.Flex;
        MapOverlayState.Active = true;
    }

    // 地图相机未经过举图流程，需要手动俯视；使用世界向上，避免从地板背面取景。
    private void FrameCamera()
    {
        if (!mapCamera || !Map.Instance || !Map.Instance.OverLayerParent)
            return;
        var root = Map.Instance.OverLayerParent;
        var renderers = Map.Instance.GetComponentsInChildren<Renderer>(true);
        int mask = mapCamera.cullingMask;
        bool hasBounds = false;
        var bounds = default(Bounds);
        foreach (var renderer in renderers)
        {
            if (!renderer || !renderer.enabled || !renderer.gameObject.activeInHierarchy)
                continue;
            mask |= 1 << renderer.gameObject.layer;
            if (!hasBounds)
            {
                bounds = renderer.bounds;
                hasBounds = true;
            }
            else
                bounds.Encapsulate(renderer.bounds);
        }
        mapCamera.cullingMask = mask;
        if (!hasBounds)
            return;

        float extent = Mathf.Max(bounds.size.x, bounds.size.z);
        Vector3 up = Mathf.Abs(Vector3.Dot(root.forward, Vector3.up)) > 0.99f
            ? Vector3.forward
            : root.forward;
        mapCamera.orthographic = true;
        mapCamera.orthographicSize = Mathf.Max(3f, extent * 0.55f);
        mapCamera.transform.position = bounds.center + Vector3.up * (extent + 20f);
        mapCamera.transform.rotation = Quaternion.LookRotation(Vector3.down, up);
        mapCamera.nearClipPlane = 0.1f;
        mapCamera.farClipPlane = extent * 4f + 50f;
    }

    private RenderTexture? ConfigureCamera()
    {
        if (!mapCamera)
            return null;
        if (!cameraConfigured)
        {
            cameraConfigured = true;
            originalTarget = mapCamera.targetTexture;
            originalEnabled = mapCamera.enabled;
            originalActive = mapCamera.gameObject.activeSelf;
            originalPosition = mapCamera.transform.position;
            originalRotation = mapCamera.transform.rotation;
            originalOrthographic = mapCamera.orthographic;
            originalOrthoSize = mapCamera.orthographicSize;
            originalCullingMask = mapCamera.cullingMask;
            originalNear = mapCamera.nearClipPlane;
            originalFar = mapCamera.farClipPlane;
        }
        if (!mapCamera.gameObject.activeSelf)
            mapCamera.gameObject.SetActive(true);
        if (!mapCamera.enabled)
            mapCamera.enabled = true;

        if (originalTarget)
        {
            if (mapCamera.targetTexture != originalTarget)
                mapCamera.targetTexture = originalTarget;
            replacedTarget = false;
            return originalTarget;
        }

        if (!texture)
            texture = new RenderTexture(512, 512, 24, RenderTextureFormat.ARGB32)
            {
                name = "RoomTools Native Map",
                filterMode = FilterMode.Bilinear
            };
        if (mapCamera.targetTexture != texture)
        {
            mapCamera.targetTexture = texture;
            replacedTarget = true;
        }
        return texture;
    }

    private void RestoreCamera()
    {
        if (!cameraConfigured || !mapCamera)
            return;
        cameraConfigured = false;
        if (replacedTarget)
            mapCamera.targetTexture = originalTarget;
        replacedTarget = false;
        mapCamera.transform.position = originalPosition;
        mapCamera.transform.rotation = originalRotation;
        mapCamera.orthographic = originalOrthographic;
        mapCamera.orthographicSize = originalOrthoSize;
        mapCamera.cullingMask = originalCullingMask;
        mapCamera.nearClipPlane = originalNear;
        mapCamera.farClipPlane = originalFar;
        mapCamera.enabled = originalEnabled;
        if (!originalActive)
            mapCamera.gameObject.SetActive(false);
    }

    private void LogState(string state)
    {
        if (state == lastState)
            return;
        lastState = state;
        logger.LogInfo($"[Minimap] {state}.");
    }

    private void EnsureCamera()
    {
        if (mapCamera)
            return;
        if (Time.unscaledTime < nextCameraSearch)
            return;
        nextCameraSearch = Time.unscaledTime + 2f;
        foreach (var camera in Resources.FindObjectsOfTypeAll<Camera>())
            if (camera && camera.name == MapCameraName)
            {
                mapCamera = camera;
                break;
            }
    }

    private void ApplyLayout()
    {
        int size = Mathf.Clamp(settings.Size.Value, 160, 600);
        style.width = size;
        style.height = size;
        style.left = Length.Percent(Mathf.Clamp(settings.PositionX.Value, 0, 95));
        style.top = Length.Percent(Mathf.Clamp(settings.PositionY.Value, 0, 95));
        style.opacity = Mathf.Clamp(settings.Opacity.Value, 25, 100) / 100f;
    }

    private void Hide()
    {
        style.display = DisplayStyle.None;
        style.backgroundImage = StyleKeyword.None;
        MapOverlayState.Active = false;
    }

    private void Disable(bool restoreMap)
    {
        Hide();
        RestoreCamera();
        if (!restoreMap || !forcedActive)
        {
            forcedActive = false;
            return;
        }
        forcedActive = false;
        // 玩家正举着地图时保留原版状态；只有 HUD 强制激活的那次才收回。
        if (Map.Instance && !(MapToolController.instance
                && ToolActive?.GetValue(MapToolController.instance) is true))
            Map.Instance.ActiveSet(false);
    }
}
