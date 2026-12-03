using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;
using RoomTools.Game;

namespace RoomTools.Features.Players;

internal sealed class ReviveRules
{
    internal enum Mode
    {
        Countdown,
        Discovered,
        Either,
        None,
    }

    internal ConfigEntry<bool> AutoRevive { get; }
    internal ConfigEntry<Mode> TriggerMode { get; }
    internal ConfigEntry<int> Delay { get; }
    internal ConfigEntry<RevivalLocation> RevivalPosition { get; }
    internal ConfigEntry<int> RevivalHealth { get; }
    private readonly Dictionary<int, float> deaths = new();

    internal ReviveRules(ConfigFile config)
    {
        AutoRevive = config.Bind("Revival", "Automatic", false, "Revive dead players during an active level.");
        TriggerMode = config.Bind("Revival", "Mode", Mode.Countdown, "Automatic revival trigger.");
        Delay = config.Bind("Revival", "Delay", 5, new ConfigDescription("Seconds after the death head is ready.",
            new AcceptableValueRange<int>(0, 60)));
        RevivalPosition = config.Bind("Revival", "Location", RevivalLocation.DeathHead, "Revival location.");
        RevivalHealth = config.Bind("Revival", "HealthPercent", 1,
            new ConfigDescription("Percentage of maximum health after manual or automatic revival.",
                new AcceptableValueRange<int>(1, 100)));
        AutoRevive.SettingChanged += (_, _) => Reset();
    }

    internal int HealthPercent => RevivalHealth.Value;
    internal bool Automatic => AutoRevive.Value;
    internal RevivalLocation Location => Enum.IsDefined(typeof(RevivalLocation), RevivalPosition.Value)
        ? RevivalPosition.Value : RevivalLocation.DeathHead;
    internal Mode Trigger => Enum.IsDefined(typeof(Mode), TriggerMode.Value) ? TriggerMode.Value : Mode.Countdown;
    internal bool UsesCountdown => Trigger is Mode.Countdown or Mode.Either;
    internal bool UsesDiscovery => Trigger is Mode.Discovered or Mode.Either;

    internal static bool CanConfigure() => RoomControls.CurrentRoom == null || RoomControls.HostRoom != null
        || RoomAdmins.CanAdminRequest;
    internal bool CanEditOptions() => CanConfigure() && Automatic;

    // 按倒计时或发现死亡头部触发复活，返回团灭时是否要继续留在本关。
    internal bool Tick(IReadOnlyList<PlayerSummary> players, float now, Func<PlayerSummary, ReviveResult> revive)
    {
        bool keepLevel = false;
        bool hasCountdown = UsesCountdown;
        bool hasDiscovery = UsesDiscovery;
        foreach (var player in players)
        {
            if (!player.CanRevive)
            {
                deaths.Remove(player.AvatarId);
                keepLevel |= hasCountdown && player.DeathHeadAppearing;
                continue;
            }

            if (!deaths.TryGetValue(player.AvatarId, out float started))
                deaths[player.AvatarId] = started = now;
            if (float.IsPositiveInfinity(started))
                continue;

            bool discovered = hasDiscovery && player.DeathHeadSeen;
            bool countdownFinished = hasCountdown && now - started >= Delay.Value;
            if (discovered || countdownFinished)
            {
                // 用正无穷标记本次死亡已尝试复活，避免轮询重复触发。
                deaths[player.AvatarId] = float.PositiveInfinity;
                keepLevel |= revive(player) == ReviveResult.Revived;
            }
            else
                keepLevel |= hasCountdown;
        }
        if (deaths.Count > 0)
            foreach (int id in deaths.Keys.Where(id => !players.Any(player => player.AvatarId == id)).ToArray())
                deaths.Remove(id);
        return keepLevel;
    }

    internal void Reset() => deaths.Clear();
}
