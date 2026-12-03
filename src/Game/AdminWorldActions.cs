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
        if (!view || !view.TryGetComponent<PhysGrabObject>(out var target) || !target || target.dead)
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
