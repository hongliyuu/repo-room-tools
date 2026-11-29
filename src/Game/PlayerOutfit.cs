using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Photon.Pun;
using RoomTools.Features.Players;

namespace RoomTools.Game;

internal static class PlayerOutfit
{
    private static readonly FieldInfo? Equipped = AccessTools.Field(typeof(PlayerCosmetics), "cosmeticEquipped");
    private static readonly FieldInfo? Asset = AccessTools.Field(typeof(Cosmetic), "cosmeticAsset");
    private static readonly FieldInfo? Colors = AccessTools.Field(typeof(PlayerCosmetics), "colorsEquipped");
    private static readonly FieldInfo? Unlocked = AccessTools.Field(typeof(MetaManager), "cosmeticUnlocks");
    private static readonly FieldInfo? ProfileReady = AccessTools.Field(typeof(MetaManager), "saveReady");
    private static readonly FieldInfo? ProfileItems = AccessTools.Field(typeof(MetaManager), "cosmeticEquipped");
    private static readonly FieldInfo? ProfileColors = AccessTools.Field(typeof(MetaManager), "colorsEquipped");

    internal static bool CanSelect(PlayerSummary selected) => PhotonNetwork.InRoom && selected.AvatarId != 0
        && selected.ActorNumber > 0 && selected.ActorNumber != PhotonNetwork.LocalPlayer?.ActorNumber;

    internal static (bool Changed, int Items, int Skipped)? TryCopy(PlayerSummary selected)
    {
        if (!CanSelect(selected))
            return null;

        var source = PlayerRoster.ResolveAvatar(selected);
        var self = SemiFunc.PlayerGetLocal();
        var meta = MetaManager.instance;
        if (!source || !source.playerCosmetics || !self || !self.photonView || !self.photonView.IsMine
            || !self.playerCosmetics || !meta || meta.cosmeticAssets == null || meta.colors == null)
            return null;

        var requested = ReadEquipped(source.playerCosmetics, meta.cosmeticAssets);
        var current = ReadEquipped(self.playerCosmetics, meta.cosmeticAssets);
        if (requested == null || current == null
            || Colors?.GetValue(source.playerCosmetics) is not int[] sourceColors
            || Colors.GetValue(self.playerCosmetics) is not int[] currentColors
            || Unlocked?.GetValue(meta) is not List<int> owned
            || ProfileReady?.GetValue(meta) is not true
            || ProfileItems?.GetValue(meta) is not List<int> profileItems
            || ProfileColors?.GetValue(meta) is not int[] profileColors
            || sourceColors.Length == 0 || sourceColors.Length != currentColors.Length
            || sourceColors.Length != profileColors.Length
            || currentColors.All(color => color < 0)
            || sourceColors.Any(color => color < 0 || color >= meta.colors.Count))
            return null;

        var items = requested.Where(id => id >= 0 && owned.Contains(id)).Distinct().ToList();
        var colors = (int[])sourceColors.Clone();
        bool itemsChanged = !current.ToHashSet().SetEquals(items);
        bool colorsChanged = !currentColors.SequenceEqual(colors);
        bool profileChanged = !profileItems.SequenceEqual(items) || !profileColors.SequenceEqual(colors);

        if (itemsChanged)
            self.playerCosmetics.SetupCosmetics(true, false, items);
        if (itemsChanged || colorsChanged)
            self.playerCosmetics.SetupColors(true, colors);

        var applied = ReadEquipped(self.playerCosmetics, meta.cosmeticAssets);
        if (applied == null || !applied.ToHashSet().SetEquals(items)
            || Colors.GetValue(self.playerCosmetics) is not int[] appliedColors || !appliedColors.SequenceEqual(colors))
            return null;

        if (profileChanged)
        {
            // The vanilla preset buttons capture the profile's equipped items and colors.
            profileItems.Clear();
            profileItems.AddRange(items);
            colors.CopyTo(profileColors, 0);
            meta.CosmeticPreviewSet(false);
            meta.Save();
        }

        var expressions = PlayerExpressionsUI.instance;
        if (expressions && expressions.playerAvatarVisuals && expressions.playerAvatarVisuals.playerCosmetics)
        {
            var portrait = expressions.playerAvatarVisuals.playerCosmetics;
            portrait.SetupCosmetics(false, false, items);
            portrait.SetupColors(false, colors);
        }

        return (itemsChanged || colorsChanged || profileChanged, items.Count, requested.Count - items.Count);
    }

    private static List<int>? ReadEquipped(PlayerCosmetics cosmetics, List<CosmeticAsset> catalog)
    {
        if (Asset == null || Equipped?.GetValue(cosmetics) is not List<Cosmetic> mounted)
            return null;

        var equipped = new List<int>(mounted.Count);
        foreach (var part in mounted)
        {
            if (part)
                equipped.Add(Asset.GetValue(part) is CosmeticAsset asset && asset ? catalog.IndexOf(asset) : -1);
        }
        return equipped;
    }
}
