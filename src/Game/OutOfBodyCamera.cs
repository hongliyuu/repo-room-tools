using System;
using BepInEx.Configuration;
using HarmonyLib;
using RoomTools.Features.Players;
using UnityEngine;

namespace RoomTools.Game;

internal sealed class OutOfBodyCamera
{
    private const float MoveSpeed = 6f;
    private const float SprintSpeed = 12f;
    private const float LookScaleMouse = 2f;
    private const float LookScaleGamepad = 100f;

    private static OutOfBodyCamera? instance;
    private static readonly AccessTools.FieldRef<PlayerAvatar, PlayerVoiceChat> VoiceChat =
        AccessTools.FieldRefAccess<PlayerAvatar, PlayerVoiceChat>("voiceChat");
    private static AccessTools.FieldRef<CameraPosition, float> overrideTimer = null!;

    private Vector3 aimLocalPosition;
    private Quaternion aimLocalRotation;
    private Quaternion cameraRotation;
    private bool inputAllowed;
    private Vector3 bodyPosition;
    private Quaternion bodyRotation;
    private bool bodyKinematic;
    private bool bodyGravity;
    private Rigidbody? body;
    private Vector3 voiceLocalPosition;
    private bool voiceMoved;
    private Vector3 position;
    private float yaw;
    private float pitch;

    internal OutOfBodyCamera(ConfigFile config)
    {
        Enabled = config.Bind("OutOfBody", "Enabled", false, "Enable the out-of-body camera while alive.");
        VoiceFollow = config.Bind("OutOfBody", "VoiceFollow", false,
            "Move voice chat to the out-of-body camera while active.");
        Shortcut = config.Bind("Input", "ToggleOutOfBody", new KeyboardShortcut(KeyCode.G));
    }

    internal ConfigEntry<bool> Enabled { get; }
    internal ConfigEntry<bool> VoiceFollow { get; }
    internal ConfigEntry<KeyboardShortcut> Shortcut { get; }
    internal bool Active { get; private set; }
    internal bool Available => instance == this
        && (RoomControls.CurrentRoom == null || RoomControls.HostRoom != null);

    internal void Install(Harmony harmony)
    {
        harmony.Patch(AccessTools.DeclaredMethod(typeof(CameraAim), "Update"),
            prefix: new HarmonyMethod(typeof(OutOfBodyCamera), nameof(BeforeAimUpdate)));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(PlayerLocalCamera), "LateUpdate"),
            postfix: new HarmonyMethod(typeof(OutOfBodyCamera), nameof(AfterLocalCamera)));
        overrideTimer = AccessTools.FieldRefAccess<CameraPosition, float>("overridePositionTimer");
        instance = this;
    }

    internal void Uninstall()
    {
        Reset();
        if (instance == this)
            instance = null;
    }

    internal void Reset()
    {
        if (Active)
            Stop();
    }

    internal bool Toggle()
    {
        if (!Available || !Enabled.Value || !CanUse)
            return false;
        if (Active)
            Stop();
        else
            Start();
        return true;
    }

    // 只负责退出：死亡、切关或失去权限时立即把相机和语音还给本体；打开面板只冻结输入。
    internal void Refresh(bool canReadInput)
    {
        inputAllowed = canReadInput;
        if (Active && (!Enabled.Value || !CanUse))
            Stop();
    }

    private bool CanUse
    {
        get
        {
            var controller = PlayerController.instance;
            var avatar = controller ? controller.playerAvatarScript : null;
            return instance == this && avatar && avatar == PlayerAvatar.instance
                && avatar.gameObject.activeInHierarchy && avatar.localCamera && CameraAim.Instance && CameraPosition.instance
                && PlayerRoster.GetLife(avatar) == PlayerLife.Alive
                && GameDirector.instance && GameDirector.instance.currentState == GameDirector.gameState.Main
                && SceneItems.CanRead
                && !(Map.Instance && Map.Instance.Active) && !SemiFunc.InputHold(InputKey.Map)
                && !ItemVehicle.GetVehicleForPlayer(avatar);
        }
    }

    private void Start()
    {
        var aim = CameraAim.Instance;
        var camera = PlayerController.instance.playerAvatarScript.localCamera;
        if (!aim || !camera)
            return;

        Active = true;
        aimLocalPosition = aim.transform.localPosition;
        aimLocalRotation = aim.transform.localRotation;
        cameraRotation = camera.transform.rotation;
        position = Camera.main ? Camera.main.transform.position : aim.transform.position;
        var rotation = Camera.main ? Camera.main.transform.rotation.eulerAngles : aim.transform.rotation.eulerAngles;
        yaw = rotation.y;
        pitch = rotation.x > 180f ? rotation.x - 360f : rotation.x;

        body = PlayerController.instance.rb;
        if (body)
        {
            bodyPosition = body.position;
            bodyRotation = body.rotation;
            bodyKinematic = body.isKinematic;
            bodyGravity = body.useGravity;
            body.isKinematic = true;
            body.useGravity = false;
            body.linearVelocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
        }

        var voice = VoiceChat(PlayerAvatar.instance);
        if (voice)
            voiceLocalPosition = voice.transform.localPosition;
        voiceMoved = false;
    }

    private void Stop()
    {
        if (!Active)
            return;
        Active = false;

        if (CameraPosition.instance)
            overrideTimer(CameraPosition.instance) = 0f;

        var aim = CameraAim.Instance;
        if (aim)
        {
            aim.SetPlayerAim(aimLocalRotation, true);
            aim.transform.localPosition = aimLocalPosition;
        }

        var avatar = PlayerAvatar.instance;
        var camera = avatar ? avatar.localCamera : null;
        if (camera)
            camera.transform.rotation = cameraRotation;
        if (Camera.main)
            Camera.main.transform.rotation = cameraRotation;

        if (body)
        {
            body.position = bodyPosition;
            body.rotation = bodyRotation;
            body.linearVelocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
            body.isKinematic = bodyKinematic;
            body.useGravity = bodyGravity;
            body = null;
        }

        var voice = avatar ? VoiceChat(avatar) : null;
        if (voice)
            RestoreVoice(voice);
    }

    private void RestoreVoice(PlayerVoiceChat voice)
    {
        voice.transform.localPosition = voiceLocalPosition;
        voice.OverrideNoTalkAnimation(0f);
        voiceMoved = false;
    }

    // 活着时承接 CameraAim 的更新：本体输入被禁用，自由相机只移动视角和语音源。
    private void Apply()
    {
        var aim = CameraAim.Instance;
        var avatar = PlayerAvatar.instance;
        if (!aim || !avatar || !Active)
            return;

        var input = InputManager.instance;
        if (inputAllowed && input)
        {
            Vector2 look = input.AimIsGamepad()
                ? input.GamepadAimDeltaGet()
                : new Vector2(SemiFunc.InputMouseX(), SemiFunc.InputMouseY());
            float scale = input.AimIsGamepad() ? LookScaleGamepad : LookScaleMouse;
            yaw += look.x * scale;
            pitch = Mathf.Clamp(pitch - look.y * scale, -85f, 85f);

            var movement = new Vector3(input.GetMovementX(true), 0f, input.GetMovementY(true));
            float height = (input.KeyHold(InputKey.Jump, true) ? 1f : 0f)
                - (input.KeyHold(InputKey.Crouch, true) ? 1f : 0f);
            var direction = Quaternion.Euler(0f, yaw, 0f) * movement + Vector3.up * height;
            float speed = input.KeyHold(InputKey.Sprint, true) ? SprintSpeed : MoveSpeed;
            position += Vector3.ClampMagnitude(direction, 1f) * (speed * Time.unscaledDeltaTime);
        }

        var rotation = Quaternion.Euler(pitch, yaw, 0f);
        // 只移动相机，不移动 CameraAim/本体；第三人称也通过 CameraPosition 接管镜头。
        CameraPosition.instance!.OverridePosition(position, 0.05f);
        if (Camera.main)
            Camera.main.transform.rotation = rotation;
        if (avatar.localCamera)
            avatar.localCamera.transform.rotation = rotation;
        if (avatar.playerAvatarVisuals)
            avatar.playerAvatarVisuals.ShowSelfOverride(0.15f);

        // 冻结本体，避免角色朝向或物理被视角带着走。
        if (body)
        {
            body.position = bodyPosition;
            body.rotation = bodyRotation;
            body.linearVelocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
        }

        // 语音源只在开关开启时跟随灵魂，关闭时立即回到本体。
        var voice = VoiceChat(avatar);
        if (voice)
        {
            if (VoiceFollow.Value)
            {
                voice.OverridePosition(position, 0.2f);
                // 声音从灵魂位置发出，本体不应再张嘴。
                voice.OverrideNoTalkAnimation(float.MaxValue);
                voiceMoved = true;
            }
            else if (voiceMoved)
            {
                RestoreVoice(voice);
            }
        }

        // 本体保持原地，禁用移动、抓取和交互，但保留相机输入。
        if (PlayerController.instance)
            PlayerController.instance.InputDisable(0.2f);
    }

    private static bool BeforeAimUpdate()
    {
        if (instance is not { Active: true } camera)
            return true;
        camera.Apply();
        return false;
    }

    private static void AfterLocalCamera(PlayerLocalCamera __instance)
    {
        if (instance is { Active: true } camera)
            __instance.transform.rotation = camera.Rotation;
    }

    private Quaternion Rotation => Quaternion.Euler(pitch, yaw, 0f);
}
