using System.Reflection;
using HarmonyLib;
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
    private bool flightInput;
    private float nextHealthRestore;
    internal bool IsFlying => flying;
    internal bool CanFly => instance == this && SceneItems.CanRead
        && PlayerController.instance && PlayerController.instance.isActiveAndEnabled
        && PlayerController.instance.rb && PlayerController.instance.playerAvatarScript;
    internal void Refresh(bool canReadInput)
    {
        if (instance != this)
            return;
        flightInput = canReadInput;
        if (flying && (!FlightEnabledValue || flying != PlayerController.instance || !CanFly))
            StopFlight();
    }

    // 开关开启后才允许用快捷键进入飞行；进入时当帧请求解除倒地并接管本地刚体，再次触发时恢复原来的物理设置。
    internal bool ToggleFlight()
    {
        if (IsFlying)
        {
            StopFlight();
            return true;
        }
        if (!FlightEnabledValue || !CanFly)
            return false;
        flying = PlayerController.instance;
        var avatar = flying.playerAvatarScript;
        if (ItemVehicle.GetVehicleForPlayer(avatar) && avatar.physGrabber)
            avatar.physGrabber.ReleaseObject(-1, 0f);
        StandForFlight(flying, starting: true);
        ClearNegativeEffects(tumble(avatar), avatar);
        UseFlightBody(flying.rb);
        return true;
    }
    // 飞行开始时清掉本地控制状态；客机不等待主机回包，避免负面状态在本帧继续接管身体。
    private void ClearNegativeEffects(PlayerTumble? current, PlayerAvatar avatar)
    {
        if (!avatar)
            return;
        if (avatar && avatar.playerHealth)
        {
            HurtFreeze?.SetValue(avatar.playerHealth, false);
            HurtFreezeTimer?.SetValue(avatar.playerHealth, 0f);
        }
        if (!current)
            return;
        tumbleActive(current) = false;
        isTumbling(avatar!) = false;
        current.TumbleOverride(false);
        current.TumbleOverrideTime(0f);
        current.TumbleStunTime(0f);
        if (SemiFunc.IsMasterClientOrSingleplayer())
            current.TumbleSet(false, false, true);
        else
            current.TumbleRequest(false, false);
    }

    // 碰撞可能直接改写原版倒地字段，更新后再收一次，保证无僵直不会被撞倒。
    private void KeepStanding(PlayerAvatar avatar)
    {
        if (!IsStaggerImmune(avatar))
            return;
        var current = tumble(avatar);
        bool wasTumbling = current && tumbleActive(current);
        if (wasTumbling)
            tumbleActive(current!) = false;
        isTumbling(avatar) = false;
        if (avatar.playerHealth)
        {
            HurtFreeze?.SetValue(avatar.playerHealth, false);
            HurtFreezeTimer?.SetValue(avatar.playerHealth, 0f);
        }
        if (wasTumbling && PlayerController.instance && PlayerController.instance.playerAvatarScript == avatar)
        {
            PlayerController.instance.Crawling = false;
            PlayerController.instance.Crouching = false;
            PlayerController.instance.ChangeState();
        }
    }

    // 无敌或飞行只维持本机当前生命，不复活死亡角色，也不走房间救援入口。
    private void RestoreHealth(PlayerAvatar avatar)
    {
        if (!MaintainsHealth || avatar != PlayerAvatar.instance || PlayerRoster.GetLife(avatar) != PlayerLife.Alive
            || Time.unscaledTime < nextHealthRestore
            || PlayerRoster.TryReadHealth(avatar) is not { } health
            || health.Current <= 0 || health.Current >= health.Max)
            return;
        nextHealthRestore = Time.unscaledTime + 0.25f;
        avatar.playerHealth.HealOther(health.Max - health.Current, true);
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
        previousCollisions = body.detectCollisions;
        body.detectCollisions = false;
    }

    private void RestoreFlightBody()
    {
        if (flightBody)
        {
            if (!flightBody.isKinematic)
                flightBody.linearVelocity = Vector3.zero;
            flightBody.detectCollisions = previousCollisions;
            Physics.SyncTransforms();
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
            if (instance is not { } rules || !rules.MaintainsStamina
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
            if (instance is not { } rules)
                return;
            if (rules.flying && rules.flying.playerAvatarScript == __instance)
                rules.StandForFlight(rules.flying, starting: false);
            rules.KeepStanding(__instance);
            rules.RestoreHealth(__instance);
        }
    }

}
