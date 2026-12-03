using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using Photon.Pun;
using RoomTools.Features.Players;
using UnityEngine;

namespace RoomTools.Game;

internal sealed class PlayerAbilities
{
    private const float FlightSpeed = 6f;
    private const float SprintFlightSpeed = 12f;
    private static readonly FieldInfo? HurtFreeze = AccessTools.Field(typeof(PlayerHealth), "hurtFreeze");
    private static readonly FieldInfo? HurtFreezeTimer = AccessTools.Field(typeof(PlayerHealth), "hurtFreezeTimer");
    private static PlayerAbilities? instance;
    private readonly PlayerAbilitySync sync;
    private AccessTools.FieldRef<PlayerAvatar, bool> isTumbling = null!;
    private AccessTools.FieldRef<PlayerAvatar, PlayerTumble> tumble = null!;
    private AccessTools.FieldRef<PlayerTumble, bool> tumbleActive = null!;
    private PlayerTumble? standRequested;
    private PlayerController? flying;
    private Rigidbody? flightBody;
    private bool previousCollisions;
    private Vector3 lastClearPosition;
    private int flightTerrain;
    private bool flightInput;

    internal PlayerAbilities(ConfigFile config)
    {
        Stamina = config.Bind("PlayerAbilities", "UnlimitedStamina", false);
        Invincible = config.Bind("PlayerAbilities", "Invincible", false);
        NoStagger = config.Bind("PlayerAbilities", "NoStagger", false);
        FlightShortcut = config.Bind("Input", "ToggleFlight", new KeyboardShortcut(KeyCode.H));
        sync = new PlayerAbilitySync(Stamina, Invincible, NoStagger);
    }

    private ConfigEntry<bool> Stamina { get; }
    private ConfigEntry<bool> Invincible { get; }
    private ConfigEntry<bool> NoStagger { get; }
    internal bool NoStaggerValue => NoStagger.Value;
    internal bool SetNoStagger(bool enabled)
    {
        if (!CanConfigure)
            return false;
        NoStagger.Value = enabled;
        return true;
    }
    internal ConfigEntry<KeyboardShortcut> FlightShortcut { get; }
    internal bool CanConfigure => instance == this;
    internal bool StaminaAssigned => sync.Stamina.HasValue;
    internal bool InvincibleAssigned => sync.Invincible.HasValue;
    private bool HasUnlimitedStamina => sync.Stamina ?? Stamina.Value;
    private bool HasInvincibility => sync.Invincible ?? Invincible.Value;
    internal bool IsFlying => flying;
    internal bool CanFly => instance == this && SceneItems.CanRead
        && PlayerController.instance && PlayerController.instance.isActiveAndEnabled
        && PlayerController.instance.rb && PlayerController.instance.playerAvatarScript;

    internal static bool IsLocal(PlayerSummary selected) => RoomControls.CurrentRoom == null
        ? selected.ActorNumber == 0 : selected.ActorNumber == PhotonNetwork.LocalPlayer?.ActorNumber;
    internal bool? HasRoomTools(PlayerSummary selected) =>
        IsLocal(selected) ? true : RoomControls.HostRoom != null ? sync.HasPeer(selected.ActorNumber) : null;

    internal static bool StaggerImmune(PlayerAvatar avatar) => instance?.IsStaggerImmune(avatar) == true;

    internal (bool Stamina, bool Invincible)? Read(PlayerSummary selected) => IsLocal(selected)
        ? (HasUnlimitedStamina, HasInvincibility) : sync.Read(selected);

    // 本机设置保存为偏好，房主给队友设置的值随当前房间同步。
    internal bool Set(PlayerSummary selected, bool isStamina, bool enabled)
    {
        if (!CanConfigure)
            return false;
        if (!IsLocal(selected))
            return sync.Set(selected, isStamina, enabled);
        if (isStamina ? StaminaAssigned : InvincibleAssigned)
            return false;
        (isStamina ? Stamina : Invincible).Value = enabled;
        return true;
    }

    internal void Install(Harmony harmony)
    {
        isTumbling = AccessTools.FieldRefAccess<PlayerAvatar, bool>("isTumbling");
        tumble = AccessTools.FieldRefAccess<PlayerAvatar, PlayerTumble>("tumble");
        tumbleActive = AccessTools.FieldRefAccess<PlayerTumble, bool>("isTumbling");
        harmony.PatchAll(typeof(Movement));
        harmony.PatchAll(typeof(StandingFlight));
        harmony.PatchAll(typeof(Damage));
        harmony.PatchAll(typeof(DirectDeath));
        harmony.PatchAll(typeof(Tumble));
        harmony.PatchAll(typeof(CarriedTumbleGuard));
        harmony.PatchAll(typeof(NoStaggerTumbleSet));
        harmony.PatchAll(typeof(NoStaggerTumbleForce));
        harmony.PatchAll(typeof(NoStaggerTumbleTorque));
        harmony.PatchAll(typeof(NoStaggerGrab));
        harmony.PatchAll(typeof(NoStaggerHurtFreeze));
        harmony.PatchAll(typeof(NoStaggerTumbleStun));
        harmony.PatchAll(typeof(NoStaggerTumbleOverride));
        harmony.PatchAll(typeof(NoStaggerTumbleOverrideTime));
        sync.Install();
        instance = this;
    }

    internal void RefreshRoom(float now) => sync.Refresh(now);

    internal void Refresh(bool canReadInput)
    {
        if (instance != this)
            return;
        flightInput = canReadInput;
        if (flying && (flying != PlayerController.instance || !CanFly))
            StopFlight();
    }

    // 进入飞行时当帧请求解除倒地并接管本地刚体，再次触发时恢复原来的物理设置。
    internal bool ToggleFlight()
    {
        if (IsFlying)
        {
            StopFlight();
            return true;
        }
        if (!CanFly)
            return false;
        flying = PlayerController.instance;
        flightTerrain = LayerMask.GetMask("Default", "StaticGrabObject", "PhysGrabObjectHinge");
        var avatar = flying.playerAvatarScript;
        if (ItemVehicle.GetVehicleForPlayer(avatar) && avatar.physGrabber)
            avatar.physGrabber.ReleaseObject(-1, 0f);
        StandForFlight(flying, starting: true);
        ClearNegativeEffects(tumble(avatar), avatar);
        UseFlightBody(flying.rb);
        return true;
    }

    // 飞行和无僵直共用控制免疫判断；飞行开启时还要清掉已经挂上的冻结和硬直。
    internal bool IsStaggerImmune(PlayerAvatar avatar) => avatar
        && (avatar == PlayerAvatar.instance
            ? NoStagger.Value || (flying && flying.playerAvatarScript == avatar)
            : sync.NoStaggerFor(avatar));

    private static void ClearNegativeEffects(PlayerTumble? current, PlayerAvatar avatar)
    {
        if (avatar && avatar.playerHealth)
        {
            HurtFreeze?.SetValue(avatar.playerHealth, false);
            HurtFreezeTimer?.SetValue(avatar.playerHealth, 0f);
        }
        if (!current)
            return;
        current.TumbleOverrideTime(0f);
        if (SemiFunc.IsMasterClientOrSingleplayer())
            current.TumbleSet(false, false, true);
        else
            current.TumbleRequest(false, false);
    }

    private void StandForFlight(PlayerController controller, bool starting)
    {
        var avatar = controller.playerAvatarScript;
        var current = tumble(avatar);
        if (!current || !tumbleActive(current))
        {
            standRequested = null;
            return;
        }

        if (current != standRequested)
        {
            if (starting)
                controller.rb.position = current.transform.position - Vector3.up * 0.3f;
            controller.Crawling = false;
            controller.Crouching = false;
            controller.ChangeState();
            standRequested = current;
            if (SemiFunc.IsMasterClientOrSingleplayer())
                current.TumbleSet(false, false, false);
            else
                current.TumbleRequest(false, false);
        }

        // The avatar is controlled locally while the host confirms the recovery.
        isTumbling(avatar) = false;
    }

    private void UseFlightBody(Rigidbody body)
    {
        if (flightBody == body)
            return;
        RestoreFlightBody();
        flightBody = body;
        lastClearPosition = body.position;
        previousCollisions = body.detectCollisions;
        body.detectCollisions = false;
    }

    private void RestoreFlightBody()
    {
        if (flightBody)
        {
            if (previousCollisions && !FlightPositionClear(flightBody))
                flightBody.position = lastClearPosition;
            if (!flightBody.isKinematic)
                flightBody.linearVelocity = Vector3.zero;
            flightBody.detectCollisions = previousCollisions;
        }
        flightBody = null;
    }

    internal void StopFlight()
    {
        RestoreFlightBody();
        if (flying && flying.playerAvatarScript && standRequested && tumbleActive(standRequested))
            isTumbling(flying.playerAvatarScript) = true;
        standRequested = null;
        flying = null;
    }

    internal void Dispose()
    {
        StopFlight();
        sync.Dispose();
        if (instance == this)
            instance = null;
    }

    private bool Protects(PlayerAvatar avatar) => avatar && SceneItems.CanRead && PlayerController.instance
        && avatar == PlayerController.instance.playerAvatarScript
        && (flying == PlayerController.instance || HasInvincibility);

    private bool FlightPositionClear(Rigidbody body)
    {
        var feet = body.position;
        return !Physics.CheckCapsule(feet + Vector3.up * 0.32f, feet + Vector3.up * 1.1f, 0.3f,
            flightTerrain, QueryTriggerInteraction.Ignore);
    }

    private void MoveFlightBody(Rigidbody body)
    {
        UseFlightBody(body);
        Vector3 direction = Vector3.zero;
        float speed = FlightSpeed;
        var input = InputManager.instance;
        if (flightInput && input)
        {
            var camera = SemiFunc.MainCamera();
            var movement = new Vector3(input.GetMovementX(true), 0f, input.GetMovementY(true));
            var view = camera ? camera.transform.rotation : Quaternion.identity;
            float height = (input.KeyHold(InputKey.Jump, true) ? 1f : 0f)
                - (input.KeyHold(InputKey.Crouch, true) ? 1f : 0f);
            direction = Vector3.ClampMagnitude(view * movement + Vector3.up * height, 1f);
            if (input.KeyHold(InputKey.Sprint, true))
                speed = SprintFlightSpeed;
        }
        if (FlightPositionClear(body))
            lastClearPosition = body.position;

        var step = Time.fixedDeltaTime;
        var velocity = direction * speed;
        if (body.isKinematic)
        {
            body.MovePosition(body.position + velocity * step);
            return;
        }
        body.AddForce(-body.GetAccumulatedForce(step), ForceMode.Force);
        body.linearVelocity = velocity - (body.useGravity ? Physics.gravity * step : Vector3.zero);
    }

    [HarmonyPatch(typeof(PlayerController), "FixedUpdate")]
    private static class Movement
    {
        private static void Prefix(PlayerController __instance, out bool __state)
        {
            __state = __instance.DebugEnergy;
            if (instance is not { } rules || !rules.HasUnlimitedStamina
                || __instance != PlayerController.instance || !GameDirector.instance
                || GameDirector.instance.currentState != GameDirector.gameState.Main
                || PlayerRoster.GetLife(__instance.playerAvatarScript) != PlayerLife.Alive)
                return;
            __instance.DebugEnergy = true;
            __instance.EnergyCurrent = __instance.EnergyStart;
        }

        private static void Postfix(PlayerController __instance, ref Vector3 ___VelocityImpulse)
        {
            if (instance is not { } rules || rules.flying != __instance || !__instance.rb || !__instance.playerAvatarScript)
                return;
            rules.MoveFlightBody(__instance.rb);
            ___VelocityImpulse = Vector3.zero;
        }

        private static void Finalizer(PlayerController __instance, bool __state) => __instance.DebugEnergy = __state;
    }

    [HarmonyPatch(typeof(PlayerAvatar), "Update")]
    private static class StandingFlight
    {
        private static void Postfix(PlayerAvatar __instance)
        {
            if (instance is { } rules && rules.flying && rules.flying.playerAvatarScript == __instance)
                rules.StandForFlight(rules.flying, starting: false);
        }
    }

    [HarmonyPatch(typeof(PlayerHealth), nameof(PlayerHealth.Hurt))]
    private static class Damage
    {
        private static bool Prefix(PlayerAvatar ___playerAvatar) => instance?.Protects(___playerAvatar) != true;
    }

    [HarmonyPatch(typeof(PlayerAvatar), nameof(PlayerAvatar.PlayerDeath))]
    private static class DirectDeath
    {
        private static bool Prefix(PlayerAvatar __instance) => instance?.Protects(__instance) != true;
    }

    [HarmonyPatch(typeof(PlayerTumble), "TumbleRequest")]
    private static class Tumble
    {
        private static bool Prefix(bool __0, bool __1, PlayerAvatar ___playerAvatar)
        {
            if (!__0 || instance is not { } rules || ___playerAvatar != PlayerAvatar.instance)
                return true;
            if (rules.flying && rules.flying.playerAvatarScript == ___playerAvatar)
                return false;
            // 玩家自己的主动翻滚保留；强制击倒/翻滚由无僵直拦截。
            return rules.NoStagger.Value != true || __1;
        }
    }

    [HarmonyPatch(typeof(PlayerTumble), nameof(PlayerTumble.TumbleRequest))]
    private static class CarriedTumbleGuard
    {
        // 被 CarryFriend 背起时保留倒地状态，避免乘客自行站起或跳跃脱离。
        private static bool Prefix(bool __0, PlayerTumble __instance) =>
            __0 || !CarryFriendSettings.IsPassenger(__instance);
    }

    [HarmonyPatch(typeof(PlayerTumble), nameof(PlayerTumble.TumbleSet))]
    private static class NoStaggerTumbleSet
    {
        private static bool Prefix(bool __0, PlayerTumble __instance) => !__0
            || !Immune(__instance);
    }

    [HarmonyPatch(typeof(PlayerTumble), nameof(PlayerTumble.TumbleForce))]
    private static class NoStaggerTumbleForce
    {
        private static bool Prefix(PlayerTumble __instance) => !Immune(__instance);
    }

    [HarmonyPatch(typeof(PlayerTumble), nameof(PlayerTumble.TumbleTorque))]
    private static class NoStaggerTumbleTorque
    {
        private static bool Prefix(PlayerTumble __instance) => !Immune(__instance);
    }

    [HarmonyPatch(typeof(PhysGrabObject), nameof(PhysGrabObject.GrabStarted))]
    private static class NoStaggerGrab
    {
        private static bool Prefix(PhysGrabObject __instance)
        {
            var tumble = __instance.GetComponent<PlayerTumble>();
            return !tumble || !Immune(tumble);
        }
    }

    private static bool Immune(PlayerTumble tumble) =>
        tumble && tumble.playerAvatar && instance?.IsStaggerImmune(tumble.playerAvatar) == true;

    [HarmonyPatch(typeof(PlayerHealth), nameof(PlayerHealth.HurtFreezeOverride))]
    private static class NoStaggerHurtFreeze
    {
        private static bool Prefix(PlayerHealth __instance) =>
            instance?.IsStaggerImmune(__instance.GetComponentInParent<PlayerAvatar>()) != true;
    }

    [HarmonyPatch(typeof(PlayerTumble), nameof(PlayerTumble.TumbleStunTime))]
    private static class NoStaggerTumbleStun
    {
        private static bool Prefix(PlayerTumble __instance) => !Immune(__instance);
    }

    [HarmonyPatch(typeof(PlayerTumble), nameof(PlayerTumble.TumbleOverride))]
    private static class NoStaggerTumbleOverride
    {
        private static bool Prefix(bool __0, PlayerTumble __instance) => !__0 || !Immune(__instance);
    }

    [HarmonyPatch(typeof(PlayerTumble), nameof(PlayerTumble.TumbleOverrideTime))]
    private static class NoStaggerTumbleOverrideTime
    {
        private static bool Prefix(float __0, PlayerTumble __instance) => __0 <= 0f || !Immune(__instance);
    }
}
