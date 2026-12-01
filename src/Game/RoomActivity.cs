using System;
using System.Collections.Generic;
using BepInEx.Logging;
using Photon.Pun;
using UpgradeChange = System.ValueTuple<string, string, int, int, int, int>;

namespace RoomTools.Game;

internal sealed class RoomActivity
{
    private const int Limit = 200;
    private const string HistoryKey = "hongliyuu.roomtools.activity";
    private readonly List<(DateTime Time, string Action, string Name, string Account, string Result, string Stage,
        int Seconds, string Operator, (Level? Map, string? Area, int Point, string? Name) Target, UpgradeChange[]? Changes)> entries;
    private readonly ManualLogSource logger;

    internal RoomActivity(ManualLogSource logger)
    {
        this.logger = logger;
        object? history = AppDomain.CurrentDomain.GetData(HistoryKey);
        entries = history as List<(DateTime, string, string, string, string, string, int, string,
            (Level?, string?, int, string?), UpgradeChange[]?)> ?? new(Limit);
        if (history is List<(DateTime, string, string, string, string, string, int)> previous)
            foreach (var (time, action, name, account, result, stage, seconds) in previous)
                entries.Add((time, action, name, account, result, stage, seconds, "", default, null));
        if (history is List<(DateTime, string, string, string, string, string, int, string)> withOperator)
            foreach (var (time, action, name, account, result, stage, seconds, operatorName) in withOperator)
                entries.Add((time, action, name, account, result, stage, seconds, operatorName, default, null));
        if (history is List<(DateTime, string, string, string, string, string, int, string, (Level?, string?, int))> withTarget)
            foreach (var (time, action, name, account, result, stage, seconds, operatorName, target) in withTarget)
                entries.Add((time, action, name, account, result, stage, seconds, operatorName,
                    (target.Item1, target.Item2, target.Item3, null), null));
        AppDomain.CurrentDomain.SetData(HistoryKey, entries);
    }

    internal int Revision { get; private set; }
    internal IReadOnlyList<(DateTime Time, string Action, string Name, string Account, string Result, string Stage,
        int Seconds, string Operator, (Level? Map, string? Area, int Point, string? Name) Target, UpgradeChange[]? Changes)> Entries => entries;

    internal void Add(string action, string? name = null, string? account = null, string result = "",
        string stage = "", int seconds = 0, string? operatorName = null,
        (Level? Map, string? Area, int Point, string? Name) target = default, UpgradeChange[]? changes = null)
    {
        if (entries.Count == Limit)
            entries.RemoveAt(0);
        entries.Add((DateTime.Now, action, name ?? "", account ?? "", result, stage, seconds, operatorName ?? "", target, changes));
        Revision++;
        logger.LogInfo($"Room activity {action}, player={name?.Replace('\n', ' ').Replace('\r', ' ')}, result={result}, stage={stage}, seconds={seconds}.");
    }

    internal void AddRoundAction(string action, bool accepted, Level? map, string? area = null, int point = 0,
        PlayerAvatar? actor = null) =>
        AddOperation(action, accepted ? "activityAccepted" : "activityFailed", (map, area, point, null), actor);

    internal void AddSaveAction(string action, bool applied, string? slot, string? mode = null) =>
        AddOperation(action, applied ? "activitySuccess" : "activityFailed", (null, mode, 0, slot));

    internal void AddUpgradeAction(bool applied, UpgradeChange[] changes) =>
        AddOperation("upgrades", applied ? "activitySuccess" : "activityFailed",
            (RunManager.instance ? RunManager.instance.levelCurrent : null, "roomLevel", 0, null), changes: changes);

    private void AddOperation(string action, string result, (Level? Map, string? Area, int Point, string? Name) target,
        PlayerAvatar? actor = null, UpgradeChange[]? changes = null)
    {
        var player = RoomControls.CurrentRoom != null ? (actor && actor.photonView
            ? actor.photonView.Owner : PhotonNetwork.LocalPlayer) : null;
        string? name = player?.NickName;
        if (string.IsNullOrWhiteSpace(name) && player != null)
            name = $"#{player.ActorNumber}";
        if (player == null && actor)
            name = SemiFunc.PlayerGetName(actor);
        Add(action, name ?? "", player == null ? null : PlayerBans.Account(player),
            result, target: target, changes: changes);
    }
}
