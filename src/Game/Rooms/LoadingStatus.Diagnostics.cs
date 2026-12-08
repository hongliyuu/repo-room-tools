using System;
using System.Collections.Generic;

namespace RoomTools.Game;

internal sealed partial class LoadingStatus
{
    private const int MaxBottlenecks = 3;
    private readonly List<Entry> candidates = new();
    private readonly HashSet<int> loggedBottlenecks = new();
    private bool loggedSharedDelay;

    internal bool SharedDelay { get; private set; }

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
