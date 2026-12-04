using System.Collections;
using System.Collections.Generic;
using HarmonyLib;
using Photon.Pun;
using UnityEngine;

namespace RoomTools.Game;

internal sealed partial class ManualExtraction
{
    // 生成箱带有独立标记，和手动提取按钮、原版箱子区分。
    private static bool IsSpawnedBox(CosmeticWorldObject box) =>
        box && box.TryGetComponent(out PhotonView view) && view.ViewID != 0
        && view.InstantiationData is { Length: 1 } data
        && data[0] is string marker && marker == SceneSpawning.SpawnMarker;

    // 生成的箱子进入提取区后，等客机本地 inExtraction 同步再发 ExtractRPC。
    // 纯原版队友的 ExtractRPC 首行会检查 inExtraction，过早发送会直接返回、没有奖励。
    [HarmonyPatch(typeof(CosmeticWorldObject), nameof(CosmeticWorldObject.Extract))]
    private static class SpawnedBoxExtraction
    {
        private static readonly HashSet<int> Pending = new();
        private static readonly HashSet<int> Releasing = new();

        private static bool Prefix(CosmeticWorldObject __instance)
        {
            if (!GameManager.Multiplayer() || !PhotonNetwork.IsMasterClient
                || IsButton(__instance) || !IsSpawnedBox(__instance)
                || !__instance.TryGetComponent(out PhotonView view) || view.ViewID == 0)
                return true;

            if (Releasing.Remove(view.ViewID))
                return true;
            if (Pending.Contains(view.ViewID))
                return false;

            Pending.Add(view.ViewID);
            __instance.StartCoroutine(Delay(__instance, view.ViewID));
            return false;
        }

        private static IEnumerator Delay(CosmeticWorldObject box, int viewId)
        {
            yield return new WaitForSecondsRealtime(0.75f);
            try
            {
                if (box && BoxInExtraction(box))
                {
                    Releasing.Add(viewId);
                    box.Extract();
                }
            }
            finally
            {
                Pending.Remove(viewId);
                Releasing.Remove(viewId);
            }
        }
    }

    // 开关只对带标记的生成箱生效，跳过原版饰品箱数量上限。
    // 原版客机没有这个补丁，仍会按原版上限处理，所以提示里必须说明只对装了本模组的客户端生效。
    [HarmonyPatch(typeof(CosmeticWorldObject), "ExtractRPC")]
    private static class UnlimitedSpawnedBoxExtraction
    {
        private static bool Prefix(CosmeticWorldObject __instance, PhotonMessageInfo _info)
        {
            if (instance is not { } manual
                || RoomStateSync.Read(manual.UnlimitedSpawnedBoxes) is not true
                || !IsSpawnedBox(__instance)
                || !SemiFunc.MasterOnlyRPC(_info))
                return true;

            if (CosmeticWorldObjectUI.instance is { } ui)
                ui.Add(__instance.rarity);
            if (RoundDirector.instance is { } director)
                director.CosmeticWorldObjectExtracted(__instance.rarity);
            return false;
        }
    }
}
