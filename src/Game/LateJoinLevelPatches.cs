using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Photon.Pun;

namespace RoomTools.Game;

[HarmonyPatch]
internal static class LateJoinLevelPatches
{
    private static readonly MethodInfo? Connect = AccessTools.DeclaredMethod(typeof(Module), nameof(Module.ModuleConnectionSet));
    private static readonly MethodInfo? ConnectMega = AccessTools.DeclaredMethod(typeof(Module), nameof(Module.ModuleConnectionSetMega));
    private static readonly MethodInfo? ExtractionState = AccessTools.DeclaredMethod(typeof(ExtractionPoint), "StateSet");
    private static readonly MethodInfo? ExtractionFinished = AccessTools.DeclaredMethod(typeof(RoundDirector), "ExtractionCompletedAllCheck");
    private static readonly HashSet<MethodBase> PatchedMethods = new();
    internal static bool IsSupported => HasPatch(Connect) && HasPatch(ConnectMega);
    internal static bool SupportsExtractionCompletion => HasPatch(ExtractionState) && HasPatch(ExtractionFinished);

    private static bool HasPatch(MethodInfo? method) => method != null && PatchedMethods.Contains(method);

    internal static void Reset() => PatchedMethods.Clear();

    private static IEnumerable<MethodBase> TargetMethods() =>
        new[] { Connect, ConnectMega, ExtractionState, ExtractionFinished }.OfType<MethodBase>();

    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> source, MethodBase original)
    {
        var rpc = AccessTools.Method(typeof(PhotonView), nameof(PhotonView.RPC),
            new[] { typeof(string), typeof(RpcTarget), typeof(object[]) });
        var replacement = AccessTools.Method(typeof(LateJoinLevelPatches), nameof(Send));
        var instructions = source.ToList();
        if (instructions.Count(instruction => instruction.Calls(rpc)) != 1)
        {
            PatchedMethods.Remove(original);
            return instructions;
        }

        var call = instructions.Single(instruction => instruction.Calls(rpc));
        call.opcode = OpCodes.Call;
        call.operand = replacement;
        PatchedMethods.Add(original);
        return instructions;
    }

    // 由原发送者缓存地图连接和已提交的撤离完成，各客机按原版时序接收一次。
    private static void Send(PhotonView view, string method, RpcTarget target, object[] args)
    {
        if (target == RpcTarget.All && view.ViewID != 0
            && LateJoining.Instance?.CanBufferLevelGeometry(view) == true
            && (method is "ModuleConnectionSetRPC" or "ModuleConnectionSetMegaRPC"
                || SemiFunc.RunIsLevel() && IsExtractionCompletion(method, args)))
            target = RpcTarget.AllBuffered;

        view.RPC(method, target, args);
    }

    private static bool IsExtractionCompletion(string method, object[] args) =>
        method == "ExtractionCompletedAllRPC" || method == nameof(ExtractionPoint.StateSetRPC)
            && args.Length == 1 && args[0] is ExtractionPoint.State.Complete;
}
