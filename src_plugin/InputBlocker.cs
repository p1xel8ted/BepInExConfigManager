using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UniverseLib;

namespace ConfigManager
{
    /// <summary>
    /// Blocks game input while the ConfigManager UI is open.
    /// Patches Unity's legacy Input class and disables new Input System action maps.
    /// </summary>
    internal static class InputBlocker
    {
        static bool initialized;
        static bool blocking;

        // New Input System
        static Type t_InputActionAsset;
        static Type t_PlayerInput;

        static readonly List<object> disabledActionMaps = new();

        internal static bool IsBlocking => blocking;

        internal static void Init()
        {
            if (initialized) return;
            initialized = true;

            try
            {
                PatchLegacyInput();
                TryInitNewInputSystem();
            }
            catch (Exception ex)
            {
                ConfigManager.LogSource.LogWarning($"[InputBlocker] Init error: {ex}");
            }
        }

        internal static void SetBlocking(bool block)
        {
            if (blocking == block) return;
            blocking = block;

            try
            {
                if (block)
                    DisableNewInputSystem();
                else
                    EnableNewInputSystem();
            }
            catch (Exception ex)
            {
                ConfigManager.LogSource.LogWarning($"[InputBlocker] Error toggling input: {ex}");
            }
        }

        // ~~~ Legacy Input patches ~~~

        static void PatchLegacyInput()
        {
            // Resolve Input type at runtime (same approach as UniverseLib.Input.LegacyInput)
            Type tInput = ReflectionUtility.GetTypeByName("UnityEngine.Input");
            if (tInput == null) return;

            TryPatch(tInput, "GetAxis", new[] { typeof(string) }, nameof(Prefix_ReturnZero));
            TryPatch(tInput, "GetAxisRaw", new[] { typeof(string) }, nameof(Prefix_ReturnZero));

            TryPatch(tInput, "GetKey", new[] { typeof(KeyCode) }, nameof(Prefix_ReturnFalse_KeyCode));
            TryPatch(tInput, "GetKeyDown", new[] { typeof(KeyCode) }, nameof(Prefix_ReturnFalse_KeyCode));
            TryPatch(tInput, "GetKeyUp", new[] { typeof(KeyCode) }, nameof(Prefix_ReturnFalse_KeyCode));

            TryPatch(tInput, "GetKey", new[] { typeof(string) }, nameof(Prefix_ReturnFalse));
            TryPatch(tInput, "GetKeyDown", new[] { typeof(string) }, nameof(Prefix_ReturnFalse));
            TryPatch(tInput, "GetKeyUp", new[] { typeof(string) }, nameof(Prefix_ReturnFalse));

            // Note: GetMouseButton is NOT patched — UniverseLib's PanelManager/PanelDragger
            // reads mouse state through InputManager which calls these same methods.
            // Blocking them breaks the ConfigManager UI itself.
        }

        static void TryPatch(Type type, string methodName, Type[] paramTypes, string prefixName)
        {
            try
            {
                MethodInfo target = type.GetMethod(methodName, paramTypes);
                if (target == null) return;

                MethodInfo prefix = typeof(InputBlocker).GetMethod(prefixName, BindingFlags.NonPublic | BindingFlags.Static);
                ConfigManager.Harmony.Patch(target, prefix: new HarmonyMethod(prefix));
            }
            catch { }
        }

        static bool Prefix_ReturnZero(ref float __result)
        {
            if (!blocking) return true;
            __result = 0f;
            return false;
        }

        static bool Prefix_ReturnFalse_KeyCode(KeyCode key, ref bool __result)
        {
            if (!blocking) return true;
            if (key == ConfigManager.Main_Menu_Toggle.Value) return true;
            __result = false;
            return false;
        }

        static bool Prefix_ReturnFalse(ref bool __result)
        {
            if (!blocking) return true;
            __result = false;
            return false;
        }

        // ~~~ New Input System ~~~

        static void TryInitNewInputSystem()
        {
            try
            {
                t_PlayerInput = ReflectionUtility.GetTypeByName("UnityEngine.InputSystem.PlayerInput");
                t_InputActionAsset = ReflectionUtility.GetTypeByName("UnityEngine.InputSystem.InputActionAsset");
            }
            catch { }
        }

        static void DisableNewInputSystem()
        {
            if (t_PlayerInput == null) return;

            try
            {
                disabledActionMaps.Clear();

#if CPP
                var players = UnityEngine.Object.FindObjectsOfType(
                    Il2CppInterop.Runtime.Il2CppType.From(t_PlayerInput));
#else
                var players = UnityEngine.Object.FindObjectsOfType(t_PlayerInput);
#endif
                if (players == null) return;

                foreach (var player in players)
                {
                    try
                    {
                        PropertyInfo actionsProperty = t_PlayerInput.GetProperty("actions");
                        if (actionsProperty == null) continue;

                        object actions = actionsProperty.GetValue(
#if CPP
                            player.TryCast(t_PlayerInput)
#else
                            player
#endif
                        );
                        if (actions == null) continue;

                        PropertyInfo actionMaps = t_InputActionAsset?.GetProperty("actionMaps");
                        if (actionMaps == null) continue;

                        var maps = actionMaps.GetValue(actions) as System.Collections.IEnumerable;
                        if (maps == null) continue;

                        foreach (object map in maps)
                        {
                            MethodInfo disable = map.GetType().GetMethod("Disable");
                            if (disable != null)
                            {
                                disable.Invoke(map, null);
                                disabledActionMaps.Add(map);
                            }
                        }
                    }
                    catch { }
                }
            }
            catch (Exception ex)
            {
                ConfigManager.LogSource.LogWarning($"[InputBlocker] Error disabling InputSystem: {ex}");
            }
        }

        static void EnableNewInputSystem()
        {
            try
            {
                foreach (object map in disabledActionMaps)
                {
                    try
                    {
                        MethodInfo enable = map.GetType().GetMethod("Enable");
                        enable?.Invoke(map, null);
                    }
                    catch { }
                }

                disabledActionMaps.Clear();
            }
            catch { }
        }
    }
}
