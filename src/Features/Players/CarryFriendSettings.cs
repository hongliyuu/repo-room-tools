using BepInEx.Bootstrap;
using BepInEx.Configuration;
using HarmonyLib;
using RoomTools.Game;

namespace RoomTools.Features.Players;

internal sealed class CarryFriendSettings
{
    internal const string PluginId = "zichen.carryfriend";

    private CarryFriendSettings(ConfigEntry<bool> enabled, ConfigEntry<float> hold, ConfigEntry<int> capacity,
        ConfigEntry<float> height, ConfigEntryBase pose)
    {
        Enabled = enabled;
        Hold = hold;
        Capacity = capacity;
        Height = height;
        Pose = pose;
    }

    internal ConfigEntry<bool> Enabled { get; }
    internal ConfigEntry<float> Hold { get; }
    internal ConfigEntry<int> Capacity { get; }
    internal ConfigEntry<float> Height { get; }
    internal ConfigEntryBase Pose { get; }
    internal ConfigEntryBase[] SharedRules => new ConfigEntryBase[] { Hold, Capacity, Height, Pose };

    internal static bool IsInitialized => Harmony.HasAnyPatches(PluginId);
    internal static bool CanEditRules => !RoomStateSync.IsGuest;
    internal bool CanToggle => !Enabled.Value || RoomControls.CurrentRoom == null;

    // 页面与房间同步共同校验插件配置，按已有键读取兼容版本。
    internal static CarryFriendSettings? Read(out bool installed)
    {
        if (!Chainloader.PluginInfos.TryGetValue(PluginId, out var plugin) || !plugin.Instance)
        {
            installed = false;
            return null;
        }

        installed = true;
        var config = plugin.Instance.Config;
        if (Entry("B.Global", "Mod Enabled") is not ConfigEntry<bool> enabled
            || Entry("C.Timers", "Interact Hold Duration (s)") is not ConfigEntry<float> hold
            || Entry("D.Rules", "Max Carry Count") is not ConfigEntry<int> capacity
            || Entry("D.Rules", "Carry Height") is not ConfigEntry<float> height
            || Entry("D.Rules", "Carry Position") is not { SettingType.IsEnum: true } pose)
            return null;

        return new CarryFriendSettings(enabled, hold, capacity, height, pose);

        ConfigEntryBase? Entry(string section, string key)
        {
            var definition = new ConfigDefinition(section, key);
            return config.ContainsKey(definition) ? config[definition] : null;
        }
    }

    // 房间内保持已启用的插件可用，等退出房间后再关闭。
    internal void SetEnabled(bool enabled)
    {
        if (enabled || CanToggle)
            Enabled.Value = enabled;
    }
}
