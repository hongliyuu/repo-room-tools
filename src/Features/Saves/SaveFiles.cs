using System;
using System.IO;

namespace RoomTools.Features.Saves;

internal static class SaveFiles
{
    internal static bool HasCheckpoint(string gameData, string slot) =>
        File.Exists(Path.Combine(SlotPath(gameData, slot), slot + ".es3"));

    private static string SlotPath(string gameData, string slot)
    {
        if (!slot.StartsWith("REPO_SAVE_", StringComparison.Ordinal) || !IsFileName(slot))
            throw new InvalidDataException("Invalid save slot name.");
        return Path.Combine(gameData, "saves", slot);
    }

    private static bool IsFileName(string name) => !string.IsNullOrEmpty(name)
        && name == Path.GetFileName(name) && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0
        && !name.EndsWith(".", StringComparison.Ordinal) && !name.EndsWith(" ", StringComparison.Ordinal);
}
