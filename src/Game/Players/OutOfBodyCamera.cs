using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace RoomTools.Game;

internal sealed class OutOfBodyCamera
{
    private const float MoveSpeed = 6f;
    private const float SprintSpeed = 12f;
    private const float LookScaleMouse = 2f;
    private const float LookScaleGamepad = 100f;

    private static OutOfBodyCamera? instance;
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
    private Vector3 position;
    private float yaw;
    private float pitch;

    internal OutOfBodyCamera(ConfigFile config)
    {
        Enabled = config.Bind("OutOfBody", "Enabled", false, "Enable the out-of-body camera while alive.");
        Shortcut = config.Bind("Input", "ToggleOutOfBody", new KeyboardShortcut(KeyCode.G));
    }

    internal ConfigEntry<bool> Enabled { get; }
    internal ConfigEntry<KeyboardShortcut> Shortcut { get; }
    internal bool Active { get; private set; }
    // 这是本机相机功能，客机只要安装 RoomTools 即可配置和使用。
    internal bool Available => instance == this;

    internal void Install(Harmony harmony)
    {
        harmony.Patch(AccessTools.DeclaredMethod(typeof(CameraAim), "Update"),
            prefix: new HarmonyMethod(typeof(OutOfBodyCamera), nameof(BeforeAimUpdate)));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(PlayerLocalCamera), "LateUpdate"),
            postfix: new HarmonyMethod(typeof(OutOfBodyCamera), nameof(AfterLocalCamera)));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(PlayerVisionTarget), "Update"),
            postfix: new HarmonyMethod(typeof(OutOfBodyCamera), nameof(AfterVisionTarget)));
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

    // 只负责退出：死亡、切关或失去权限时立即把相机还给本体；打开面板只冻结输入。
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
                && !(Map.Instance && Map.Instance.Active && !MapOverlayState.Active) && !SemiFunc.InputHold(InputKey.Map)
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
            // Clear velocity before turning the body kinematic; Unity warns when a kinematic body is written.
            if (!bodyKinematic)
            {
                body.linearVelocity = Vector3.zero;
                body.angularVelocity = Vector3.zero;
            }
            body.isKinematic = true;
            body.useGravity = false;
        }
    }

    private void Stop()
    {
        if (!Active)
            return;
        Active = false;

        // 先解除转身锁定，不等 Apply 留下的计时器自然到期。
        if (PlayerController.instance)
            PlayerController.instance.OverrideDisableTurn(0f);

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
            // Restore dynamic mode before clearing velocity when the original body was dynamic.
            if (!bodyKinematic)
            {
                body.isKinematic = false;
                body.linearVelocity = Vector3.zero;
                body.angularVelocity = Vector3.zero;
            }
            body.isKinematic = bodyKinematic;
            body.useGravity = bodyGravity;
            body = null;
        }
    }

    // 活着时承接 CameraAim 的更新：本体输入被禁用，自由相机只移动视角。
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
        if (avatar.playerAvatarVisuals)
            avatar.playerAvatarVisuals.ShowSelfOverride(0.15f);

        // 冻结本体，避免角色朝向或物理被视角带着走；外部传送会把本体移出锁定点，此时退出出窍并跟随本体。
        if (body)
        {
            if ((body.position - bodyPosition).sqrMagnitude > 0.5625f)
            {
                bodyPosition = body.position;
                bodyRotation = body.rotation;
                Stop();
                return;
            }
            body.position = bodyPosition;
            body.rotation = bodyRotation;
            body.linearVelocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
        }

        // 本体保持原地：禁用移动、抓取和转身。转身锁定同时让 PlayerVisionTarget 不再把自由视角写进联网朝向，
        // 否则本机看到的是静止的自己，队友却看到角色跟着自由相机扭头。
        if (PlayerController.instance is { } controller)
        {
            controller.InputDisable(0.2f);
            controller.OverrideDisableTurn(0.2f);
        }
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
        if (instance is not { Active: true } camera)
            return;
        // 本体视觉相机回到出窍瞬间的朝向，渲染相机继续使用自由视角。
        __instance.transform.rotation = camera.cameraRotation;
        if (Camera.main)
            Camera.main.transform.rotation = camera.Rotation;
    }

    // 视觉目标原本跟随 Camera.main，自由视角一转本体就扭头；出窍期间锁定在出窍瞬间的朝向。
    private static void AfterVisionTarget(PlayerVisionTarget __instance)
    {
        if (instance is not { Active: true } camera)
            return;
        var avatar = PlayerAvatar.instance;
        if (!avatar || __instance.transform != avatar.transform || !__instance.VisionTransform)
            return;
        __instance.VisionTransform.rotation = camera.cameraRotation;
    }

    private Quaternion Rotation => Quaternion.Euler(pitch, yaw, 0f);
}
