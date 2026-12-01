using System.Collections.Generic;
using BepInEx;
using BepInEx.Configuration;
using UnityEngine;

namespace RoomTools.Features.Display;

internal sealed class LabelSettings
{
    internal enum Kind { Teammate, Equipment, Valuable, Enemy, Vehicle, Extraction, Truck }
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
            var detailPreferencesMigrated = config.Bind(section, "CategoryDetailsMigrated", false,
                "Tracks migration from mode-wide label details to per-category choices.");
            var distance = (Detail.Distance, Previous("ShowDistance"));
            var status = (Detail.Status, Previous("ShowStatus"));
            var battery = (Detail.Battery, Previous("ShowBattery"));
            // Keep the existing key so saved preferences survive the expanded filter.
            HideTruckItems = config.Bind(section, "HideTruckWeapons", false,
                "Hide item and vehicle labels inside the truck.");
            HideCartItems = config.Bind(section, "HideCartItems", false,
                "Hide item labels inside handcarts.");
            Categories = new[]
            {
                new Category(config, section, "Teammates", "labelsTeammates", "#8FE9AD", distance,
                    (Detail.Health, Previous("ShowPlayerHealth")), status),
                new Category(config, section, "Equipment", "sceneItemsEquipment", "#90C9FF", distance, battery),
                new Category(config, section, "Valuables", "sceneItemsValuables", "#FFD16B", distance,
                    (Detail.Value, Previous("ShowValuableAmount"))),
                new Category(config, section, "Enemies", "spawnEnemies", "#FF4D4D", distance,
                    (Detail.Health, Previous("ShowEnemyHealth", defaultValue: true))),
                new Category(config, section, "Vehicles", "sceneItemsVehicles", "#79E4E6", distance, battery),
                new Category(config, section, "Extraction", "extractionPoints", "#D5AEFF", distance, status),
                new Category(config, section, "Truck", "roomTruck", "#F5EDC3", distance)
            };
            detailPreferencesMigrated.Value = true;

            bool Previous(string key, bool defaultValue = false) => detailPreferencesMigrated.Value
                ? defaultValue : config.Bind(section, key, defaultValue).Value;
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
        var enemyColorUpdated = config.Bind("Labels", "EnemyColorDefaultUpdated", false,
            "Tracks migration to the red default enemy label color.");
        if (!enemyColorUpdated.Value)
        {
            UpdateEnemyColor(Always);
            UpdateEnemyColor(Scan);
            enemyColorUpdated.Value = true;
        }
        ScanDuration = config.Bind("Labels.Scan", "Duration", 5,
            new ConfigDescription("How long scanned labels remain visible in seconds.", new AcceptableValueRange<int>(1, 15)));
        ScanShortcut = config.Bind("Input", "ScanLabels", new KeyboardShortcut(KeyCode.F),
            "Keyboard shortcut to scan for nearby targets.");
        var scanDefaultUpdated = config.Bind("Input", "ScanDefaultUpdated", false,
            "Tracks the one-time migration from the original F7 scan default.");
        if (!scanDefaultUpdated.Value)
        {
            if (ScanShortcut.Value.Equals(new KeyboardShortcut(KeyCode.F7)))
                ScanShortcut.Value = new KeyboardShortcut(KeyCode.F);
            scanDefaultUpdated.Value = true;
        }

        static void UpdateEnemyColor(Mode mode)
        {
            var color = mode.Categories[(int)Kind.Enemy].TextColor;
            if (string.Equals(color.Value, "#FF8A8F", System.StringComparison.OrdinalIgnoreCase))
                color.Value = (string)color.DefaultValue;
        }
    }

    internal Mode Always { get; }
    internal Mode Scan { get; }
    internal ConfigEntry<int> ScanDuration { get; }
    internal ConfigEntry<KeyboardShortcut> ScanShortcut { get; }
}
