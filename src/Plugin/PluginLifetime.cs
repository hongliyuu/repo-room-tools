using System;
using System.Collections.Generic;
using BepInEx.Logging;
using HarmonyLib;

namespace RoomTools.Plugin;

internal sealed class PluginLifetime : IDisposable
{
    private readonly string pluginId;
    private readonly ManualLogSource logger;
    private readonly Stack<Action> cleanup = new();

    internal PluginLifetime(string pluginId, ManualLogSource logger)
    {
        this.pluginId = pluginId;
        this.logger = logger;
    }

    internal void Add(Action release) => cleanup.Push(release);

    // 每组使用独立的 Harmony ID，装载失败时只回滚本组。
    internal bool Install(string name, Action<Harmony> install, Action? release = null)
    {
        var harmony = new Harmony($"{pluginId}.{name}");
        try
        {
            install(harmony);
            cleanup.Push(Uninstall);
            return true;
        }
        catch (Exception error)
        {
            logger.LogWarning($"RoomTools patch group {name} is unavailable: {error}");
            Uninstall();
            return false;
        }

        void Uninstall()
        {
            try
            {
                release?.Invoke();
            }
            catch (Exception error)
            {
                logger.LogWarning($"Could not release RoomTools patch group {name}: {error}");
            }
            finally
            {
                try
                {
                    harmony.UnpatchSelf();
                }
                catch (Exception error)
                {
                    logger.LogWarning($"Could not unpatch RoomTools group {name}: {error}");
                }
            }
        }
    }

    // 热重载按装载的反序释放模块，单个清理失败时继续释放其余模块。
    public void Dispose()
    {
        while (cleanup.TryPop(out var release))
        {
            try
            {
                release();
            }
            catch (Exception error)
            {
                logger.LogWarning($"Could not unload a RoomTools module: {error}");
            }
        }
    }
}
