using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx;
using BepInEx.Bootstrap;
using BepInEx.Configuration;

namespace RoomTools.Mods;

internal sealed class LoadedMod
{
    internal string Id { get; }
    internal string Name { get; }
    internal string Version { get; }
    internal ConfigFile? Config { get; }

    internal LoadedMod(string id, string name, string version, ConfigFile? config)
    {
        Id = id;
        Name = name;
        Version = version;
        Config = config;
    }
}

internal sealed class RecommendedMod
{
    internal string Name { get; }
    internal string Description { get; }
    internal string PluginId { get; }
    internal string Link { get; }

    internal RecommendedMod(string name, string description, string pluginId, string link)
    {
        Name = name;
        Description = description;
        PluginId = pluginId;
        Link = link;
    }
}

internal static class ModCatalog
{
    internal static IReadOnlyList<LoadedMod> ReadLoaded()
    {
        return Chainloader.PluginInfos.Values
            .Select(info => new LoadedMod(info.Metadata.GUID, info.Metadata.Name, info.Metadata.Version.ToString(),
                info.Instance is BaseUnityPlugin plugin ? plugin.Config : null))
            .OrderBy(mod => mod.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    internal static IReadOnlyList<RecommendedMod> Recommended { get; } = new[]
    {
        new RecommendedMod("CarryFriend", "背起队友。", "zichen.carryfriend",
            "https://thunderstore.io/c/repo/p/Zichen/CarryFriend/"),
        new RecommendedMod("ShrinkCart", "缩小购物车和撤离点物品。", "AngelcoMilk.ShrinkCart",
            "https://thunderstore.io/c/repo/p/AngelcoMilk/ShrinkCart/")
    };

    internal static bool IsInstalled(string pluginId) =>
        !string.IsNullOrWhiteSpace(pluginId) && Chainloader.PluginInfos.ContainsKey(pluginId);

}
