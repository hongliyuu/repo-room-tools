using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace RoomTools.Game;

internal static class ModalInputPatches
{
    // Keep native Escape handling from closing a game page before RoomTools handles the key.
    [HarmonyPatch(typeof(SemiFunc), nameof(SemiFunc.InputDown))]
    private static class MenuInput
    {
        private static bool Prefix(InputKey __0, ref bool __result)
        {
            bool closesMenu = __0 is InputKey.Menu or InputKey.Back;
            if (!NativeMenu.BlocksGameInput && !(closesMenu && NativeMenu.Window?.IsOpen == true))
                return true;

            __result = false;
            return false;
        }
    }

    // Unity UI receives its own events. Block the game queries that read the same input independently.
    [HarmonyPatch]
    private static class ButtonInput
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.DeclaredMethod(typeof(SemiFunc), nameof(SemiFunc.UIMouseHover));
            yield return AccessTools.DeclaredMethod(typeof(InputManager), nameof(InputManager.KeyDown));
            yield return AccessTools.DeclaredMethod(typeof(InputManager), nameof(InputManager.KeyUp));
            yield return AccessTools.DeclaredMethod(typeof(InputManager), nameof(InputManager.KeyHold));
            yield return AccessTools.DeclaredMethod(typeof(InputManager), nameof(InputManager.IsUIClickFromKeyboardThisFrame));
        }

        private static bool Prefix(ref bool __result)
        {
            if (!NativeMenu.BlocksGameInput)
                return true;

            __result = false;
            return false;
        }
    }

    [HarmonyPatch]
    private static class MouseAxes
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.DeclaredMethod(typeof(InputManager), nameof(InputManager.GetScrollY));
            yield return AccessTools.DeclaredMethod(typeof(InputManager), nameof(InputManager.GetMouseX));
            yield return AccessTools.DeclaredMethod(typeof(InputManager), nameof(InputManager.GetMouseY));
        }

        private static bool Prefix(ref float __result)
        {
            if (!NativeMenu.BlocksGameInput)
                return true;

            __result = 0;
            return false;
        }
    }

    [HarmonyPatch(typeof(InputManager), nameof(InputManager.GetUINavigate))]
    private static class MenuNavigation
    {
        private static bool Prefix(ref Vector2 __result)
        {
            if (!NativeMenu.BlocksGameInput)
                return true;

            __result = Vector2.zero;
            return false;
        }
    }

    [HarmonyPatch]
    private static class NativeMenuControls
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.DeclaredMethod(typeof(MenuButton), "ButtonClicked");
            yield return AccessTools.DeclaredMethod(typeof(MenuButton), "OnSelect");
            yield return AccessTools.DeclaredMethod(typeof(MenuSlider), "PointerLogic");
            yield return AccessTools.DeclaredMethod(typeof(MenuScrollBox), "Update");
        }

        private static bool Prefix() => !NativeMenu.BlocksGameInput;
    }
}
