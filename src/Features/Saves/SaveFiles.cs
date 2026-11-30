using System;
using System.IO;

namespace RoomTools.Features.Saves;

internal static class SaveFiles
{
    internal static string SlotDirectory(string gameData, string slot)
    {
        string root = Path.Combine(gameData, "saves");
        var directory = SlotPath(gameData, slot);
        RequireRegularPath(root);
        RequireRegularPath(directory);
        return directory;
    }

    internal static bool HasCheckpoint(string gameData, string slot) =>
        File.Exists(Path.Combine(SlotPath(gameData, slot), slot + ".es3"));

    private static string SlotPath(string gameData, string slot)
    {
        if (!slot.StartsWith("REPO_SAVE_", StringComparison.Ordinal) || !IsFileName(slot))
            throw new InvalidDataException("Invalid save slot name.");
        return Path.Combine(gameData, "saves", slot);
    }

    internal static string RemoveFromGame(string gameData, string slot)
    {
        var source = SlotDirectory(gameData, slot);
        var archiveRoot = EnsureArchiveDirectory(gameData);
        string removed = Path.Combine(archiveRoot, $"Removed-{ArchiveName(slot)}");
        Directory.CreateDirectory(removed);
        string destination = Path.Combine(removed, slot);
        Directory.Move(source, destination);
        return destination;
    }

    private static string EnsureArchiveDirectory(string gameData)
    {
        string root = Path.Combine(gameData, "RoomTools", "SaveBackups");
        if (Directory.Exists(Path.GetDirectoryName(root)))
            RequireRegularPath(Path.GetDirectoryName(root)!);
        Directory.CreateDirectory(root);
        RequireRegularPath(root);
        return root;
    }

    private static string ArchiveName(string slot) => $"{slot}-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}";

    private static bool IsFileName(string name) => !string.IsNullOrEmpty(name)
        && name == Path.GetFileName(name) && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0
        && !name.EndsWith(".", StringComparison.Ordinal) && !name.EndsWith(" ", StringComparison.Ordinal);

    private static void RequireRegularPath(string path)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Save paths must not be junctions or symbolic links.");
    }
}
