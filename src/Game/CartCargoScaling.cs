using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using Photon.Pun;
using RoomTools.Features.Players;
using UnityEngine;

namespace RoomTools.Game;

internal sealed class CartCargoScaling
{
    internal const string ScalerCoreId = "Vippy.ScalerCore";
    internal const int MinimumPercent = 10;
    internal const int MaximumPercent = 95;
    internal const int MinimumGrowthPercent = 105;
    internal const int MaximumGrowthPercent = 200;
    internal const int MaximumCrouchSeconds = 10;
    private const float CartScaleSpeed = 0.9f;
    private const float PlayerScaleSeconds = 0.65f;
    private const float CartTopMargin = 1f;

    private static readonly FieldInfo? GrabEnemy = AccessTools.Field(typeof(PhysGrabObject), "enemyRigidbody");
    private static readonly FieldInfo? EnemySpawned = AccessTools.Field(typeof(EnemyParent), "Spawned");
    private static readonly FieldInfo? EnemyBody = AccessTools.Field(typeof(EnemyParent), "Enemy");
    private static readonly FieldInfo? PlayerCollider = AccessTools.Field(typeof(PlayerAvatar), "playerCollider");
    private static readonly FieldInfo? PlayerCrouching = AccessTools.Field(typeof(PlayerAvatar), "isCrouching");
    private static CartCargoScaling? instance;
    private static FieldInfo? playerScaleOptions;
    private static FieldInfo? playerScaleSpeed;
    private static FieldInfo? playerScaleLocked;
    private static FieldInfo? scaleTransitioning;
    private static FieldInfo? playerScaleCoroutine;
    private readonly ManualLogSource logger;
    private readonly Dictionary<GameObject, int> scaled = new();
    private readonly Dictionary<GameObject, float> scaledAt = new();
    private readonly Dictionary<GameObject, int> desired = new();
    private readonly List<GameObject> leaving = new();
    private readonly List<EnemyHealth> enemies = new();
    private readonly HashSet<EnemyHealth> crushTargets = new();
    private readonly Dictionary<PlayerAvatar, (PhysGrabCart? Cart, float Started, bool Triggered)> crouching = new();
    private readonly Dictionary<PlayerAvatar, (int Percent, int? Health)> resizedPlayers = new();
    private readonly HashSet<PlayerAvatar> growOnNextCrouch = new();
    private readonly List<PlayerAvatar> trackedPlayers = new();
    private bool bindingAttempted;
    private bool reportedFailure;
    private float nextCheck;
    private MethodInfo? apply;
    private MethodInfo? rescale;
    private Func<GameObject, bool>? isScaled;
    private Action<GameObject>? restore;
    private Func<bool>? nativeSync;
    private Action<bool>? setNativeSync;
    private Func<bool>? allowDeadHeads;
    private Action<bool>? setAllowDeadHeads;
    private FieldInfo? scaleFactor;
    private object? options;
    private FieldInfo? ignoreBonk;

    internal CartCargoScaling(ConfigFile config, ManualLogSource logger)
    {
        this.logger = logger;
        Enabled = config.Bind("Vehicles", "ShrinkCartCargo", false, "Shrink cargo in hand carts using ScalerCore.");
        CrushEnemies = config.Bind("Vehicles", "CartCrushEnemies", false, "Kill enemies that enter a hand cart.");
        ValuableSizes = new[]
        {
            Bind("Tiny", "spawnTiny", true), Bind("Small", "spawnSmall", true), Bind("Medium", "spawnMedium", true),
            Bind("Big", "spawnBig", true), Bind("Wide", "spawnWide", true), Bind("Tall", "spawnTall", true),
            Bind("VeryTall", "spawnVeryTall", true)
        };
        Orbs = Bind("Orbs", "sceneItemsOrbs", true);
        MoneyBags = Bind("MoneyBags", "itemCartMoneyBags", true);
        Equipment = Bind("Equipment", "sceneItemsEquipment", true);
        CosmeticBoxes = Bind("CosmeticBoxes", "sceneItemsCosmetics", false);
        DeathHeads = Bind("DeathHeads", "itemCartDeathHeads", false, 50);
        Teammates = Bind("Teammates", "labelsTeammates", false, 50);
        TeammateGrowthPercent = config.Bind("CartShrink", "TeammatesGrowthPercent", 150,
            new ConfigDescription("Percent of original player size when enlarged.",
                new AcceptableValueRange<int>(MinimumGrowthPercent, MaximumGrowthPercent)));
        TeammateCrouchSeconds = config.Bind("CartShrink", "TeammatesCrouchSeconds", 2,
            new ConfigDescription("Seconds a player must crouch in the cart to change size.",
                new AcceptableValueRange<int>(1, MaximumCrouchSeconds)));
        TeammateRestoreOnDamage = config.Bind("CartShrink", "TeammatesRestoreOnDamage", true);
        SpecialCargo = new[] { Orbs, MoneyBags, Equipment, CosmeticBoxes, DeathHeads };

        (string Caption, ConfigEntry<bool> Enabled, ConfigEntry<int> Percent) Bind(string key, string caption,
            bool enabled, int percent = 40) =>
            (caption, config.Bind("CartShrink", key + "Enabled", enabled),
                config.Bind("CartShrink", key + "Percent", percent, new ConfigDescription("Percent of original size.",
                    new AcceptableValueRange<int>(MinimumPercent, MaximumPercent))));
    }

    internal ConfigEntry<bool> Enabled { get; }
    internal ConfigEntry<bool> CrushEnemies { get; }
    internal (string Caption, ConfigEntry<bool> Enabled, ConfigEntry<int> Percent)[] ValuableSizes { get; }
    internal (string Caption, ConfigEntry<bool> Enabled, ConfigEntry<int> Percent)[] SpecialCargo { get; }
    internal (string Caption, ConfigEntry<bool> Enabled, ConfigEntry<int> Percent) Teammates { get; }
    internal ConfigEntry<int> TeammateGrowthPercent { get; }
    internal ConfigEntry<int> TeammateCrouchSeconds { get; }
    internal ConfigEntry<bool> TeammateRestoreOnDamage { get; }
    private (string Caption, ConfigEntry<bool> Enabled, ConfigEntry<int> Percent) Orbs { get; }
    private (string Caption, ConfigEntry<bool> Enabled, ConfigEntry<int> Percent) MoneyBags { get; }
    private (string Caption, ConfigEntry<bool> Enabled, ConfigEntry<int> Percent) Equipment { get; }
    private (string Caption, ConfigEntry<bool> Enabled, ConfigEntry<int> Percent) CosmeticBoxes { get; }
    private (string Caption, ConfigEntry<bool> Enabled, ConfigEntry<int> Percent) DeathHeads { get; }
    internal static bool CanCrush => GrabEnemy != null && EnemySpawned != null && EnemyBody != null && EnemyControls.KillAvailable;

    internal bool Available
    {
        get
        {
            if (!bindingAttempted && Chainloader.PluginInfos.TryGetValue(ScalerCoreId, out var plugin) && plugin.Instance)
            {
                bindingAttempted = true;
                try
                {
                    var assembly = plugin.Instance.GetType().Assembly;
                    var manager = assembly.GetType("ScalerCore.ScaleManager", throwOnError: true)!;
                    var scaleOptions = assembly.GetType("ScalerCore.ScaleOptions", throwOnError: true)!;
                    var defaults = scaleOptions.GetProperty("Default")!.GetValue(null)!;
                    ignoreBonk = scaleOptions.GetField("IgnoreBonkExpand")
                        ?? throw new MissingFieldException(scaleOptions.FullName, "IgnoreBonkExpand");
                    scaleOptions.GetField("PreserveMass")!.SetValue(defaults, true);
                    scaleOptions.GetField("RejectExternalApply")!.SetValue(defaults, true);
                    scaleOptions.GetField("Speed")!.SetValue(defaults, CartScaleSpeed);
                    scaleOptions.GetField("RestoreSpeed")!.SetValue(defaults, CartScaleSpeed);
                    scaleOptions.GetField("SuppressImpactFlash")!.SetValue(defaults, true);
                    scaleOptions.GetField("SuppressCameraShake")!.SetValue(defaults, true);
                    scaleFactor = scaleOptions.GetField("Factor") ?? throw new MissingFieldException(scaleOptions.FullName, "Factor");
                    var deadHeads = manager.GetProperty("AllowDeadHeads")!;
                    allowDeadHeads = (Func<bool>)deadHeads.GetMethod!.CreateDelegate(typeof(Func<bool>));
                    setAllowDeadHeads = (Action<bool>)deadHeads.SetMethod!.CreateDelegate(typeof(Action<bool>));
                    var native = manager.GetProperty("NativeSync")!;
                    nativeSync = (Func<bool>)native.GetMethod!.CreateDelegate(typeof(Func<bool>));
                    setNativeSync = (Action<bool>)native.SetMethod!.CreateDelegate(typeof(Action<bool>));
                    restore = (Action<GameObject>)manager.GetMethod("ForceRestore", new[] { typeof(GameObject) })!
                        .CreateDelegate(typeof(Action<GameObject>));
                    isScaled = (Func<GameObject, bool>)manager.GetMethod("IsScaled", new[] { typeof(GameObject) })!
                        .CreateDelegate(typeof(Func<GameObject, bool>));
                    rescale = manager.GetMethod("ForceApply", new[] { typeof(GameObject), scaleOptions })
                        ?? throw new MissingMethodException(manager.FullName, "ForceApply");
                    options = defaults;
                    apply = manager.GetMethod("ApplyIfNotScaled", new[] { typeof(GameObject), scaleOptions })
                        ?? throw new MissingMethodException(manager.FullName, "ApplyIfNotScaled");
                    logger.LogInfo($"Cart cargo scaling connected to ScalerCore {plugin.Metadata.Version}.");
                }
                catch (Exception error)
                {
                    logger.LogWarning($"Cart cargo scaling could not connect to ScalerCore: {error.Message}");
                }
            }
            return apply != null;
        }
    }

    internal static bool CanConfigure => RoomControls.CurrentRoom == null || RoomControls.HostRoom != null
        || RoomAdmins.CanAdminRequest;

    private static bool IsAuthority => GameManager.instance && (!GameManager.Multiplayer()
        || (PhotonNetwork.InRoom && PhotonNetwork.IsMasterClient));

    internal void Install(Harmony harmony)
    {
        instance = this;
        try
        {
            var contact = AccessTools.Method(typeof(PhysGrabInCart), nameof(PhysGrabInCart.Add), new[] { typeof(PhysGrabObject) });
            if (contact != null)
                harmony.Patch(contact, postfix: new HarmonyMethod(typeof(CartCargoScaling), nameof(OnCartContact)));
        }
        catch (Exception error)
        {
            logger.LogWarning($"Could not observe native cart contact: {error.GetBaseException().Message}");
        }

        InstallPlayerAnimation(harmony);
    }

    private void InstallPlayerAnimation(Harmony harmony)
    {
        if (!Chainloader.PluginInfos.TryGetValue(ScalerCoreId, out var plugin) || !plugin.Instance)
            return;

        try
        {
            var assembly = plugin.Instance.GetType().Assembly;
            var controller = assembly.GetType("ScalerCore.ScaleController", throwOnError: true)!;
            var handler = assembly.GetType("ScalerCore.Handlers.PlayerHandler", throwOnError: true)!;
            var applyScale = AccessTools.DeclaredMethod(controller, "ApplyScale", new[] { typeof(Vector3) });
            var screenEffects = AccessTools.DeclaredMethod(handler, "PlayerShrinkScreenEffects", new[] { controller, typeof(bool) });
            playerScaleOptions = AccessTools.DeclaredField(controller, "_options");
            playerScaleSpeed = playerScaleOptions?.FieldType.GetField("Speed");
            playerScaleLocked = playerScaleOptions?.FieldType.GetField("RejectExternalApply");
            scaleTransitioning = AccessTools.DeclaredField(controller, "_transitioning");
            playerScaleCoroutine = AccessTools.DeclaredField(controller, "_playerBounceAnim");
            if (applyScale == null || screenEffects == null || playerScaleSpeed == null || playerScaleLocked == null
                || scaleTransitioning?.FieldType != typeof(bool) || playerScaleCoroutine?.FieldType != typeof(Coroutine))
                throw new MissingMemberException("ScalerCore player animation members");

            harmony.Patch(applyScale, postfix: new HarmonyMethod(typeof(CartCargoScaling), nameof(UseSmoothPlayerAnimation)));
            harmony.Patch(screenEffects, prefix: new HarmonyMethod(typeof(CartCargoScaling), nameof(ShowPlayerScaleEffects)));
            logger.LogInfo("Cart player scale animation connected to ScalerCore.");
        }
        catch (Exception error)
        {
            logger.LogWarning($"Could not customize ScalerCore cart player animation: {error.GetBaseException().Message}");
        }
    }

    private static bool IsCartScale(Component controller)
    {
        // These option values also travel with ScalerCore's scale RPC.
        var current = playerScaleOptions!.GetValue(controller);
        return playerScaleLocked!.GetValue(current) is true && playerScaleSpeed!.GetValue(current) is CartScaleSpeed;
    }

    private static bool ShowPlayerScaleEffects(Component __0) => !IsCartScale(__0);

    private static void UseSmoothPlayerAnimation(MonoBehaviour __instance, Vector3 __0,
        Transform ____t, Vector3 ____animScale, ref Coroutine ____playerBounceAnim)
    {
        if (____playerBounceAnim == null || !IsCartScale(__instance))
            return;

        __instance.StopCoroutine(____playerBounceAnim);
        ____playerBounceAnim = __instance.StartCoroutine(SmoothPlayerScale(__instance, ____t, ____animScale, __0));
    }

    private static IEnumerator SmoothPlayerScale(Component controller, Transform target, Vector3 from, Vector3 to)
    {
        float elapsed = 0f;
        while (target && elapsed < PlayerScaleSeconds)
        {
            float progress = Mathf.SmoothStep(0f, 1f, elapsed / PlayerScaleSeconds);
            target.localScale = Vector3.Lerp(from, to, progress);
            yield return null;
            elapsed += Time.deltaTime;
        }
        if (target)
            target.localScale = to;
        if (controller)
        {
            scaleTransitioning!.SetValue(controller, false);
            playerScaleCoroutine!.SetValue(controller, null);
        }
    }

    private static void OnCartContact(PhysGrabInCart __instance, PhysGrabObject __0)
    {
        if (instance is not { } rules || !rules.CrushEnemies.Value || !__0 || !rules.CanCrushNow)
            return;

        var cart = __instance.cart ? __instance.cart : __instance.GetComponentInParent<PhysGrabCart>();
        if (cart)
            rules.TryCrush(EnemyFromCartObject(__0), cart);
    }

    private bool CanCrushNow => CrushEnemies.Value && CanCrush && IsAuthority && RoundControls.CanEdit && SemiFunc.RunIsLevel();

    // 房主定期处理车厢内的货物、玩家缩放和怪物秒杀，离开适用场景时恢复缩放。
    internal void Refresh()
    {
        if (Time.unscaledTime < nextCheck || (!Enabled.Value && !CrushEnemies.Value && scaled.Count == 0
            && resizedPlayers.Count == 0 && crouching.Count == 0))
            return;

        nextCheck = Time.unscaledTime + 0.25f;
        if (!IsAuthority)
        {
            ForgetDestroyed();
            crouching.Clear();
            ForgetMissingPlayers();
            return;
        }

        if (!SceneItems.CanRead)
        {
            RestoreAll();
            RestorePlayers();
            return;
        }

        bool shrinking = Enabled.Value && Available;
        bool crush = CanCrushNow;
        if (!shrinking && !crush)
        {
            RestoreAll();
            RestorePlayers();
            return;
        }

        desired.Clear();
        crushTargets.Clear();
        enemies.Clear();
        float now = Time.unscaledTime;
        if (crush && EnemyDirector.instance)
            foreach (var parent in EnemyDirector.instance.enemiesSpawned)
                if (parent && EnemySpawned!.GetValue(parent) is true && EnemyBody!.GetValue(parent) is Enemy enemy
                    && enemy && enemy.TryGetComponent<EnemyHealth>(out var health))
                    enemies.Add(health);

        var carts = UnityEngine.Object.FindObjectsByType<PhysGrabCart>(FindObjectsSortMode.None);
        UpdatePlayers(carts, shrinking && Teammates.Enabled.Value);
        // 商店允许玩家用下蹲手势调节尺寸，商品仍由原版购买流程处理。
        if (SemiFunc.RunIsShop())
        {
            RestoreAll();
            return;
        }
        foreach (var cart in carts)
        {
            if (SceneItems.GetCartVolume(cart) is not { } volume)
                continue;

            if (shrinking)
                ReadCargo(cart, volume);

            if (!crush)
                continue;
            foreach (var item in SceneItems.ObjectsIn(cart))
                if (EnemyFromCartObject(item) is { } health && health && crushTargets.Add(health))
                    TryCrush(health, cart);
            foreach (var health in enemies)
            {
                if (!health || crushTargets.Contains(health))
                    continue;
                var enemy = health.GetComponent<Enemy>();
                var center = enemy && enemy.CenterTransform ? enemy.CenterTransform.position : health.transform.position;
                if (Contains(volume, center, 0.2f) && crushTargets.Add(health))
                    TryCrush(health, cart);
            }
        }

        leaving.Clear();
        // 缩放后的碰撞体会变小，不能再用重叠结果判断是否还在车里；用物品中心的稳定区域补回目标。
        if (shrinking)
            foreach (var (item, percent) in scaled)
                if (item && !desired.ContainsKey(item) && InsideAnyCart(carts, item)
                    && item.TryGetComponent<PhysGrabObject>(out var cargo) && TryGetCargoPercent(cargo, out int current)
                    && current == percent)
                    desired[item] = percent;
        foreach (var item in scaled.Keys)
            if (!item || !desired.ContainsKey(item))
                leaving.Add(item!);
        foreach (var item in leaving)
            Restore(item);
        leaving.Clear();

        if (!RoundControls.CanEdit)
            return;
        foreach (var (target, percent) in desired)
        {
            if (!target || (GameManager.Multiplayer()
                && (!target.TryGetComponent<PhotonView>(out var view) || view.ViewID == 0)))
                continue;
            bool active = isScaled!(target);
            bool owned = scaled.TryGetValue(target, out int applied);
            if (active && (!owned || applied == percent))
                continue;
            if (owned && applied == percent && now - scaledAt.GetValueOrDefault(target) < 0.5f)
                continue;
            bool deadHead = target.TryGetComponent<PlayerDeathHead>(out _);
            if (!deadHead && target.TryGetComponent<PhysGrabObject>(out var item)
                && SceneItems.MoveBlockReason(item, asCargo: true, allowHeld: true) != null)
                continue;
            if (ApplyScale(target, percent, active, deadHead))
            {
                scaled[target] = percent;
                scaledAt[target] = now;
                if (target.TryGetComponent<PhysGrabObject>(out var cargo) && SceneItems.IsHeld(cargo))
                    logger.LogDebug($"Cart cargo began scaling to {percent}% while held: {cargo.name}.");
            }
        }
    }

    private void ReadCargo(PhysGrabCart cart, Transform volume)
    {
        Vector3 localHalf = volume.localScale * 0.5f;
        // 车斗本身按实际旋转范围判断，任意碰撞体进入就缩小。
        Add(volume.position, localHalf, volume.rotation, filter: false);

        // 车口上方用世界正上方扩展；用物体根位置过滤，避免把车侧面的物品算进来。
        Vector3 topHalf = CartHalfExtents(volume);
        Vector3 topCenter = volume.position + Vector3.up * (CartTopMargin * 0.5f);
        topHalf.y += CartTopMargin * 0.5f;
        Add(topCenter, topHalf, Quaternion.identity, filter: true);

        void Add(Vector3 center, Vector3 halfSize, Quaternion rotation, bool filter)
        {
            foreach (var item in SceneItems.ObjectsInCartBox(cart, center, halfSize, rotation))
            {
                if (filter && !CartRegionContains(volume, item.transform.position))
                    continue;
                var target = item.gameObject;
                if (desired.ContainsKey(target) || !TryGetCargoPercent(item, out int percent))
                    continue;
                desired[target] = percent;
            }
        }
    }

    // 把旋转后的车口包围盒转成世界轴对齐范围，供向上扩展使用。
    private static Vector3 CartHalfExtents(Transform volume)
    {
        Vector3 local = volume.localScale * 0.5f;
        Vector3 right = volume.right;
        Vector3 up = volume.up;
        Vector3 forward = volume.forward;
        return new Vector3(
            Mathf.Abs(right.x) * local.x + Mathf.Abs(up.x) * local.y + Mathf.Abs(forward.x) * local.z,
            Mathf.Abs(right.y) * local.x + Mathf.Abs(up.y) * local.y + Mathf.Abs(forward.y) * local.z,
            Mathf.Abs(right.z) * local.x + Mathf.Abs(up.z) * local.y + Mathf.Abs(forward.z) * local.z);
    }

    // 车口上方留出较大余量，让盖在车上的大件也能触发；缩小后只要中心还在这个区域就保持。
    private static bool CartRegionContains(Transform volume, Vector3 point)
    {
        // 水平严格限制在车斗开口的局部范围内；垂直单独按世界正上方计算。
        Vector3 local = Quaternion.Inverse(volume.rotation) * (point - volume.position);
        Vector3 half = volume.localScale * 0.5f;
        float above = point.y - volume.position.y;
        return Mathf.Abs(local.x) <= half.x
            && Mathf.Abs(local.z) <= half.z
            && above >= -half.y - 0.3f
            && above <= half.y + CartTopMargin;
    }

    private static EnemyHealth? EnemyFromCartObject(PhysGrabObject item)
    {
        var body = GrabEnemy?.GetValue(item) as EnemyRigidbody;
        if (!body)
            body = item.GetComponentInParent<EnemyRigidbody>();
        if (body && body.enemy && body.enemy.TryGetComponent<EnemyHealth>(out var health))
            return health;
        return item.GetComponentInParent<EnemyHealth>();
    }

    private void TryCrush(EnemyHealth? health, PhysGrabCart cart)
    {
        try
        {
            if (EnemyControls.TryKill(health))
                logger.LogInfo($"Cart crushed {health!.name} in {cart.name}.");
        }
        catch (Exception error)
        {
            logger.LogWarning($"Cart crush failed: {error.GetBaseException().Message}");
        }
    }

    private void UpdatePlayers(PhysGrabCart[] carts, bool enabled)
    {
        if (!enabled)
        {
            RestorePlayers();
            return;
        }

        ForgetMissingPlayers();
        if (!GameDirector.instance)
            return;
        foreach (var player in SemiFunc.PlayerGetAll())
        {
            if (!player)
                continue;
            if (PlayerRoster.GetLife(player) != PlayerLife.Alive)
            {
                crouching.Remove(player);
                growOnNextCrouch.Remove(player);
                RestorePlayer(player);
                continue;
            }

            int? health = PlayerRoster.TryReadHealth(player)?.Current;
            bool hasSize = resizedPlayers.TryGetValue(player, out var state);
            bool isCrouching = PlayerController.instance && PlayerController.instance.playerAvatarScript == player
                ? PlayerController.instance.Crouching : PlayerCrouching?.GetValue(player) is true;
            if (hasSize && TeammateRestoreOnDamage.Value && health.HasValue && state.Health.HasValue && health < state.Health)
            {
                growOnNextCrouch.Remove(player);
                RestorePlayer(player);
                if (isCrouching)
                    crouching[player] = (null, 0, true);
                else
                    crouching.Remove(player);
                continue;
            }
            if (hasSize)
                resizedPlayers[player] = (state.Percent, health);

            if (!isCrouching || !RoundControls.CanEdit)
            {
                crouching.Remove(player);
                continue;
            }
            if (crouching.TryGetValue(player, out var gesture) && gesture.Triggered)
                continue;
            var feet = FeetPosition(player);
            PhysGrabCart? cart = null;
            foreach (var candidate in carts)
                if (SceneItems.GetCartVolume(candidate) is { } volume && Contains(volume, feet, 0.25f))
                {
                    cart = candidate;
                    break;
                }
            if (!cart)
            {
                crouching.Remove(player);
                continue;
            }

            float now = Time.time;
            if (gesture.Cart != cart)
                crouching[player] = (cart, now, false);
            else if (now - gesture.Started >= TeammateCrouchSeconds.Value)
            {
                crouching[player] = (cart, gesture.Started, true);
                if (hasSize)
                {
                    if (RestorePlayer(player) && state.Percent < 100)
                        growOnNextCrouch.Add(player);
                    continue;
                }

                int next = growOnNextCrouch.Contains(player) ? TeammateGrowthPercent.Value : Teammates.Percent.Value;
                if ((!GameManager.Multiplayer() || (player.photonView && player.photonView.ViewID != 0))
                    && ApplyScale(player.gameObject, next, active: false))
                {
                    resizedPlayers[player] = (next, health);
                    growOnNextCrouch.Remove(player);
                    logger.LogInfo($"Cart player scale set to {next}% for {player.name}.");
                }
            }
        }
    }

    private bool ApplyScale(GameObject target, int percent, bool active, bool deadHead = false) =>
        UseScalerCore(() =>
        {
            scaleFactor!.SetValue(options, percent / 100f);
            ignoreBonk!.SetValue(options, true);
            var args = new[] { target, options };
            // ApplyIfNotScaled 返回 true 表示已派发缩放 RPC；IsScaled 要等动画开始后才稳定。
            if (!active)
                return apply!.Invoke(null, args) is true;
            rescale!.Invoke(null, args);
            return isScaled!(target);
        }, deadHead);

    private bool RestorePlayer(PlayerAvatar player)
    {
        if (!resizedPlayers.ContainsKey(player) || !UseScalerCore(() =>
            {
                restore!(player.gameObject);
                return true;
            }))
            return false;

        resizedPlayers.Remove(player);
        logger.LogInfo($"Cart player size restored for {player.name}.");
        return true;
    }

    private void ForgetMissingPlayers()
    {
        growOnNextCrouch.RemoveWhere(player => !player);
        trackedPlayers.Clear();
        foreach (var player in resizedPlayers.Keys)
            if (!player)
                trackedPlayers.Add(player!);
        foreach (var player in trackedPlayers)
            resizedPlayers.Remove(player);
        trackedPlayers.Clear();
        foreach (var player in crouching.Keys)
            if (!player)
                trackedPlayers.Add(player!);
        foreach (var player in trackedPlayers)
            crouching.Remove(player);
        trackedPlayers.Clear();
    }

    private void RestorePlayers()
    {
        crouching.Clear();
        growOnNextCrouch.Clear();
        ForgetMissingPlayers();
        if (!IsAuthority)
            return;
        trackedPlayers.AddRange(resizedPlayers.Keys);
        foreach (var player in trackedPlayers)
            RestorePlayer(player);
        trackedPlayers.Clear();
    }

    internal void Reset()
    {
        RestoreAll();
        RestorePlayers();
    }

    internal void Uninstall()
    {
        try
        {
            Reset();
        }
        finally
        {
            if (instance == this)
                instance = null;
        }
    }

    private bool TryGetCargoPercent(PhysGrabObject item, out int percent)
    {
        percent = 0;
        if (item.dead || !item.isActiveAndEnabled)
            return false;
        if (item.TryGetComponent<PlayerDeathHead>(out _))
        {
            percent = DeathHeads.Percent.Value;
            return DeathHeads.Enabled.Value;
        }
        var rule = SceneItems.Classify(item, out _) switch
        {
            SceneItems.Kind.Orb => Orbs,
            SceneItems.Kind.CosmeticBox => CosmeticBoxes,
            SceneItems.Kind.Equipment => Equipment,
            SceneItems.Kind.Valuable when item.TryGetComponent<SurplusValuable>(out _) => MoneyBags,
            SceneItems.Kind.Valuable when item.TryGetComponent<ValuableObject>(out var valuable)
                && (uint)valuable.volumeType < (uint)ValuableSizes.Length => ValuableSizes[(int)valuable.volumeType],
            _ => default
        };
        if (rule.Enabled == null || !rule.Enabled.Value)
            return false;
        percent = rule.Percent.Value;
        return true;
    }

    private static bool Contains(Transform volume, Vector3 position, float verticalTolerance)
    {
        Vector3 offset = Quaternion.Inverse(volume.rotation) * (position - volume.position);
        Vector3 size = volume.localScale * 0.5f;
        return Mathf.Abs(offset.x) <= size.x && Mathf.Abs(offset.z) <= size.z
            && Mathf.Abs(offset.y) <= size.y + verticalTolerance;
    }

    private static bool InsideAnyCart(PhysGrabCart[] carts, GameObject item)
    {
        if (!item || !item.TryGetComponent<PhysGrabObject>(out var cargo))
            return false;
        if (carts.Length > 0 && cargo.TryGetComponent<PhysGrabObjectImpactDetector>(out var detector)
            && detector.inCart)
            return true;
        foreach (var cart in carts)
            if (cart && SceneItems.GetCartVolume(cart) is { } volume
                && CartRegionContains(volume, cargo.transform.position))
                return true;
        return false;
    }

    private static Vector3 FeetPosition(PlayerAvatar avatar)
    {
        if (PlayerCollider?.GetValue(avatar) is Collider collider && collider && collider.enabled)
        {
            Bounds bounds = collider.bounds;
            return new Vector3(bounds.center.x, bounds.min.y, bounds.center.z);
        }
        return avatar.playerTransform ? avatar.playerTransform.position : avatar.transform.position;
    }

    private void ForgetDestroyed()
    {
        leaving.Clear();
        foreach (var item in scaled.Keys)
            if (!item)
                leaving.Add(item!);
        foreach (var item in leaving)
        {
            scaled.Remove(item);
            scaledAt.Remove(item);
        }
        leaving.Clear();
    }

    internal void RestoreAll()
    {
        if (scaled.Count == 0 || !IsAuthority)
            return;
        leaving.Clear();
        leaving.AddRange(scaled.Keys);
        foreach (var item in leaving)
            Restore(item);
        leaving.Clear();
    }

    private void Restore(GameObject item)
    {
        if (!item || UseScalerCore(() =>
            {
                restore!(item);
                return true;
            }))
        {
            scaled.Remove(item!);
            scaledAt.Remove(item!);
        }
    }

    private bool UseScalerCore(Func<bool> action, bool deadHead = false)
    {
        // Keep the same network object and cart references on both entry and exit.
        bool previous = nativeSync!();
        bool previousDeadHeads = allowDeadHeads!();
        setNativeSync!(false);
        if (deadHead)
            setAllowDeadHeads!(true);
        try
        {
            return action();
        }
        catch (Exception error)
        {
            if (!reportedFailure)
            {
                reportedFailure = true;
                logger.LogWarning($"ScalerCore cart cargo operation failed: {error.GetBaseException().Message}");
            }
            return false;
        }
        finally
        {
            setNativeSync(previous);
            if (deadHead)
                setAllowDeadHeads!(previousDeadHeads);
        }
    }
}
