using System.Reflection;
using HarmonyLib;
using RoomTools.Features.Players;
using UnityEngine;

namespace RoomTools.Game;

internal sealed partial class PlayerAbilities
{
    private const float FlightSpeed = 6f;
    private const float SprintFlightSpeed = 12f;
    private static readonly FieldInfo? HurtFreeze = AccessTools.Field(typeof(PlayerHealth), "hurtFreeze");
    private static readonly FieldInfo? HurtFreezeTimer = AccessTools.Field(typeof(PlayerHealth), "hurtFreezeTimer");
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
    internal bool IsFlying => flying;
    internal bool CanFly => instance == this && SceneItems.CanRead
        && PlayerController.instance && PlayerController.instance.isActiveAndEnabled
        && PlayerController.instance.rb && PlayerController.instance.playerAvatarScript;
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
    // 初始化本地飞行刚体接管和飞行专用补丁。
    private void InstallFlight(Harmony harmony)
    {
        isTumbling = AccessTools.FieldRefAccess<PlayerAvatar, bool>("isTumbling");
        tumble = AccessTools.FieldRefAccess<PlayerAvatar, PlayerTumble>("tumble");
        tumbleActive = AccessTools.FieldRefAccess<PlayerTumble, bool>("isTumbling");
        harmony.PatchAll(typeof(Movement));
        harmony.PatchAll(typeof(StandingFlight));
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

}
