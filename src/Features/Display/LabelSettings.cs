using BepInEx;
using BepInEx.Configuration;
using UnityEngine;

namespace RoomTools.Features.Display;

internal sealed class LabelSettings
{
    internal enum Kind { Teammate, Equipment, Valuable, Enemy, Vehicle, Extraction, Truck }

    internal sealed class Category
    {
        internal Category(ConfigFile config, string section, string key, string caption, string defaultColor)
        {
            Caption = caption;
            Enabled = config.Bind(section, key + "Enabled", true);
            Distance = config.Bind(section, key + "Distance", 35,
                new ConfigDescription("Maximum label distance in metres.", new AcceptableValueRange<int>(5, 150)));
            ThroughWalls = config.Bind(section, key + "ThroughWalls", true);
            TextColor = config.Bind(section, key + "Color", defaultColor, "Label color in #RRGGBB format.");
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
            Distance = config.Bind(section, "ShowDistance", false);
            Health = config.Bind(section, "ShowPlayerHealth", false);
            EnemyHealth = config.Bind(section, "ShowEnemyHealth", true);
            Status = config.Bind(section, "ShowStatus", false);
            Value = config.Bind(section, "ShowValuableAmount", false);
            Battery = config.Bind(section, "ShowBattery", false);
            // Keep the existing key so saved preferences survive the expanded filter.
            HideTruckItems = config.Bind(section, "HideTruckWeapons", false,
                "Hide item and vehicle labels inside the truck.");
            HideCartItems = config.Bind(section, "HideCartItems", false,
                "Hide item labels inside handcarts.");
            Categories = new[]
            {
                new Category(config, section, "Teammates", "labelsTeammates", "#8FE9AD"),
                new Category(config, section, "Equipment", "sceneItemsEquipment", "#90C9FF"),
                new Category(config, section, "Valuables", "sceneItemsValuables", "#FFD16B"),
                new Category(config, section, "Enemies", "spawnEnemies", "#FF4D4D"),
                new Category(config, section, "Vehicles", "sceneItemsVehicles", "#79E4E6"),
                new Category(config, section, "Extraction", "extractionPoints", "#D5AEFF"),
                new Category(config, section, "Truck", "roomTruck", "#F5EDC3")
            };
        }

        internal ConfigEntry<bool> Enabled { get; }
        internal ConfigEntry<bool> Distance { get; }
        internal ConfigEntry<bool> Health { get; }
        internal ConfigEntry<bool> EnemyHealth { get; }
        internal ConfigEntry<bool> Status { get; }
        internal ConfigEntry<bool> Value { get; }
        internal ConfigEntry<bool> Battery { get; }
        internal ConfigEntry<bool> HideTruckItems { get; }
        internal ConfigEntry<bool> HideCartItems { get; }
        internal Category[] Categories { get; }

        internal bool Includes(Kind kind) => Enabled.Value && Categories[(int)kind].Enabled.Value;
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
