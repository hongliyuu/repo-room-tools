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
    private static readonly FieldInfo? HingeClosed = AccessTools.Field(typeof(PhysGrabHinge), "closed");
    private static readonly FieldInfo? ShopDoorState = AccessTools.Field(typeof(ShopKeycardDoor), "currentState");
    private static readonly FieldInfo? ModuleSetup = AccessTools.Field(typeof(Module), "SetupDone");
    private static readonly FieldInfo? ModuleFirst = AccessTools.Field(typeof(Module), "First");
    private static readonly FieldInfo? ModuleTop = AccessTools.Field(typeof(Module), "ConnectingTop");
    private static readonly FieldInfo? ModuleBottom = AccessTools.Field(typeof(Module), "ConnectingBottom");
    private static readonly FieldInfo? ModuleRight = AccessTools.Field(typeof(Module), "ConnectingRight");
    private static readonly FieldInfo? ModuleLeft = AccessTools.Field(typeof(Module), "ConnectingLeft");
    private static readonly FieldInfo? ModuleTopRight = AccessTools.Field(typeof(Module), "ConnectingTopRight");
    private static readonly FieldInfo? ModuleTopLeft = AccessTools.Field(typeof(Module), "ConnectingTopLeft");
    private static readonly FieldInfo? ModuleRightTop = AccessTools.Field(typeof(Module), "ConnectingRightTop");
    private static readonly FieldInfo? ModuleRightBot = AccessTools.Field(typeof(Module), "ConnectingRightBot");
    private static readonly FieldInfo? ModuleBottomRight = AccessTools.Field(typeof(Module), "ConnectingBottomRight");
    private static readonly FieldInfo? ModuleBottomLeft = AccessTools.Field(typeof(Module), "ConnectingBottomLeft");
    private static readonly FieldInfo? ModuleLeftTop = AccessTools.Field(typeof(Module), "ConnectingLeftTop");
    private static readonly FieldInfo? ModuleLeftBot = AccessTools.Field(typeof(Module), "ConnectingLeftBot");
    private static readonly MethodInfo? BatteryBars = AccessTools.Method(typeof(ItemBattery), "BatteryBarsGet");
    private static readonly Queue<Job> Jobs = new();

    private sealed class Job
    {
        internal readonly Player Player;
        internal readonly Scene Scene;
        internal readonly Queue<Action> Actions = new();
        internal readonly float Started;
        internal int Calls;

        internal Job(Player player, Scene scene)
        {
            Player = player;
            Scene = scene;
            Started = Time.unscaledTime;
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
        job.Actions.Enqueue(() => QueueTraps(job));
        job.Actions.Enqueue(() => QueueModules(job));
        Jobs.Enqueue(job);
    }

    internal static void Tick()
    {
        for (int count = 0; count < ActionsPerFrame && Jobs.Count > 0; count++)
        {
            var job = Jobs.Peek();
            if (!Valid(job))
            {
                Jobs.Dequeue();
                LateJoining.Instance?.Diag($"Late join world sync dropped: actor={job.Player?.ActorNumber ?? 0}, "
                    + $"calls={job.Calls}, elapsed={Seconds(job)}s.");
                continue;
            }
            if (job.Actions.Count == 0)
            {
                Jobs.Dequeue();
                LateJoining.Instance?.Diag($"Late join world sync sent: actor={job.Player.ActorNumber}, "
                    + $"calls={job.Calls}, elapsed={Seconds(job)}s.");
                continue;
            }

            var action = job.Actions.Dequeue();
            try
            {
                action();
                job.Calls++;
            }
            catch (Exception error)
            {
                Debug.LogWarning($"Late join world sync failed: {error}");
                Jobs.Dequeue();
            }
        }
    }

    private static int Seconds(Job job) => Mathf.FloorToInt(Time.unscaledTime - job.Started);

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
                // 关着的门没有姿态变化，原版只广播破损；用原版关门 RPC 恢复 closed 标记。
                if (HingeClosed?.GetValue(hinge) is true && HingeBroken?.GetValue(hinge) is not true)
                    view.RPC("CloseImpulseRPC", job.Player, false, false);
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

    // 陷阱只保存“已触发/已启动”两个瞬时标记，原版 RPC 不是缓存消息；逐个定向补发。
    private static void QueueTraps(Job job)
    {
        if (!Valid(job))
            return;
        foreach (var trap in UnityEngine.Object.FindObjectsByType<Trap>(FindObjectsInactive.Include,
                     FindObjectsSortMode.None))
        {
            if (!trap || !trap.trapStart || !TrySceneView(trap, job.Scene, out var view))
                continue;
            job.Actions.Enqueue(() =>
            {
                if (Valid(job) && trap && view)
                    view.RPC("TrapActivateSyncRPC", job.Player);
            });
        }
    }

    // 模块连接变体决定桥、楼梯和连通墙的显示。buffered 连接消息可能在模块子物体就绪前到达，
    // 再按当前连接状态定向重放一次；客机此时已过加载阶段，不会卡模块计数。
    private static void QueueModules(Job job)
    {
        if (!Valid(job) || ModuleSetup == null)
            return;
        foreach (var module in UnityEngine.Object.FindObjectsByType<Module>(FindObjectsInactive.Include,
                     FindObjectsSortMode.None))
        {
            if (!module || module.gameObject.scene != job.Scene || ModuleSetup.GetValue(module) is not true
                || !TrySceneView(module, job.Scene, out var view))
                continue;
            bool first = ModuleFirst?.GetValue(module) is true;
            if (module.type == Module.Type.Mega)
            {
                var args = new object[]
                {
                    Flag(ModuleTopRight, module), Flag(ModuleTopLeft, module), Flag(ModuleRightTop, module),
                    Flag(ModuleRightBot, module), Flag(ModuleBottomRight, module), Flag(ModuleBottomLeft, module),
                    Flag(ModuleLeftTop, module), Flag(ModuleLeftBot, module), first
                };
                job.Actions.Enqueue(() =>
                {
                    if (Valid(job) && module && view)
                        view.RPC("ModuleConnectionSetMegaRPC", job.Player, args);
                });
            }
            else
            {
                var args = new object[]
                {
                    Flag(ModuleTop, module), Flag(ModuleBottom, module), Flag(ModuleRight, module),
                    Flag(ModuleLeft, module), first
                };
                job.Actions.Enqueue(() =>
                {
                    if (Valid(job) && module && view)
                        view.RPC("ModuleConnectionSetRPC", job.Player, args);
                });
            }
        }
    }

    private static bool Flag(FieldInfo? field, Module module) => field?.GetValue(module) is true;

    // 只接受当前房主发送的单批姿态；单个对象失效时跳过，避免整批门和物品姿态一起丢失。
    internal static void ReceivePoses(object[] poses)
    {
        var generator = LevelGenerator.Instance;
        if (PhotonNetwork.IsMasterClient || !PhotonNetwork.InRoom || !generator
            || poses.Length == 0 || poses.Length % 3 != 0 || poses.Length > PosesPerBatch * 3)
            return;
        var updates = new List<(PhysGrabObject Body, Vector3 Position, Quaternion Rotation)>(poses.Length / 3);
        for (int i = 0; i < poses.Length; i += 3)
        {
            if (poses[i] is not int viewId || viewId <= 0 || poses[i + 1] is not Vector3 position
                || !Finite(position) || poses[i + 2] is not Quaternion rotation || !Finite(rotation))
                continue;
            var view = PhotonView.Find(viewId);
            if (!view || view.gameObject.scene != generator.gameObject.scene
                || !view.TryGetComponent<PhysGrabObject>(out var body))
                continue;
            updates.Add((body, position, rotation));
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
