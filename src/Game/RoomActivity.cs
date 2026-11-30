using System;
using System.Collections.Generic;
using BepInEx.Logging;

namespace RoomTools.Game;

internal sealed class RoomActivity
{
    private const int Limit = 200;
    private const string HistoryKey = "hongliyuu.roomtools.activity";
    private readonly List<(DateTime Time, string Action, string Name, string Account, string Result, string Stage,
        int Seconds, string Operator)> entries;
    private readonly ManualLogSource logger;

    internal RoomActivity(ManualLogSource logger)
    {
        this.logger = logger;
        object? history = AppDomain.CurrentDomain.GetData(HistoryKey);
        entries = history as List<(DateTime, string, string, string, string, string, int, string)> ?? new(Limit);
        if (history is List<(DateTime, string, string, string, string, string, int)> previous)
            foreach (var (time, action, name, account, result, stage, seconds) in previous)
                entries.Add((time, action, name, account, result, stage, seconds, ""));
        AppDomain.CurrentDomain.SetData(HistoryKey, entries);
    }

    internal int Revision { get; private set; }
    internal IReadOnlyList<(DateTime Time, string Action, string Name, string Account, string Result, string Stage,
        int Seconds, string Operator)> Entries => entries;

    internal void Add(string action, string? name = null, string? account = null, string result = "",
        string stage = "", int seconds = 0, string? operatorName = null)
    {
        if (entries.Count == Limit)
            entries.RemoveAt(0);
        entries.Add((DateTime.Now, action, name ?? "", account ?? "", result, stage, seconds, operatorName ?? ""));
        Revision++;
        logger.LogInfo($"Room activity {action}, player={name?.Replace('\n', ' ').Replace('\r', ' ')}, result={result}, stage={stage}, seconds={seconds}.");
    }
}
