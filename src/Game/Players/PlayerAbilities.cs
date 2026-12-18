using BepInEx.Configuration;
using HarmonyLib;
using Photon.Pun;
using UnityEngine;

namespace RoomTools.Game;

internal sealed partial class PlayerAbilities
{
    private static PlayerAbilities? instance;
    private readonly PlayerAbilitySync sync;
    private float vehicleGraceUntil;
    internal PlayerAbilities(ConfigFile config)
    {
        Stamina = config.Bind("PlayerAbilities", "UnlimitedStamina", false);
        Invincible = config.Bind("PlayerAbilities", "Invincible", false);
        NoStagger = config.Bind("PlayerAbilities", "NoStagger", false);
        FlightEnabled = config.Bind("PlayerAbilities", "FlightEnabled", false);
        FlightShortcut = config.Bind("Input", "ToggleFlight", new KeyboardShortcut(KeyCode.H));
        sync = new PlayerAbilitySync(Stamina, Invincible, NoStagger);
    }

    private ConfigEntry<bool> Stamina { get; }
    private ConfigEntry<bool> Invincible { get; }
    private ConfigEntry<bool> NoStagger { get; }
    private ConfigEntry<bool> FlightEnabled { get; }
    internal bool NoStaggerValue => NoStagger.Value;
    internal bool FlightEnabledValue => FlightEnabled.Value;
    internal bool SetFlightEnabled(bool enabled)
    {
        if (!CanConfigure)
            return false;
        FlightEnabled.Value = enabled;
        if (!enabled)
            StopFlight();
        return true;
    }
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
    private bool MaintainsStamina => HasUnlimitedStamina || HasInvincibility || IsFlying;
    private bool MaintainsHealth => HasInvincibility || IsFlying;

    internal static bool IsLocal(PlayerSummary selected) => RoomControls.CurrentRoom == null
        ? selected.ActorNumber == 0 : selected.ActorNumber == PhotonNetwork.LocalPlayer?.ActorNumber;
    internal bool? HasRoomTools(PlayerSummary selected) =>
        IsLocal(selected) ? true : RoomControls.HostRoom != null ? sync.HasPeer(selected.ActorNumber) : null;
    internal static bool? RoomToolsInstalled(PlayerSummary selected) => instance?.HasRoomTools(selected);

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
        InstallFlight(harmony);
        harmony.PatchAll(typeof(Damage));
        harmony.PatchAll(typeof(DirectDeath));
        harmony.PatchAll(typeof(Tumble));
        harmony.PatchAll(typeof(NoStaggerTumbleSet));
        harmony.PatchAll(typeof(NoStaggerTumbleForce));
        harmony.PatchAll(typeof(NoStaggerTumbleTorque));
        harmony.PatchAll(typeof(NoStaggerGrab));
        harmony.PatchAll(typeof(NoStaggerHurtFreeze));
        harmony.PatchAll(typeof(NoStaggerTumbleStun));
        harmony.PatchAll(typeof(NoStaggerTumbleOverride));
        harmony.PatchAll(typeof(NoStaggerTumbleOverrideTime));
        harmony.PatchAll(typeof(NoStaggerHurtCollider));
        harmony.PatchAll(typeof(NoStaggerImpulse));
        sync.Install();
        instance = this;
    }
    internal void RefreshRoom(float now) => sync.Refresh(now);
    // 飞行和无僵直共用控制免疫判断；飞行开启时还要清掉已经挂上的冻结和硬直。
    internal bool IsStaggerImmune(PlayerAvatar avatar)
    {
        if (!avatar)
            return false;
        if (avatar == PlayerAvatar.instance)
        {
            if (ItemVehicle.GetVehicleForPlayer(avatar))
            {
                vehicleGraceUntil = Time.unscaledTime + 2f;
                return false;
            }
            // 下车后的原版翻滚/固定还没结束，先不要恢复无僵直。
            if (Time.unscaledTime < vehicleGraceUntil)
                return false;
            return NoStagger.Value || (flying && flying.playerAvatarScript == avatar);
        }
        return !ItemVehicle.GetVehicleForPlayer(avatar) && sync.NoStaggerFor(avatar);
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
}
