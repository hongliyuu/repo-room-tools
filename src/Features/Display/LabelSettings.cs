using System.Collections.Generic;
using BepInEx;
using BepInEx.Configuration;
using UnityEngine;

namespace RoomTools.Features.Display;

internal sealed class LabelSettings
{
    internal enum Kind { Teammate, Equipment, Valuable, Cosmetics, Enemy, Vehicle, Extraction, Truck }
    internal enum Detail { Distance, Health, Status, Value, Battery }

    internal sealed class Category
    {
        internal Category(ConfigFile config, string section, string key, string caption, string defaultColor,
            params (Detail Field, bool Enabled)[] fields)
        {
            Caption = caption;
            Enabled = config.Bind(section, key + "Enabled", true);
            Distance = config.Bind(section, key + "Distance", 35,
                new ConfigDescription("Maximum label distance in metres.", new AcceptableValueRange<int>(5, 150)));
            ThroughWalls = config.Bind(section, key + "ThroughWalls", true);
            TextColor = config.Bind(section, key + "Color", defaultColor, "Label color in #RRGGBB format.");
            foreach (var (field, enabled) in fields)
                details.Add(field, config.Bind(section, key + "Show" + field, enabled));
            TextColor.SettingChanged += (_, _) => RefreshTint();
            RefreshTint();

            void RefreshTint() => Tint = TryReadColor(TextColor.Value, out var color)
                || TryReadColor(defaultColor, out color) ? color : Color.white;
        }

        internal string Caption { get; }
        internal ConfigEntry<bool> Enabled { get; }
        internal ConfigEntry<int> Distance { get; }
        internal ConfigEntry<bool> ThroughWalls { get; }
        internal ConfigEntry<string> TextColor { get; }
        internal Color Tint { get; private set; }
        private readonly Dictionary<Detail, ConfigEntry<bool>> details = new();
        internal IReadOnlyDictionary<Detail, ConfigEntry<bool>> Details => details;
        internal bool Shows(Detail field) => details.TryGetValue(field, out var setting) && setting.Value;

        internal static bool TryReadColor(string value, out Color color)
        {
            color = Color.white;
            return value.Length == 7 && value[0] == '#' && ColorUtility.TryParseHtmlString(value, out color);
        }
    }

    internal sealed class Mode
    {
        internal Mode(ConfigFile config, string section)
        {
            Enabled = config.Bind(section, "Enabled", false);
            var distance = (Detail.Distance, false);
            var status = (Detail.Status, false);
            var battery = (Detail.Battery, false);
            HideTruckItems = config.Bind(section, "HideTruckItems", false,
                "Hide item and vehicle labels inside the truck.");
            HideCartItems = config.Bind(section, "HideCartItems", false,
                "Hide item labels inside handcarts.");
            Categories = new[]
            {
                new Category(config, section, "Teammates", "labelsTeammates", "#8FE9AD", distance,
                    (Detail.Health, false), status),
                new Category(config, section, "Equipment", "sceneItemsEquipment", "#90C9FF", distance, battery),
                new Category(config, section, "Valuables", "sceneItemsValuables", "#FFD16B", distance,
                    (Detail.Value, false)),
                new Category(config, section, "Cosmetics", "sceneItemsCosmetics", "#FF9FF3", distance),
                new Category(config, section, "Enemies", "spawnEnemies", "#FF4D4D", distance,
                    (Detail.Health, true)),
                new Category(config, section, "Vehicles", "sceneItemsVehicles", "#79E4E6", distance, battery,
                    (Detail.Value, true)),
                new Category(config, section, "Extraction", "extractionPoints", "#D5AEFF", distance, status),
                new Category(config, section, "Truck", "roomTruck", "#F5EDC3", distance)
            };
        }

        internal ConfigEntry<bool> Enabled { get; }
        internal ConfigEntry<bool> HideTruckItems { get; }
        internal ConfigEntry<bool> HideCartItems { get; }
        internal Category[] Categories { get; }

        internal bool Includes(Kind kind) => Enabled.Value && Categories[(int)kind].Enabled.Value;
        internal bool Includes(Kind kind, Detail field) => Includes(kind) && Categories[(int)kind].Shows(field);
    }

    internal LabelSettings(ConfigFile config)
    {
        Always = new Mode(config, "Labels.Always");
        Scan = new Mode(config, "Labels.Scan");
        ScanDuration = config.Bind("Labels.Scan", "Duration", 3,
            new ConfigDescription("How long scanned labels remain visible in seconds.", new AcceptableValueRange<int>(1, 15)));
        ScanShareDiscovery = config.Bind("Labels.Scan", "ShareDiscovery", true,
            "Mark a scanned valuable as discovered for the whole team so it appears on everyone's native map.");
        HeightOffset = config.Bind("Labels", "HeightOffset", 0,
            new ConfigDescription("Vertical label offset in centimetres.", new AcceptableValueRange<int>(-100, 200)));
        ScanShortcut = config.Bind("Input", "ScanLabels", new KeyboardShortcut(KeyCode.F),
            "Keyboard shortcut to scan for nearby targets.");
    }

    internal Mode Always { get; }
    internal Mode Scan { get; }
    internal ConfigEntry<int> ScanDuration { get; }
    internal ConfigEntry<bool> ScanShareDiscovery { get; }
    internal ConfigEntry<int> HeightOffset { get; }
    internal ConfigEntry<KeyboardShortcut> ScanShortcut { get; }
}
