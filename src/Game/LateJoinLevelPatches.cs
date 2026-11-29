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
    private static readonly HashSet<MethodBase> PatchedMethods = new();
    internal static bool IsSupported => PatchedMethods.Count == 2;

    internal static void Reset() => PatchedMethods.Clear();

    private static IEnumerable<MethodBase> TargetMethods()
    {
        yield return AccessTools.DeclaredMethod(typeof(Module), nameof(Module.ModuleConnectionSet));
        yield return AccessTools.DeclaredMethod(typeof(Module), nameof(Module.ModuleConnectionSetMega));
    }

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

    private static void Send(PhotonView view, string method, RpcTarget target, object[] args)
    {
        if (target == RpcTarget.All && view.ViewID != 0
            && LateJoining.Instance?.CanBufferLevelGeometry(view) == true
            && method is "ModuleConnectionSetRPC" or "ModuleConnectionSetMegaRPC")
            target = RpcTarget.AllBuffered;

        view.RPC(method, target, args);
    }
}
