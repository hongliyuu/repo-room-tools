using BepInEx;
using RoomTools.Features.Players;
using RoomTools.Game;
using RoomTools.Plugin;
using UnityEngine.SceneManagement;

namespace RoomTools;

[BepInPlugin(PluginId, "RoomTools", "0.0.1")]
[BepInDependency(CartCargoScaling.ScalerCoreId, BepInDependency.DependencyFlags.SoftDependency)]
[BepInDependency(TeammateCarryPage.CarryFriendId, BepInDependency.DependencyFlags.SoftDependency)]
public sealed class RoomToolsPlugin : BaseUnityPlugin
{
    private const string PluginId = "hongliyuu.roomtools";
    private RoomToolsRuntime? runtime;

    // BepInEx 创建插件后启动 RoomTools，再把 Unity 场景事件转给运行模块。
    private void Awake()
    {
        runtime = RoomToolsRuntime.Start(Config, Logger, transform, PluginId);
        SceneManager.activeSceneChanged += OnSceneChanged;
    }

#if ROOMTOOLS_MOUSE_DIAGNOSTICS
    private void Update() => runtime?.PollMouseDiagnostics();
#endif

    private void LateUpdate() => runtime?.Tick();

    private void OnSceneChanged(Scene previous, Scene current) => runtime?.ResetScene();

    // 先停止接收场景事件，再释放插件持有的补丁、订阅和窗口。
    private void OnDestroy()
    {
        SceneManager.activeSceneChanged -= OnSceneChanged;
        runtime?.Dispose();
        runtime = null;
    }
}
