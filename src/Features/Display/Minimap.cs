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
    private Camera? hudCamera;
    private RenderTexture? texture;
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
            + $"activeParent={Map.Instance.ActiveParent?.activeSelf} culling={hudCamera?.cullingMask} "
            + $"layers={layerPositions} sample={sampleState} "
            + $"template={mapCamera?.name ?? "none"} hud={hudCamera?.name ?? "none"} "
            + $"ortho={hudCamera?.orthographic} size={hudCamera?.orthographicSize:0.0} "
            + $"pos={(hudCamera ? hudCamera.transform.position.ToString() : "none")} "
            + $"target={(hudCamera?.targetTexture ? hudCamera.targetTexture.name : "none")} "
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

    // 只取当前楼层；否则所有楼层的 y=-5 副本会一起进入画面，看起来像整张地图叠在一起。
    private void FrameCamera()
    {
        if (!hudCamera || !Map.Instance || !Map.Instance.OverLayerParent || mapCamera is not { } template)
            return;
        var currentLayer = Map.Instance.Layers.FirstOrDefault(layer => layer.layer == Map.Instance.PlayerLayer);
        var source = currentLayer ? currentLayer.transform : Map.Instance.transform;
        var renderers = source.GetComponentsInChildren<Renderer>(true);
        // 只渲染原版地图层，避免把真实地形、墙体和道具一起拍进去。
        int mapMask = LayerMask.GetMask("DirtFinderMap");
        int mask = mapMask != 0 ? mapMask : mapCamera?.cullingMask ?? 0;
        hudCamera.cullingMask = mask;
        bool hasBounds = false;
        var bounds = default(Bounds);
        foreach (var renderer in renderers)
        {
            if (!renderer || !renderer.enabled || !renderer.gameObject.activeInHierarchy
                || (mask & (1 << renderer.gameObject.layer)) == 0)
                continue;
            if (!hasBounds)
            {
                bounds = renderer.bounds;
                hasBounds = true;
            }
            else
                bounds.Encapsulate(renderer.bounds);
        }
        if (!hasBounds)
            return;

        float extent = Mathf.Max(bounds.size.x, bounds.size.z);
        // 原版地图是带俯角的 3D 视图；正上方正交会把竖直墙面压成一条线，看起来像没有墙。
        var rotation = template.transform.rotation;
        if (rotation == Quaternion.identity)
            rotation = Quaternion.Euler(50f, 0f, 0f);
        hudCamera.orthographic = template.orthographic;
        hudCamera.transform.rotation = rotation;
        float distance;
        if (hudCamera.orthographic)
        {
            hudCamera.orthographicSize = Mathf.Max(3f, extent * 0.6f);
            distance = extent * 1.5f;
        }
        else
        {
            hudCamera.fieldOfView = template.fieldOfView > 1f ? template.fieldOfView : 60f;
            distance = extent / (2f * Mathf.Tan(hudCamera.fieldOfView * Mathf.Deg2Rad * 0.5f)) + extent;
        }
        hudCamera.transform.position = bounds.center - hudCamera.transform.forward * distance;
        hudCamera.nearClipPlane = 0.1f;
        hudCamera.farClipPlane = distance + extent * 2f;
    }

    // HUD 使用独立相机，避免改动原版手持地图相机导致按 TAB 时错位。
    private RenderTexture? ConfigureCamera()
    {
        if (!mapCamera)
            return null;
        if (!texture)
            texture = new RenderTexture(512, 512, 24, RenderTextureFormat.ARGB32)
            {
                name = "RoomTools Native Map",
                filterMode = FilterMode.Bilinear
            };
        if (!hudCamera)
        {
            var go = new GameObject("RoomTools Map Camera") { hideFlags = HideFlags.HideAndDontSave };
            hudCamera = go.AddComponent<Camera>();
            hudCamera.CopyFrom(mapCamera);
            hudCamera.enabled = true;
        }
        hudCamera.targetTexture = texture;
        return texture;
    }

    private void RestoreCamera()
    {
        if (hudCamera)
        {
            Object.Destroy(hudCamera.gameObject);
            hudCamera = null;
        }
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
