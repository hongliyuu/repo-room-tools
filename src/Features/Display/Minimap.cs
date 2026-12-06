using System.Reflection;
using BepInEx.Logging;
using HarmonyLib;
using RoomTools.Game;
using UnityEngine;
using UnityEngine.UIElements;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.Features.Display;

// 和 Dig Minimap 相同：强制原版地图保持激活，直接显示地图相机的 activeTexture。
// 不移动、不替换、不启用或禁用原版相机，因此不会影响按 TAB 的手持地图。
internal sealed class Minimap : VisualElement
{
    private const string MapCameraName = "Dirt Finder Map Camera";
    private static readonly FieldInfo? ToolActive = AccessTools.Field(typeof(MapToolController), "Active");
    private readonly MinimapSettings settings;
    private readonly ManualLogSource logger;
    private Camera? mapCamera;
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

        // 玩家自己打开原版地图时让位，画面由原版相机和屏幕负责。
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
        // 原版相机只有在地图激活时才渲染；和 Dig Minimap 一样只保持 Active。
        if (!Map.Instance.Active)
        {
            Map.Instance.ActiveSet(true);
            forcedActive = true;
        }
        if (SemiFunc.PlayerAvatarLocal() is { } avatar)
            Map.Instance.PlayerLayer = Map.Instance.GetLayerParent(avatar.transform.position.y + 0.01f).layer;

        EnsureCamera();
        var texture = DisplayTexture() ?? (mapCamera ? mapCamera.activeTexture : null);
        LogState($"map camera={mapCamera?.name ?? "none"} active={Map.Instance.Active} "
            + $"texture={(texture ? $"{texture.name} {texture.width}x{texture.height}" : "none")} "
            + $"display={style.display}");
        if (!mapCamera || !texture)
        {
            // 保持地图激活并继续等相机出画面，不要在这里收回 Active，否则相机会停。
            style.display = DisplayStyle.None;
            style.backgroundImage = StyleKeyword.None;
            MapOverlayState.Active = forcedActive;
            return;
        }

        ApplyLayout();
        style.backgroundImage = new StyleBackground(Background.FromRenderTexture(texture));
        style.display = DisplayStyle.Flex;
        MapOverlayState.Active = true;
    }

    private static RenderTexture? DisplayTexture()
    {
        var tool = MapToolController.instance;
        var material = tool && tool.DisplayMesh ? tool.DisplayMesh.material : null;
        return material && material.mainTexture is RenderTexture texture ? texture : null;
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

    private void Disable(bool restoreMap)
    {
        style.display = DisplayStyle.None;
        style.backgroundImage = StyleKeyword.None;
        MapOverlayState.Active = false;
        if (!restoreMap || !forcedActive)
        {
            forcedActive = false;
            return;
        }
        forcedActive = false;
        // 玩家正举着地图时保留原版状态；只收回 HUD 强制激活的那次。
        if (Map.Instance && !(MapToolController.instance
                && ToolActive?.GetValue(MapToolController.instance) is true))
            Map.Instance.ActiveSet(false);
    }

    private void LogState(string state)
    {
        if (state == lastState)
            return;
        lastState = state;
        logger.LogInfo($"[Minimap] {state}.");
    }
}
