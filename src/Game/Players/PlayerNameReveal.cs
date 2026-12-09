using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace RoomTools.Game;

// 小地图常显期间地图一直处于激活状态，原版 PlayerNameChecker 见到 Map.Instance.Active 会整体跳过，
// 队友名字因此不再出现。这里补回同样的近距离检测：频率、距离、层与遮挡判断都与原版一致。
internal static class PlayerNameReveal
{
    private const float RevealDistance = 15f;
    private const float RevealRadius = 0.25f;
    private static readonly FieldInfo? LabelField =
        AccessTools.Field(typeof(PlayerAvatar), "worldSpaceUIPlayerName");
    private static readonly FieldInfo? NamesEnabled =
        AccessTools.Field(typeof(GameplayManager), "playerNames");
    private static float nextCheck;

    internal static void Tick(float now, bool overlayActive)
    {
        // 原作只在关卡对局中检测名字；大厅与菜单场景即使残留地图激活状态也必须退出。
        if (!overlayActive || SemiFunc.MenuLevel() || !GameDirector.instance
            || GameDirector.instance.currentState != GameDirector.gameState.Main)
        {
            // 小地图收起或离开关卡后立刻恢复原版状态，下次打开时不必等满一个间隔。
            nextCheck = 0f;
            return;
        }
        if (now < nextCheck)
            return;
        nextCheck = now + 0.25f;
        Reveal();
    }

    private static void Reveal()
    {
        if (!GameplayManager.instance || NamesEnabled?.GetValue(GameplayManager.instance) is not true)
            return;

        var main = Camera.main;
        if (!main)
            return;

        var hits = Physics.SphereCastAll(main.transform.position, RevealRadius, main.transform.forward,
            RevealDistance, LayerMask.GetMask("PlayerVisuals"), QueryTriggerInteraction.Collide);
        var local = SemiFunc.PlayerAvatarLocal();
        var revealed = new List<PlayerAvatar>(hits.Length);
        foreach (var hit in hits)
        {
            var visuals = hit.collider ? hit.collider.GetComponentInParent<PlayerAvatarVisuals>() : null;
            if (visuals is not { playerAvatar: { } avatar } || !avatar)
                continue;
            if (avatar == local || revealed.Contains(avatar))
                continue;
            if (LabelField?.GetValue(avatar) is not WorldSpaceUIPlayerName label || !label)
                continue;

            Vector3 away = main.transform.position - hit.point;
            if (Physics.Raycast(hit.point, away, out _, away.magnitude,
                    (int)SemiFunc.LayerMaskGetVisionObstruct() - LayerMask.GetMask("Player"),
                    QueryTriggerInteraction.Collide))
                continue;

            // Show 需要连续命中累积到一秒才真正亮起，频率与原版对齐后才能保持同一手感。
            label.Show();
            revealed.Add(avatar);
        }
    }
}
