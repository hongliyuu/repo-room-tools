using Photon.Pun;
using Photon.Realtime;
using RoomTools.Features.Items;

namespace RoomTools.Game;

// 管理员只能发目标 ViewID，场景对象和权限由房主重新解析，避免客机直接操作宿主对象。
internal static class AdminWorldActions
{
    internal static bool Execute(Player sender, int viewId, RoomAdmins.WorldAction action)
    {
        var view = PhotonView.Find(viewId);
        if (!view)
            return false;
        if (action is RoomAdmins.WorldAction.EnemyKill or RoomAdmins.WorldAction.EnemyFreeze
            or RoomAdmins.WorldAction.EnemyProtect or RoomAdmins.WorldAction.EnemyGoTo
            or RoomAdmins.WorldAction.EnemyFreezeOn or RoomAdmins.WorldAction.EnemyFreezeOff)
        {
            var parent = view.GetComponentInParent<EnemyParent>();
            var body = parent ? parent.GetComponentInChildren<Enemy>() : view.GetComponentInChildren<Enemy>();
            var health = body ? body.GetComponent<EnemyHealth>() : parent ? parent.GetComponentInChildren<EnemyHealth>() : null;
            bool changed = action switch
            {
                RoomAdmins.WorldAction.EnemyKill => EnemyControls.TryKill(health),
                RoomAdmins.WorldAction.EnemyFreeze => EnemyControls.SetFrozen(parent, body, health,
                    !EnemyControls.IsFrozen(body)),
                RoomAdmins.WorldAction.EnemyFreezeOn => EnemyControls.SetFrozen(parent, body, health, true),
                RoomAdmins.WorldAction.EnemyFreezeOff => EnemyControls.SetFrozen(parent, body, health, false),
                RoomAdmins.WorldAction.EnemyProtect => EnemyControls.SetProtected(health,
                    !EnemyControls.IsProtected(health)),
                RoomAdmins.WorldAction.EnemyGoTo => PlayerRoster.TryMoveNear(body) == null,
                _ => false
            };
            if (changed && action == RoomAdmins.WorldAction.EnemyKill && parent)
                EnemyControls.PreventRespawnAfterMenuKill(parent);
            return changed;
        }

        if (!view.TryGetComponent<PhysGrabObject>(out var target) || !target || target.dead)
            return false;

        string? result = action switch
        {
            RoomAdmins.WorldAction.MoveToHost => SceneItems.TryMoveToHost(target),
            RoomAdmins.WorldAction.GoToPlayer => PlayerRoster.TryMoveNear(target),
            RoomAdmins.WorldAction.Recharge => SceneItems.TryRecharge(target),
            RoomAdmins.WorldAction.RestoreValue => SceneItemActions.TryRestoreValue(target),
            RoomAdmins.WorldAction.DeleteEquipment => SceneItemActions.TryDeleteEquipment(target),
            _ => "playerActionUnavailable"
        };
        return result == null;
    }
}
