using System;
using System.Collections.Generic;
using System.Linq;
using RoomTools.Localization;
using UnityEngine;

namespace RoomTools.Game;

internal static class SpawnCatalog
{
    internal enum Kind { Equipment, Vehicles, Valuables, Enemies }

    internal sealed class Entry
    {
        internal Entry(Kind kind, string name, string category, PrefabRef[] prefabs, Item? item = null)
        {
            Kind = kind;
            Name = name;
            Category = category;
            Prefabs = prefabs;
            Item = item;
        }

        internal Kind Kind { get; }
        internal string Name { get; }
        internal string Category { get; }
        internal PrefabRef[] Prefabs { get; }
        internal Item? Item { get; }

        internal string EnemyType => Prefabs.FirstOrDefault(prefab =>
            prefab.Prefab && prefab.Prefab.GetComponent<EnemyParent>())?.ResourcePath ?? Prefabs[0].ResourcePath;

        internal string DisplayName(UiText text) => Kind == Kind.Enemies
            ? text.EnemyName(Prefabs.Select(prefab => prefab.Prefab)
                .Where(asset => asset).Select(asset => asset.GetComponent<EnemyParent>())
                .FirstOrDefault(parent => parent), Name)
            : text.ItemName(Name, Item);
    }

    internal static IEnumerable<Entry> Read(Kind kind) => kind switch
    {
        Kind.Equipment => ReadEquipment(),
        Kind.Vehicles => ReadVehicles(),
        Kind.Valuables => ReadValuables(),
        _ => ReadEnemies()
    };

    // 载具页只展示装备目录里的推车和载具，生成流程与装备一致。
    private static IEnumerable<Entry> ReadVehicles()
    {
        foreach (var entry in ReadEquipment())
            if (entry.Category == "sceneItemsVehicles")
                yield return new Entry(Kind.Vehicles, entry.Name, entry.Category, entry.Prefabs, entry.Item);
    }

    private static IEnumerable<Entry> ReadEquipment()
    {
        if (!StatsManager.instance || StatsManager.instance.itemDictionary == null)
            yield break;

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in StatsManager.instance.itemDictionary.Values)
        {
            // 装备目录允许模组/AssetBundle 武器；生成仍要求客户端有对应资源。
            if (!item || item.disabled || item.status != Item.Status.Finalized || !item.physicalItem
                || !seen.Add(item.prefab.ResourcePath))
                continue;

            string category = item.itemType switch
            {
                SemiFunc.itemType.healthPack => "spawnMedical",
                SemiFunc.itemType.gun => "spawnGuns",
                SemiFunc.itemType.melee => "spawnMelee",
                SemiFunc.itemType.launcher => "spawnLaunchers",
                SemiFunc.itemType.grenade => "spawnGrenades",
                SemiFunc.itemType.mine => "spawnMines",
                SemiFunc.itemType.drone => "itemBatteryDrones",
                SemiFunc.itemType.item_upgrade or SemiFunc.itemType.player_upgrade => "spawnUpgrades",
                SemiFunc.itemType.cart or SemiFunc.itemType.pocket_cart or SemiFunc.itemType.vehicle => "sceneItemsVehicles",
                SemiFunc.itemType.power_crystal => "spawnPower",
                _ => "itemBatteryTools"
            };
            yield return new Entry(Kind.Equipment, item.prefab.PrefabName, category, new[] { item.prefab }, item);
        }
    }

    private static IEnumerable<Entry> ReadValuables()
    {
        if (!RunManager.instance || RunManager.instance.levels == null)
            yield break;

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var assets = AssetManager.instance;
        if (assets)
        {
            foreach (var orb in new[] { assets.enemyValuableSmall, assets.enemyValuableMedium, assets.enemyValuableBig })
            {
                if (!orb || !orb.TryGetComponent<EnemyValuable>(out _))
                    continue;

                // EnemyParent.Despawn uses this resource path for the stock networked drop.
                var prefab = new PrefabRef();
                prefab.SetPrefab(orb, $"Valuables/{orb.name}");
                if (seen.Add(prefab.ResourcePath))
                    yield return new Entry(Kind.Valuables, prefab.PrefabName, "sceneItemsOrbs", new[] { prefab });
            }
        }

        foreach (var setup in ReadCosmeticBoxes())
        {
            var prefab = setup.prefab;
            if (seen.Add(prefab.ResourcePath))
                yield return new Entry(Kind.Valuables, prefab.PrefabName, "spawnCosmeticBoxes", new[] { prefab });
        }

        foreach (var level in RunManager.instance.levels)
        {
            if (!level || level.ValuablePresets == null)
                continue;

            foreach (var preset in level.ValuablePresets)
            {
                if (!preset)
                    continue;

                foreach (var (category, prefabs) in new[]
                {
                    ("spawnTiny", preset.tiny), ("spawnSmall", preset.small), ("spawnMedium", preset.medium),
                    ("spawnBig", preset.big), ("spawnWide", preset.wide), ("spawnTall", preset.tall),
                    ("spawnVeryTall", preset.veryTall)
                })
                {
                    if (prefabs == null)
                        continue;
                    foreach (var prefab in prefabs)
                        if (IsVanilla(prefab) && seen.Add(prefab.ResourcePath))
                            yield return new Entry(Kind.Valuables, prefab.PrefabName, category, new[] { prefab });
                }
            }
        }
    }

    internal static IEnumerable<ValuableDirector.CosmeticWorldObjectSetup> ReadCosmeticBoxes()
    {
        if (!ValuableDirector.instance || ValuableDirector.instance.cosmeticWorldObjectSetups == null)
            yield break;

        foreach (var setup in ValuableDirector.instance.cosmeticWorldObjectSetups)
            if (setup != null && IsVanilla(setup.prefab) && setup.prefab.Prefab is { } asset && asset
                && asset.TryGetComponent<CosmeticWorldObject>(out _))
                yield return setup;
    }

    private static IEnumerable<Entry> ReadEnemies()
    {
        var director = EnemyDirector.instance;
        if (!director)
            yield break;

        var seen = new HashSet<EnemySetup>();
        foreach (var (category, setups) in new[]
        {
            ("spawnEnemyLow", director.enemiesDifficulty1), ("spawnEnemyMedium", director.enemiesDifficulty2),
            ("spawnEnemyHigh", director.enemiesDifficulty3)
        })
        {
            if (setups == null)
                continue;
            foreach (var setup in setups)
                if (setup && setup.status == EnemySetup.Status.Finalized && seen.Add(setup)
                    && setup.spawnObjects is { Count: > 0 } prefabs && prefabs.All(IsVanilla))
                    yield return new Entry(Kind.Enemies, setup.name, category, prefabs.ToArray());
        }
    }

    // Vanilla clients can load these Resources paths without registering a mod asset bundle.
    private static bool IsVanilla(PrefabRef? prefab) => prefab != null
        && !string.IsNullOrEmpty(prefab.ResourcePath) && !string.IsNullOrEmpty(prefab.PrefabName)
        && !prefab.ResourcePath.StartsWith("AssetBundles/", StringComparison.OrdinalIgnoreCase);
}
