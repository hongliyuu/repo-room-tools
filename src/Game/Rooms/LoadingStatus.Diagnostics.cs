using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Photon.Realtime;
using UnityEngine.SceneManagement;

namespace RoomTools.Game;

internal sealed partial class LoadingStatus
{
    private const int MaxBottlenecks = 3;
    private readonly List<Entry> candidates = new();
    private readonly HashSet<int> loggedBottlenecks = new();
    private bool loggedSharedDelay;
    private PanelBlocker? lastPanelBlockers;

    internal bool SharedDelay { get; private set; }

    [Flags]
    private enum PanelBlocker { None = 0, EmptyRoster = 1, MissingGenerator = 2, RoomMismatch = 4, GeneratedInactive = 8 }

    // 复用面板的显示条件，诊断时额外说明哪个游戏生成器已退出加载。
    private PanelBlocker ReadPanelBlockers(Room? room, LevelGenerator? sceneGenerator = null)
    {
        var blockers = Roster.Count == 0 ? PanelBlocker.EmptyRoster : PanelBlocker.None;
        if (!generator)
            blockers |= PanelBlocker.MissingGenerator;
        if (!ReferenceEquals(observedRoom, room))
            blockers |= PanelBlocker.RoomMismatch;
        var inspected = generator ? generator : sceneGenerator;
        if (inspected is not null && inspected && inspected.Generated && inspected != ActiveGenerator())
            blockers |= PanelBlocker.GeneratedInactive;
        return blockers;
    }

    // 每帧最多采样一次，只有失败原因或可见状态变化时才写日志。
    internal void LogPanelState(Action<string>? log)
    {
        if (log == null)
        {
            lastPanelBlockers = null;
            return;
        }

        var room = RoomControls.CurrentRoom;
        var blockers = ReadPanelBlockers(room, LevelGenerator.Instance);
        if (lastPanelBlockers == blockers)
            return;

        lastPanelBlockers = blockers;
        var level = RunManager.instance ? RunManager.instance.levelCurrent : null;
        var director = GameDirector.instance;
        string roomInstance = room == null ? "none" : RuntimeHelpers.GetHashCode(room).ToString("X8");
        log($"[Loading Debug] event=panel canShow={blockers == PanelBlocker.None} blockers={blockers} roomInstance={roomInstance} "
            + $"level={level?.name ?? SceneManager.GetActiveScene().name} state={(director ? director.currentState.ToString() : "none")} roster={Roster.Count}");
    }

    // 只比较同一阶段的等待时长。全队停在同一阶段时，提示共同等待。
    private void UpdateBottlenecks(bool confirmedProgress, Action<string>? log)
    {
        candidates.Clear();
        SharedDelay = false;
        if (confirmedProgress && Roster.Count > 1)
        {
            Stage? earliest = null;
            int earliestCount = 0;
            foreach (var entry in Roster)
            {
                if (entry.Ready)
                    continue;
                if (earliest is null || entry.Phase < earliest.Value)
                {
                    earliest = entry.Phase;
                    earliestCount = 0;
                    candidates.Clear();
                }
                if (entry.Phase != earliest)
                    continue;
                earliestCount++;
                if (entry.Seconds >= DelayedAfterSeconds)
                    candidates.Add(entry);
            }

            if (earliestCount == Roster.Count)
            {
                SharedDelay = candidates.Count == Roster.Count;
                candidates.Clear();
            }
        }

        if (candidates.Count > MaxBottlenecks)
        {
            candidates.Sort(CompareBottlenecks);
            candidates.RemoveRange(MaxBottlenecks, candidates.Count - MaxBottlenecks);
        }
        foreach (var entry in Roster)
            entry.SuspectedBottleneck = candidates.Contains(entry);

        if (log == null)
        {
            loggedBottlenecks.Clear();
            loggedSharedDelay = false;
            return;
        }
        if (SharedDelay == loggedSharedDelay && candidates.Count == loggedBottlenecks.Count
            && candidates.TrueForAll(entry => loggedBottlenecks.Contains(entry.Player.ActorNumber)))
            return;

        loggedSharedDelay = SharedDelay;
        loggedBottlenecks.Clear();
        foreach (var entry in candidates)
            loggedBottlenecks.Add(entry.Player.ActorNumber);
        log($"[Loading Perf] event=summary sharedDelay={SharedDelay} suspectedActors=[{string.Join(",", loggedBottlenecks)}]");
    }

    private static int CompareBottlenecks(Entry first, Entry second)
    {
        int wait = second.Seconds.CompareTo(first.Seconds);
        return wait != 0 ? wait : first.Player.ActorNumber.CompareTo(second.Player.ActorNumber);
    }
}
