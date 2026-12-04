using System.Collections.Generic;
using Photon.Pun;
using Photon.Realtime;

namespace RoomTools.Game;

internal sealed partial class TeamUpgrades
{
    // 中途加入者完成生成后补发有效的升级数据；升级道具不因上限被禁用，使用后由 FinishPurchase 压回上限。
    internal void SyncFinishingArrival(PlayerAvatar avatar, Player player)
    {
        if (!RequiresPlayerIdentity)
            return;
        string id = SemiFunc.PlayerGetSteamID(avatar);
        if (string.IsNullOrEmpty(id))
            return;
        PreparePlayer(avatar);
        var view = PunManager.instance.GetComponent<PhotonView>();
        for (int i = 0; i < Attributes.Length; i++)
        {
            // 共享升级开启时，即使某个属性没有单独编辑过，也要把 PreparePlayer 算出的队内等级补发给后来者。
            if (!Shared && !rules[i].TeamLevel.HasValue && rules[i].Limit == 0
                && !HasTemporary(i, id))
                continue;
            var attribute = Attributes[i];
            int level = attribute.Levels(StatsManager.instance).GetValueOrDefault(id);
            view.RPC(nameof(PunManager.UpdateStatRPC), player, attribute.Stat, id, level);
        }
        logger.LogInfo($"Team upgrade sync: actor={player.ActorNumber}, shared={Shared}, attributes={Attributes.Length}.");
    }
}
