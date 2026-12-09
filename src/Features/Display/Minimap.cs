using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using RoomTools.Game;
using UnityEngine;
using UnityEngine.UIElements;
using static RoomTools.UI.Styling.UiStyle;

namespace RoomTools.Features.Display;

// 常显小地图：复制原版地图相机渲染到自建纹理，原相机与它那张 200 像素纹理一个像素不动。
internal sealed class Minimap : VisualElement
{
    private const string MapCameraName = "Dirt Finder Map Camera";
    // 45 米见方的地图铺满 1024 像素约 4.4 厘米一像素，比原版 200 像素清晰五倍，也覆盖得住最大 600 像素的界面尺寸。
    private const int HudTextureSize = 1024;
    private static readonly FieldInfo? ToolActive = AccessTools.Field(typeof(MapToolController), "Active");
    private readonly MinimapSettings settings;
    private readonly ConfigEntry<bool> logEnabled;
    private readonly System.Action<string> log;
    private Camera? mapCamera;
    private Camera? renderCamera;
    private RenderTexture? hudTexture;
    private float nextCameraSearch;
    private bool forcedActive;
    private bool lastGameplay;
    private string? lastDiag;

    internal Minimap(MinimapSettings settings, ConfigEntry<bool> logEnabled, System.Action<string> log)
    {
        this.settings = settings;
        this.logEnabled = logEnabled;
        this.log = log;
        pickingMode = PickingMode.Ignore;
        style.position = Position.Absolute;
        style.overflow = Overflow.Hidden;
        Outline(this);
        Round(this, 10);
        style.display = DisplayStyle.None;
    }

    internal void Reset()
    {
        Disable(restoreMap: true);
        // 换关后原相机会随场景销毁，自建相机与纹理也一并释放，下次启用时重建。
        ReleaseRenderCamera();
    }

    internal void Refresh(bool gameplay)
    {
        lastGameplay = gameplay;
        if (!settings.Enabled.Value || !gameplay || !SemiFunc.RunIsLevel()
            || !GameDirector.instance || GameDirector.instance.currentState != GameDirector.gameState.Main
            || !LevelGenerator.Instance)
        {
            Disable(restoreMap: true);
            Diag("gate");
            return;
        }

        // 玩家自己打开原版地图时让位，画面由原版相机和屏幕负责。
        if (MapToolController.instance && ToolActive?.GetValue(MapToolController.instance) is true)
        {
            Disable(restoreMap: false);
            Diag("mapTool");
            return;
        }

        if (!Map.Instance)
        {
            Disable(restoreMap: true);
            Diag("noMap");
            return;
        }

        // 地图只有处于激活状态才渲染，模型的分层归位也只在激活时执行，所以面板显示期间要一直保持激活。
        if (!Map.Instance.Active)
        {
            Map.Instance.ActiveSet(true);
            forcedActive = true;
        }

        EnsureCamera();
        if (!EnsureRenderCamera())
        {
            // 相机还没就绪时保持地图激活继续等，这里收回 Active 会让画面停住。
            HideHud();
            Diag("noRenderCamera");
            return;
        }

        SyncRenderCamera();
        ApplyLayout();
        style.backgroundImage = new StyleBackground(Background.FromRenderTexture(hudTexture!));
        style.display = DisplayStyle.Flex;
        MapOverlayState.Active = true;
        Diag("shown");
    }

    // 只在判定结果变化时打一条，把全部条件值带上，便于定位关卡内为何不显示。
    private void Diag(string reason)
    {
        if (!logEnabled.Value)
        {
            lastDiag = null;
            return;
        }
        if (lastDiag == reason)
            return;
        lastDiag = reason;
        var director = GameDirector.instance;
        var tool = MapToolController.instance;
        log($"[Minimap] stop={reason} enabled={settings.Enabled.Value} gameplay={lastGameplay} "
            + $"level={SemiFunc.RunIsLevel()} state={(director ? director.currentState.ToString() : "none")} "
            + $"gen={(bool)LevelGenerator.Instance} tool={(tool && ToolActive?.GetValue(tool) is true)} "
            + $"map={(bool)Map.Instance} cam={(bool)mapCamera} render={(bool)renderCamera}");
    }

    // 复制原版地图相机：视野、剔除层、裁剪距离全部继承，只把渲染目标换成自己的高分辨率纹理。
    private bool EnsureRenderCamera()
    {
        if (!mapCamera)
            return false;
        if (renderCamera && hudTexture)
            return true;
        ReleaseRenderCamera();

        var clone = Object.Instantiate(mapCamera.gameObject);
        clone.name = "RoomTools Map Camera";
        // 原相机若带 MainCamera 标签，复制后会让 Camera.main 指向不确定；AudioListener 复制后会导致音频被禁用。
        clone.tag = "Untagged";
        foreach (var component in clone.GetComponents<Component>())
            if (component && component.GetType().Name == "AudioListener")
                Object.DestroyImmediate(component);
        clone.transform.SetParent(null, true);
        clone.SetActive(true);

        hudTexture = new RenderTexture(HudTextureSize, HudTextureSize, 24)
        {
            name = "RoomTools Map Texture",
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp,
            antiAliasing = 1,
        };
        hudTexture.Create();

        renderCamera = clone.GetComponent<Camera>();
        renderCamera.targetTexture = hudTexture;
        // 原相机的清屏色 alpha 是 0，几何又用加法混合不写 alpha，整张纹理除精灵外全透明；
        // 界面严格按 alpha 混合，会把它当成没画。改成不透明黑底后，背景与几何的 alpha 都是 1。
        renderCamera.clearFlags = CameraClearFlags.SolidColor;
        renderCamera.backgroundColor = new Color(0f, 0f, 0f, 1f);
        // 渲染必须交给管线：URP 的相机由 pipeline 驱动，自己调 Camera.Render() 只会出空白或部分 pass。
        renderCamera.enabled = true;
        return true;
    }

    // 复制出来的相机不会自己跟着原相机走，位置和朝向必须每帧对齐，否则画面会停在创建那一刻的地方。
    private void SyncRenderCamera()
    {
        if (!renderCamera || !mapCamera)
            return;
        renderCamera.transform.SetPositionAndRotation(
            mapCamera.transform.position, mapCamera.transform.rotation);
        if (!renderCamera.enabled)
            renderCamera.enabled = true;
    }

    private void ReleaseRenderCamera()
    {
        if (renderCamera)
        {
            renderCamera.targetTexture = null;
            Object.DestroyImmediate(renderCamera.gameObject);
        }
        renderCamera = null;
        if (hudTexture)
        {
            hudTexture.Release();
            Object.DestroyImmediate(hudTexture);
        }
        hudTexture = null;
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

    private void HideHud()
    {
        style.display = DisplayStyle.None;
        style.backgroundImage = StyleKeyword.None;
        if (renderCamera)
            renderCamera.enabled = false;
        MapOverlayState.Active = false;
    }

    private void Disable(bool restoreMap)
    {
        HideHud();
        if (!restoreMap || !forcedActive)
        {
            forcedActive = false;
            return;
        }
        forcedActive = false;
        // 玩家正举着地图时保留原版状态，只收回 HUD 强制激活的那次。
        if (Map.Instance && !(MapToolController.instance
                && ToolActive?.GetValue(MapToolController.instance) is true))
            Map.Instance.ActiveSet(false);
    }
}
