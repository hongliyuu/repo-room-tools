using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Photon.Pun;
using Photon.Realtime;

namespace RoomTools.Game;

internal static class LateJoiningPatches
{
    internal static void Install(Harmony harmony)
    {
        foreach (var patch in typeof(LateJoiningPatches).GetNestedTypes(BindingFlags.NonPublic))
            harmony.PatchAll(patch);
        LateJoinIntro.Install(harmony);
    }

    [HarmonyPatch(typeof(RunManager), "RestartScene")]
    private static class SceneRestart
    {
        private static void Prefix() => LateJoining.Instance?.BeginTransition();

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> source)
        {
            var load = AccessTools.Method(typeof(PhotonNetwork), nameof(PhotonNetwork.LoadLevel), new[] { typeof(string) });
            var replacement = AccessTools.Method(typeof(SceneRestart), nameof(Load));
            var instructions = source.ToList();
            SceneHookInstalled = instructions.Count(instruction => instruction.Calls(load)) == 1;
            if (!SceneHookInstalled)
                return instructions;

            instructions.Single(instruction => instruction.Calls(load)).operand = replacement;
            return instructions;
        }

        private static void Load(string scene)
        {
            if (scene == "Reload")
                LateJoining.Instance?.PrepareSceneCache();
            PhotonNetwork.LoadLevel(scene);
        }
    }

    [HarmonyPatch(typeof(NetworkManager), nameof(NetworkManager.OnPlayerEnteredRoom))]
    private static class PlayerEntered
    {
        private static void Postfix(Player __0) => LateJoining.Instance?.Register(__0);
    }

    [HarmonyPatch(typeof(LevelGenerator), "PrefabsPrepare", MethodType.Enumerator)]
    private static class PrefabPreparation
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> source)
        {
            var rpc = AccessTools.Method(typeof(PhotonView), nameof(PhotonView.RPC),
                new[] { typeof(string), typeof(RpcTarget), typeof(object[]) });
            var replacement = AccessTools.Method(typeof(PrefabPreparation), nameof(Send));
            var instructions = source.ToList();
            PrefabHookInstalled = instructions.Count(instruction => instruction.Calls(rpc)) == 1;
            if (!PrefabHookInstalled)
                return instructions;

            var call = instructions.Single(instruction => instruction.Calls(rpc));
            call.opcode = OpCodes.Call;
            call.operand = replacement;
            return instructions;
        }

        private static void Send(PhotonView view, string method, RpcTarget target, object[] arguments)
        {
            // Keep the game's preload before its cached instantiate events.
            if (method == "PrefabsLoadRPC" && LateJoining.Instance is { } joining)
                target = joining.BufferPrefabPreparation(view, target);
            view.RPC(method, target, arguments);
        }
    }

    [HarmonyPatch(typeof(PlayerAvatar), "Start")]
    private static class DeferSpawn
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> source)
        {
            var spawn = AccessTools.Method(typeof(LevelGenerator), nameof(LevelGenerator.PlayerSpawn));
            var replacement = AccessTools.Method(typeof(DeferSpawn), nameof(Spawn));
            var instructions = source.ToList();
            SpawnHookInstalled = instructions.Count(instruction => instruction.Calls(spawn)) == 1;
            if (!SpawnHookInstalled)
                return instructions;

            int index = instructions.FindIndex(instruction => instruction.Calls(spawn));
            instructions[index].opcode = OpCodes.Ldarg_0;
            instructions[index].operand = null;
            instructions.Insert(index + 1, new CodeInstruction(OpCodes.Call, replacement));
            return instructions;
        }

        private static void Spawn(LevelGenerator scene, PlayerAvatar avatar)
        {
            if (!IsSupported || LateJoining.Instance?.QueueSpawn(scene, avatar) != true)
                scene.PlayerSpawn();
        }
    }

    [HarmonyPatch(typeof(LevelGenerator), nameof(LevelGenerator.PlayerSpawn))]
    private static class SpawnRoster
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> source)
        {
            FieldInfo roster = AccessTools.Field(typeof(GameDirector), nameof(GameDirector.PlayerList));
            var replacement = AccessTools.Method(typeof(SpawnRoster), nameof(GetPlayers));
            var instructions = source.ToList();
            RosterHookInstalled = instructions.Count(instruction => instruction.LoadsField(roster)) == 3;
            if (!RosterHookInstalled)
                return instructions;

            foreach (var instruction in instructions.Where(instruction => instruction.LoadsField(roster)))
            {
                instruction.opcode = OpCodes.Call;
                instruction.operand = replacement;
            }
            return instructions;
        }

        private static List<PlayerAvatar> GetPlayers(GameDirector director) =>
            LateJoining.Instance?.GetSpawnPlayers(director) ?? director.PlayerList;
    }

    private static bool RosterHookInstalled;
    private static bool SpawnHookInstalled;
    private static bool PrefabHookInstalled;
    private static bool SceneHookInstalled;
    internal static bool IsSupported => RosterHookInstalled && SpawnHookInstalled && PrefabHookInstalled && SceneHookInstalled;
}
