using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using RoomTools.Features.Players;
using UnityEngine;

namespace RoomTools.Game;

internal sealed class PlayerAbilities
{
    private const float FlightSpeed = 6f;
    private const float SprintFlightSpeed = 12f;
    private const float FlightRecoveryTimeout = 3f;
    private static PlayerAbilities? instance;
    private AccessTools.FieldRef<PlayerAvatar, bool> isTumbling = null!;
    private AccessTools.FieldRef<PlayerAvatar, PlayerTumble> tumble = null!;
    private PlayerController? flying;
    private PlayerController? recovering;
    private float recoveryDeadline;
    private Rigidbody? flightBody;
    private bool previousCollisions;
    private Vector3 lastClearPosition;
    private int flightTerrain;
    private bool flightInput;

    internal PlayerAbilities(ConfigFile config)
    {
        Stamina = config.Bind("PlayerAbilities", "UnlimitedStamina", false);
        Invincible = config.Bind("PlayerAbilities", "Invincible", false);
        var defaultFlightKey = new KeyboardShortcut(KeyCode.H);
        FlightShortcut = config.Bind("Input", "ToggleFlight", defaultFlightKey);
        var flightDefaultUpdated = config.Bind("Input", "FlightDefaultUpdated", false,
            "Tracks migration to the H flight shortcut.");
        if (!flightDefaultUpdated.Value)
        {
            if (FlightShortcut.Value.Equals(new KeyboardShortcut(KeyCode.F8)))
                FlightShortcut.Value = defaultFlightKey;
            flightDefaultUpdated.Value = true;
        }
    }

    internal ConfigEntry<bool> Stamina { get; }
    internal ConfigEntry<bool> Invincible { get; }
    internal ConfigEntry<KeyboardShortcut> FlightShortcut { get; }
    internal bool CanConfigure => instance == this;
    internal bool IsFlying => flying;
    internal bool IsRecoveringForFlight => recovering;
    internal bool FlightRequested => IsFlying || IsRecoveringForFlight;
    internal bool CanFly => instance == this && SceneItems.CanRead
        && GameDirector.instance && GameDirector.instance.currentState == GameDirector.gameState.Main
        && PlayerController.instance && PlayerController.instance.rb
        && PlayerRoster.GetLife(PlayerController.instance.playerAvatarScript) == PlayerLife.Alive
        && !ItemVehicle.GetVehicleForPlayer(PlayerController.instance.playerAvatarScript);
    private bool ReadyToFly => CanFly && !PlayerController.instance.rb.isKinematic
        && !isTumbling(PlayerController.instance.playerAvatarScript);

    internal void Install(Harmony harmony)
    {
        isTumbling = AccessTools.FieldRefAccess<PlayerAvatar, bool>("isTumbling");
        tumble = AccessTools.FieldRefAccess<PlayerAvatar, PlayerTumble>("tumble");
        harmony.PatchAll(typeof(Movement));
        harmony.PatchAll(typeof(Damage));
        harmony.PatchAll(typeof(DirectDeath));
        harmony.PatchAll(typeof(Tumble));
        instance = this;
    }

    internal void Refresh(bool canReadInput)
    {
        if (instance != this)
            return;
        flightInput = canReadInput;
        if (flying && (flying != PlayerController.instance || !ReadyToFly || flightBody != flying.rb))
            StopFlight();
        if (!recovering)
            return;
        if (recovering != PlayerController.instance || !CanFly || Time.unscaledTime >= recoveryDeadline)
            recovering = null;
        else if (ReadyToFly)
            StartFlight();
    }

    internal bool ToggleFlight()
    {
        if (FlightRequested)
        {
            StopFlight();
            return true;
        }
        if (!CanFly)
            return false;
        if (ReadyToFly)
        {
            StartFlight();
            return true;
        }

        var controller = PlayerController.instance;
        var avatar = controller.playerAvatarScript;
        if (isTumbling(avatar))
        {
            var recovery = tumble(avatar);
            if (!recovery)
                return false;
            if (SemiFunc.IsMasterClientOrSingleplayer())
                recovery.TumbleSet(false, false, false);
            else
                recovery.TumbleRequest(false, false);
        }
        recovering = controller;
        recoveryDeadline = Time.unscaledTime + FlightRecoveryTimeout;
        if (ReadyToFly)
            StartFlight();
        return true;
    }

    private void StartFlight()
    {
        recovering = null;
        flying = PlayerController.instance;
        flightBody = flying.rb;
        lastClearPosition = flightBody.position;
        previousCollisions = flightBody.detectCollisions;
        flightTerrain = LayerMask.GetMask("Default", "StaticGrabObject", "PhysGrabObjectHinge");
        flightBody.detectCollisions = false;
    }

    internal void StopFlight()
    {
        recovering = null;
        if (flightBody)
        {
            if (!flightBody.isKinematic)
            {
                if (previousCollisions && !FlightPositionClear(flightBody.position))
                    flightBody.position = lastClearPosition;
                flightBody.linearVelocity = Vector3.zero;
            }
            flightBody.detectCollisions = previousCollisions;
        }
        flying = null;
        flightBody = null;
    }

    internal void Dispose()
    {
        StopFlight();
        if (instance == this)
            instance = null;
    }

    private bool Protects(PlayerAvatar avatar) => avatar && SceneItems.CanRead && PlayerController.instance
        && avatar == PlayerController.instance.playerAvatarScript
        && (flying == PlayerController.instance || Invincible.Value);

    private bool FlightPositionClear(Vector3 feet) =>
        !Physics.CheckCapsule(feet + Vector3.up * 0.32f, feet + Vector3.up * 1.1f, 0.3f,
            flightTerrain, QueryTriggerInteraction.Ignore);

    [HarmonyPatch(typeof(PlayerController), "FixedUpdate")]
    private static class Movement
    {
        private static void Prefix(PlayerController __instance, out bool __state)
        {
            __state = __instance.DebugEnergy;
            if (instance is not { } rules || !rules.Stamina.Value
                || __instance != PlayerController.instance || !GameDirector.instance
                || GameDirector.instance.currentState != GameDirector.gameState.Main
                || PlayerRoster.GetLife(__instance.playerAvatarScript) != PlayerLife.Alive)
                return;
            __instance.DebugEnergy = true;
            __instance.EnergyCurrent = __instance.EnergyStart;
        }

        private static void Postfix(PlayerController __instance, ref Vector3 ___VelocityImpulse)
        {
            if (instance is not { } rules || rules.flying != __instance || !rules.ReadyToFly || rules.flightBody != __instance.rb)
                return;

            Vector3 direction = Vector3.zero;
            float speed = FlightSpeed;
            if (rules.flightInput)
            {
                var camera = SemiFunc.MainCamera();
                var movement = SemiFunc.InputMovement();
                var view = camera ? camera.transform.rotation : Quaternion.identity;
                float height = (SemiFunc.InputHold(InputKey.Jump) ? 1f : 0f) - (SemiFunc.InputHold(InputKey.Crouch) ? 1f : 0f);
                direction = Vector3.ClampMagnitude(view * new Vector3(movement.x, 0f, movement.y) + Vector3.up * height, 1f);
                if (SemiFunc.InputHold(InputKey.Sprint))
                    speed = SprintFlightSpeed;
            }
            var body = __instance.rb;
            if (rules.FlightPositionClear(body.position))
                rules.lastClearPosition = body.position;
            var step = Time.fixedDeltaTime;
            body.AddForce(-body.GetAccumulatedForce(step), ForceMode.Force);
            body.linearVelocity = direction * speed - (body.useGravity ? Physics.gravity * step : Vector3.zero);
            ___VelocityImpulse = Vector3.zero;
        }

        private static void Finalizer(PlayerController __instance, bool __state) => __instance.DebugEnergy = __state;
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
        private static bool Prefix(bool __0, PlayerAvatar ___playerAvatar) => !__0
            || instance is not { } rules || !rules.flying || rules.flying.playerAvatarScript != ___playerAvatar;
    }
}
