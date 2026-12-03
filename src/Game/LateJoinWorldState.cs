using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Photon.Pun;
using Photon.Realtime;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace RoomTools.Game;

internal static class LateJoinWorldState
{
    private static readonly FieldInfo? BoxHealth = AccessTools.Field(typeof(CosmeticWorldObject), "healthAmountTarget");
    private static readonly FieldInfo? BoxExploding = AccessTools.Field(typeof(CosmeticWorldObject), "exploding");
    private static readonly FieldInfo? HingeBroken = AccessTools.Field(typeof(PhysGrabHinge), "broken");
    private static readonly FieldInfo? HingeDestroyed = AccessTools.Field(typeof(PhysGrabHinge), "dead");
    private static readonly FieldInfo? ShopDoorState = AccessTools.Field(typeof(ShopKeycardDoor), "currentState");
    private static readonly MethodInfo? BatteryBars = AccessTools.Method(typeof(ItemBattery), "BatteryBarsGet");

    // 客机确认地图后补发当前对象的可交互状态。原版联网创建和销毁事件维护对象身份。
    internal static void Sync(LevelGenerator generator, Player player)
    {
        var room = RoomControls.HostRoom;
        if (room == null || !generator || generator != LevelGenerator.Instance || player.IsLocal || player.IsInactive
            || !ReferenceEquals(room.GetPlayer(player.ActorNumber, false), player))
            return;

        var scene = generator.gameObject.scene;
        SyncBoxes(scene, player);
        SyncBatteries(scene, player);
        SyncCartContents(scene, player);
        SyncPoses(scene, player);
        SyncDoors(scene, player);
    }

    // 场景物件的位置和旋转不随对象创建自动补发；统一发送当前姿态，覆盖装备、贵重物、推车和门。
    private static void SyncPoses(Scene scene, Player player)
    {
        var poses = new List<object>();
        foreach (var obj in Object.FindObjectsByType<PhysGrabObject>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (!obj || obj.dead || !obj.rb || obj.rb.isKinematic
                || obj.GetComponent<PlayerTumble>() || obj.GetComponent<EnemyRigidbody>())
                continue;
            if (!TrySceneView(obj, scene, out var view))
                continue;
            poses.Add(view.ViewID);
            poses.Add(obj.rb.position);
            poses.Add(obj.rb.rotation);
        }
        if (poses.Count > 0)
            RoomStateSync.SendLateJoinPoses(player, poses.ToArray());
    }

    // 枪械使用同一电量组件记录弹量。通过原版读数消息同步，不播放充放电声音。
    private static void SyncBatteries(Scene scene, Player player)
    {
        foreach (var battery in Object.FindObjectsByType<ItemBattery>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (!TrySceneView(battery, scene, out var view) || !float.IsFinite(battery.batteryLife)
                || BatteryBars?.Invoke(battery, null) is not int bars)
                continue;

            view.RPC("BatteryFullPercentChangeRPC", player, bars, false, battery.batteryLife, false);
            if (battery.batteryActive)
                view.RPC("BatteryToggleRPC", player, true);
        }
    }

    // 交货小箱沿用原版房间对象的创建记录。同步现有箱子，保留其位置和原版外观状态。
    private static void SyncBoxes(Scene scene, Player player)
    {
        foreach (var box in Object.FindObjectsByType<CosmeticWorldObject>(FindObjectsSortMode.None))
        {
            if (!TrySceneView(box, scene, out var view) || !box.TryGetComponent<PhysGrabObject>(out var item) || item.dead)
                continue;

            if (item.rb)
                view.RPC("SetPositionRPC", player, item.rb.position, item.rb.rotation);
            if (BoxHealth?.GetValue(box) is float health)
                view.RPC("HealthUpdateRPC", player, health);
            if (BoxExploding?.GetValue(box) is true)
                view.RPC("ExplodingSetRPC", player, true);
        }
    }

    // 推车的原版状态只在变动时广播。后来者需要收到当前已装车的标记。
    private static void SyncCartContents(Scene scene, Player player)
    {
        foreach (var item in Object.FindObjectsByType<PhysGrabObjectImpactDetector>(FindObjectsSortMode.None))
            if (item.inCart && TrySceneView(item, scene, out var view))
                view.RPC("InCartRPC", player, true);
    }

    // 原版移除联网对象后会清理创建缓存。仍存在的铰链与商店门单独恢复碰撞状态。
    private static void SyncDoors(Scene scene, Player player)
    {
        foreach (var hinge in Object.FindObjectsByType<PhysGrabHinge>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (!TrySceneView(hinge, scene, out var view))
                continue;

            if (HingeBroken?.GetValue(hinge) is true)
                view.RPC("HingeBreakRPC", player);
            if (HingeDestroyed?.GetValue(hinge) is true)
                view.RPC("DestroyHingeRPC", player);
        }

        var door = ShopKeycardDoor.instance;
        if (door && TrySceneView(door, scene, out var doorView)
            && ShopDoorState?.GetValue(door) is System.Enum state)
            doorView.RPC("StateSetRPC", player, System.Convert.ToInt32(state));
    }

    // 场景缓存的默认姿态与房主当前状态不一致时，客户端按视图 ID 补回位置和旋转。
    internal static void ReceivePoses(object[] poses)
    {
        if (poses.Length % 3 != 0)
            return;
        for (int i = 0; i < poses.Length; i += 3)
        {
            if (poses[i] is not int viewId || poses[i + 1] is not Vector3 position
                || poses[i + 2] is not Quaternion rotation)
                continue;
            var view = PhotonView.Find(viewId);
            if (view && view.TryGetComponent<PhysGrabObject>(out var body))
                body.SetPositionLogic(position, rotation);
        }
    }

    private static bool TrySceneView(Component component, Scene scene, out PhotonView view)
    {
        view = null!;
        return component.gameObject.scene == scene && component.TryGetComponent(out view)
            && view.ViewID != 0 && view.AmController;
    }
}
