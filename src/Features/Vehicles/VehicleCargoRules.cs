using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using HarmonyLib;
using Photon.Pun;
using RoomTools.Game;
using UnityEngine;

namespace RoomTools.Features.Vehicles;
internal sealed partial class VehicleCargoRules
{
    internal const int MaximumCargoRangeMultiplier = 30;

    private static VehicleCargoRules? instance;
    private readonly ConditionalWeakTable<PhysGrabObjectComponentInsideBoxChecker,
        Dictionary<int, (Vector3 Center, Quaternion Rotation, float Time, int Multiplier)>> scanHistory = new();
    internal ConfigEntry<int> CargoRangeMultiplier { get; }
    internal ConfigEntry<bool> LimitSize { get; }
    internal ConfigEntry<bool> UseOriginalCargoValueLimit { get; }
    internal ConfigEntry<bool> AbsorbHeldItems { get; }
    internal ConfigEntry<bool> AbsorbCartItems { get; }

    internal VehicleCargoRules(ConfigFile config)
    {
        CargoRangeMultiplier = config.Bind("Vehicles", "CargoRangeMultiplier", 1,
            new ConfigDescription("Detection range multiplier for enclosed cargo compartments in all directions.",
                new AcceptableValueRange<int>(1, MaximumCargoRangeMultiplier)));
        LimitSize = config.Bind("Vehicles", "LimitCargoSize", true, "Use original cargo size checks.");
        UseOriginalCargoValueLimit = config.Bind("Vehicles", "UseOriginalCargoValueLimit", true, "Use the original cargo value limit.");
        AbsorbHeldItems = config.Bind("Vehicles", "AbsorbHeldItems", false,
            "Allow enclosed cargo to absorb items currently held by players.");
        AbsorbCartItems = config.Bind("Vehicles", "AbsorbCartItems", false,
            "Allow enclosed cargo to absorb items inside hand carts.");
    }

    internal bool CanConfigure => instance == this && (RoomControls.CurrentRoom == null || RoomControls.HostRoom != null
        || RoomAdmins.CanAdminRequest);

    private static VehicleCargoRules? HostRules =>
        GameManager.instance && SemiFunc.IsMasterClientOrSingleplayer() ? instance : null;

    // 货舱扫描、吸入和结算组成一组，装卸时一起生效。
    internal void Install(Harmony harmony)
    {
        harmony.PatchAll(typeof(CargoRange));
        harmony.PatchAll(typeof(CargoRange.SizeFilter));
        harmony.PatchAll(typeof(Cargo));
        harmony.PatchAll(typeof(CargoIntake));
        harmony.PatchAll(typeof(CargoIntake.KeepHatchOpen));
        harmony.PatchAll(typeof(CargoCompletion));
        harmony.PatchAll(typeof(CargoFull));
        harmony.PatchAll(typeof(SuppressSoftLockForCargo));
        instance = this;
        SceneItems.VehicleMoved += ForgetScan;
    }

    internal void Uninstall()
    {
        SceneItems.VehicleMoved -= ForgetScan;
        instance = null;
    }

    // 传送后从新位置开始扫描，避免把两个位置之间当成开车经过的路线。
    internal static void ForgetScan(PhysGrabObject obj)
    {
        if (instance is { } rules && obj.TryGetComponent<ItemVehicle>(out var vehicle)
            && vehicle.valuableBox && vehicle.valuableBox.boxChecker)
            rules.scanHistory.Remove(vehicle.valuableBox.boxChecker);
    }

}
