using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace RoomTools.Game;

[HarmonyPatch(typeof(ShopManager), "GetAllItemVolumesInScene")]
internal static class ShopFloorStock
{
    private const int FloorSlotLimit = 24;
    private const int GridRadius = 3;
    private const float SlotSpacing = 1.4f;
    private const float MaximumHeightDifference = 0.2f;

    private static void Postfix(ShopManager __instance)
    {
        if (!ShopStock.UsesExtraFloorSpace || !SemiFunc.RunIsShop() || !SemiFunc.IsMasterClientOrSingleplayer()
            || !__instance.extractionPoint)
            return;

        var shelves = __instance.itemVolumes.Where(slot => slot).ToArray();
        if (shelves.Length == 0)
            return;

        var floorStock = PlanFloorStock(__instance, shelves);
        if (floorStock.Length == 0)
            return;

        var spawnPoints = Object.FindObjectsByType<SpawnPoint>(FindObjectsSortMode.None);
        var bestPositions = new List<Vector3>();
        var bestFacing = Quaternion.identity;
        int terrain = LayerMask.GetMask("Default");
        int roomLayers = LayerMask.GetMask("RoomVolume");
        Physics.SyncTransforms();
        foreach (var shelf in shelves)
        {
            var anchor = shelf.transform;
            if (!SemiFunc.GetRoomVolumeAtPosition(anchor.position, out var room, out _) || room.Extraction)
                continue;

            var facing = Quaternion.Euler(0, anchor.eulerAngles.y, 0);
            int gridSize = GridRadius * 2 + 1;
            var grid = new Vector3?[gridSize, gridSize];
            for (int row = 0; row < gridSize; row++)
            {
                for (int column = 0; column < gridSize; column++)
                {
                    var offset = new Vector3(column - GridRadius, 0, row - GridRadius) * SlotSpacing;
                    var candidate = anchor.position + facing * offset;
                    if (!TryGetFloorSpot(candidate, room, terrain, roomLayers, out var position)
                        || (__instance.extractionPoint.position - position).sqrMagnitude < 9f
                        || spawnPoints.Any(spawn => spawn && (spawn.transform.position - position).sqrMagnitude < 2.25f)
                        || shelves.Any(slot => (slot.transform.position - position).sqrMagnitude < SlotSpacing * SlotSpacing))
                        continue;

                    grid[row, column] = position;
                }
            }

            var positions = FindStockBlock(grid, floorStock.Length);
            if (positions.Count <= bestPositions.Count)
                continue;
            bestPositions = positions;
            bestFacing = facing;
            if (bestPositions.Count == floorStock.Length)
                break;
        }

        for (int index = 0; index < bestPositions.Count; index++)
            AddSlot(__instance, bestPositions[index], bestFacing, floorStock[index]);
        Debug.Log($"RoomTools shop floor slots: added={bestPositions.Count}, requested={floorStock.Length}.");
    }

    private static List<Vector3> FindStockBlock(Vector3?[,] grid, int limit)
    {
        int rows = grid.GetLength(0);
        int columns = grid.GetLength(1);
        var best = new List<Vector3>(limit);
        for (int startRow = 0; startRow < rows; startRow++)
        {
            for (int startColumn = 0; startColumn < columns; startColumn++)
            {
                if (grid[startRow, startColumn] is not { } first)
                    continue;

                int width = columns - startColumn;
                for (int row = startRow; row < rows && width > 0; row++)
                {
                    int run = 0;
                    while (run < width && grid[row, startColumn + run] is { } spot
                        && Mathf.Abs(spot.y - first.y) <= MaximumHeightDifference)
                        run++;

                    width = run;
                    int count = Mathf.Min(limit, width * (row - startRow + 1));
                    if (count <= best.Count)
                        continue;

                    best.Clear();
                    for (int index = 0; index < count; index++)
                        best.Add(grid[startRow + index / width, startColumn + index % width].GetValueOrDefault());
                    if (best.Count == limit)
                        return best;
                }
            }
        }
        return best;
    }

    private static SemiFunc.itemVolume[] PlanFloorStock(ShopManager shop, ItemVolume[] shelves)
    {
        var pendingStock = new[]
        {
            CountCandidates(shop.potentialItems, shop.itemSpawnTargetAmount),
            CountCandidates(shop.potentialItemConsumables, shop.itemConsumablesAmount),
            CountCandidates(shop.potentialItemUpgrades, shop.itemUpgradesAmount),
            CountCandidates(shop.potentialItemHealthPacks, shop.itemHealthPacksAmount),
        };
        foreach (var slot in shelves)
        {
            // Match the original category priority before reserving any overflow space.
            for (int category = 0; category < pendingStock.Length; category++)
            {
                var (counts, remaining) = pendingStock[category];
                if (remaining <= 0 || !counts.TryGetValue(slot.itemVolume, out int count) || count <= 0)
                    continue;
                counts[slot.itemVolume] = count - 1;
                pendingStock[category].Remaining--;
                break;
            }
        }

        return pendingStock.SelectMany(category => category.Counts
                .Where(pair => FitsOnFloor(pair.Key))
                .SelectMany(pair => Enumerable.Repeat(pair.Key, pair.Value))
                .Take(category.Remaining))
            .Take(FloorSlotLimit).ToArray();
    }

    private static (Dictionary<SemiFunc.itemVolume, int> Counts, int Remaining) CountCandidates(List<Item> items, int target)
    {
        var counts = items.Where(item => item).GroupBy(item => item.itemVolume)
            .ToDictionary(group => group.Key, group => group.Count());
        return (counts, target);
    }

    private static void AddSlot(ShopManager shop, Vector3 position, Quaternion facing, SemiFunc.itemVolume size)
    {
        // The original shop handles pricing and network spawning for each added slot.
        var marker = new GameObject("RoomTools Shop Floor Slot");
        marker.transform.SetParent(shop.transform, worldPositionStays: false);
        marker.transform.SetPositionAndRotation(position, facing);
        var slot = marker.AddComponent<ItemVolume>();
        slot.itemVolume = size;
        shop.itemVolumes.Add(slot);
    }

    private static bool FitsOnFloor(SemiFunc.itemVolume size) => size is SemiFunc.itemVolume.small or SemiFunc.itemVolume.medium
        or SemiFunc.itemVolume.power_crystal or SemiFunc.itemVolume.upgrade or SemiFunc.itemVolume.healthPack;

    private static bool TryGetFloorSpot(Vector3 candidate, RoomVolume room, int terrain, int roomLayers, out Vector3 position)
    {
        position = default;
        if (!Physics.Raycast(candidate + Vector3.up * 0.25f, Vector3.down, out var hit, 3f, terrain,
                QueryTriggerInteraction.Ignore) || hit.normal.y < 0.9f)
            return false;

        var center = hit.point + Vector3.up * 0.55f;
        if (!SemiFunc.GetRoomVolumeAtPosition(center, out var floorRoom, out _) || floorRoom != room
            || Physics.OverlapSphere(center, 0.6f, roomLayers, QueryTriggerInteraction.Collide)
                .Any(collider => collider.GetComponentInParent<RoomVolume>() is { Extraction: true })
            || Physics.CheckBox(center, new Vector3(0.55f, 0.45f, 0.55f), Quaternion.identity,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            return false;

        position = hit.point + Vector3.up * 0.2f;
        return true;
    }
}
