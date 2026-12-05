using System;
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
    private const int ActionsPerFrame = 8;
    private const int PosesPerBatch = 40;
    private static readonly FieldInfo? BoxHealth = AccessTools.Field(typeof(CosmeticWorldObject), "healthAmountTarget");
    private static readonly FieldInfo? BoxExploding = AccessTools.Field(typeof(CosmeticWorldObject), "exploding");
    private static readonly FieldInfo? HingeBroken = AccessTools.Field(typeof(PhysGrabHinge), "broken");
    private static readonly FieldInfo? HingeDestroyed = AccessTools.Field(typeof(PhysGrabHinge), "dead");
    private static readonly FieldInfo? ShopDoorState = AccessTools.Field(typeof(ShopKeycardDoor), "currentState");
    private static readonly MethodInfo? BatteryBars = AccessTools.Method(typeof(ItemBattery), "BatteryBarsGet");
    private static readonly Queue<Job> Jobs = new();

    private sealed class Job
    {
        internal readonly Player Player;
        internal readonly Scene Scene;
        internal readonly Queue<Action> Actions = new();

        internal Job(Player player, Scene scene)
        {
            Player = player;
            Scene = scene;
        }
    }

    // 客机确认地图后补发当前对象的可交互状态。对象多时分帧发送，避免一次卡住房主。
    internal static void Sync(LevelGenerator generator, Player player)
    {
        var room = RoomControls.HostRoom;
        if (room == null || !generator || generator != LevelGenerator.Instance || player.IsLocal || player.IsInactive
            || !ReferenceEquals(room.GetPlayer(player.ActorNumber, false), player))
            return;
        foreach (var existing in Jobs)
            if (ReferenceEquals(existing.Player, player))
                return;

        var job = new Job(player, generator.gameObject.scene);
        job.Actions.Enqueue(() => QueueBoxes(job));
        job.Actions.Enqueue(() => QueueBatteries(job));
        job.Actions.Enqueue(() => QueueCartContents(job));
        job.Actions.Enqueue(() => QueuePoses(job));
        job.Actions.Enqueue(() => QueueDoors(job));
        Jobs.Enqueue(job);
    }

    internal static void Tick()
    {
        for (int count = 0; count < ActionsPerFrame && Jobs.Count > 0; count++)
        {
            var job = Jobs.Peek();
            if (!Valid(job) || job.Actions.Count == 0)
            {
                Jobs.Dequeue();
                continue;
            }

            var action = job.Actions.Dequeue();
            try
            {
                action();
            }
            catch (Exception error)
            {
                Debug.LogWarning($"Late join world sync failed: {error}");
                Jobs.Dequeue();
            }
        }
    }

    private static bool Valid(Job job) =>
        job.Player != null && !job.Player.IsInactive && job.Scene.IsValid() && job.Scene.isLoaded
        && RoomControls.HostRoom?.GetPlayer(job.Player.ActorNumber, false) is { } player
        && ReferenceEquals(player, job.Player);

    // 场景物件的当前位置和姿态不随对象创建立即补发；统一发送当前姿态，覆盖装备、贵重物、推车和门。
    private static void QueuePoses(Job job)
    {
        if (!Valid(job))
            return;

        var poses = new List<object>();
        foreach (var obj in UnityEngine.Object.FindObjectsByType<PhysGrabObject>(FindObjectsInactive.Include,
                     FindObjectsSortMode.None))
        {
            if (!obj || obj.dead || !obj.rb || obj.rb.isKinematic
                || obj.GetComponent<PlayerTumble>() || obj.GetComponent<EnemyRigidbody>())
                continue;
            if (!TrySceneView(obj, job.Scene, out var view))
                continue;
            poses.Add(view.ViewID);
            poses.Add(obj.rb.position);
            poses.Add(obj.rb.rotation);
        }

        for (int index = 0; index < poses.Count; index += PosesPerBatch * 3)
        {
            int length = Mathf.Min(PosesPerBatch * 3, poses.Count - index);
            var batch = poses.GetRange(index, length).ToArray();
            job.Actions.Enqueue(() =>
            {
                if (Valid(job))
                    RoomStateSync.SendLateJoinPoses(job.Player, batch);
            });
        }
    }

    // 箱子的碰撞和电量由同一组 RPC 补发；逐箱排队，避免一帧内集中发送。
    private static void QueueBoxes(Job job)
    {
        if (!Valid(job))
            return;
        foreach (var box in UnityEngine.Object.FindObjectsByType<CosmeticWorldObject>(FindObjectsSortMode.None))
        {
            if (!TrySceneView(box, job.Scene, out var view) || !box.TryGetComponent<PhysGrabObject>(out var item)
                || item.dead)
                continue;

            job.Actions.Enqueue(() =>
            {
                if (!Valid(job) || !box || !view)
                    return;
                if (item.rb)
                    view.RPC("SetPositionRPC", job.Player, item.rb.position, item.rb.rotation);
                if (BoxHealth?.GetValue(box) is float health)
                    view.RPC("HealthUpdateRPC", job.Player, health);
                if (BoxExploding?.GetValue(box) is true)
                    view.RPC("ExplodingSetRPC", job.Player, true);
            });
        }
    }

    // 枪械使用同一电量组件记录弹量。通过原版读数补发，不播放充放电声音。
    private static void QueueBatteries(Job job)
    {
        if (!Valid(job))
            return;
        foreach (var battery in UnityEngine.Object.FindObjectsByType<ItemBattery>(FindObjectsInactive.Include,
                     FindObjectsSortMode.None))
        {
            if (!TrySceneView(battery, job.Scene, out var view) || !float.IsFinite(battery.batteryLife)
                || BatteryBars?.Invoke(battery, null) is not int bars)
                continue;

            job.Actions.Enqueue(() =>
            {
                if (!Valid(job) || !battery || !view)
                    return;
                view.RPC("BatteryFullPercentChangeRPC", job.Player, bars, false, battery.batteryLife, false);
                if (battery.batteryActive)
                    view.RPC("BatteryToggleRPC", job.Player, true);
            });
        }
    }

    // 推车的原版状态只在变动时广播。后来者需要收到当前已装车的标记。
    private static void QueueCartContents(Job job)
    {
        if (!Valid(job))
            return;
        foreach (var item in UnityEngine.Object.FindObjectsByType<PhysGrabObjectImpactDetector>(
                     FindObjectsSortMode.None))
            if (item.inCart && TrySceneView(item, job.Scene, out var view))
            {
                job.Actions.Enqueue(() =>
                {
                    if (Valid(job) && item && view)
                        view.RPC("InCartRPC", job.Player, true);
                });
            }
    }

    // 原版移除联网对象后会清理创建缓存。仍存在的铰链与商店门单独恢复碰撞状态。
    private static void QueueDoors(Job job)
    {
        if (!Valid(job))
            return;
        foreach (var hinge in UnityEngine.Object.FindObjectsByType<PhysGrabHinge>(FindObjectsInactive.Include,
                     FindObjectsSortMode.None))
        {
            if (!TrySceneView(hinge, job.Scene, out var view))
                continue;

            job.Actions.Enqueue(() =>
            {
                if (!Valid(job) || !hinge || !view)
                    return;
                if (HingeBroken?.GetValue(hinge) is true)
                    view.RPC("HingeBreakRPC", job.Player);
                if (HingeDestroyed?.GetValue(hinge) is true)
                    view.RPC("DestroyHingeRPC", job.Player);
            });
        }

        var door = ShopKeycardDoor.instance;
        if (door && TrySceneView(door, job.Scene, out var doorView)
            && ShopDoorState?.GetValue(door) is System.Enum state)
            job.Actions.Enqueue(() =>
            {
                if (Valid(job) && door && doorView)
                    doorView.RPC("StateSetRPC", job.Player, Convert.ToInt32(state));
            });
    }

    // 只接受当前房主发送的单批姿态；记录必须属于当前场景且坐标、旋转都有限。
    internal static void ReceivePoses(object[] poses)
    {
        var generator = LevelGenerator.Instance;
        if (PhotonNetwork.IsMasterClient || !PhotonNetwork.InRoom || !generator
            || poses.Length == 0 || poses.Length % 3 != 0 || poses.Length > PosesPerBatch * 3)
            return;
        var updates = new (PhysGrabObject Body, Vector3 Position, Quaternion Rotation)[poses.Length / 3];
        for (int i = 0; i < poses.Length; i += 3)
        {
            if (poses[i] is not int viewId || viewId <= 0 || poses[i + 1] is not Vector3 position
                || !Finite(position) || poses[i + 2] is not Quaternion rotation || !Finite(rotation))
                return;
            var view = PhotonView.Find(viewId);
            if (!view || view.gameObject.scene != generator.gameObject.scene
                || !view.TryGetComponent<PhysGrabObject>(out var body))
                return;
            updates[i / 3] = (body, position, rotation);
        }
        foreach (var (body, position, rotation) in updates)
            body.SetPositionLogic(position, rotation);
    }

    private static bool Finite(Vector3 value) =>
        float.IsFinite(value.x) && float.IsFinite(value.y) && float.IsFinite(value.z);

    private static bool Finite(Quaternion value)
    {
        if (!float.IsFinite(value.x) || !float.IsFinite(value.y) || !float.IsFinite(value.z) || !float.IsFinite(value.w))
            return false;
        float magnitude = value.x * value.x + value.y * value.y + value.z * value.z + value.w * value.w;
        return magnitude is >= 0.9f and <= 1.1f;
    }

    private static bool TrySceneView(Component component, Scene scene, out PhotonView view)
    {
        view = null!;
        return component.gameObject.scene == scene && component.TryGetComponent(out view)
            && view.ViewID != 0 && view.AmController;
    }
}
