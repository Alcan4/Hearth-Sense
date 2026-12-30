using System;
using System.Reflection;
using BepInEx.Bootstrap;
using BepInEx.Configuration;

namespace HearthSense;

/// <summary>
/// The inspect key, registered with Keymaster when it is installed so it can be rebound and conflict-checked there.
/// Keymaster is a soft dependency reached through reflection, so Hearth Sense runs unchanged without it and falls
/// back to its own config entry.
/// </summary>
internal static class Hotkeys
{
    internal const string KeymasterGuid = "xyz.alcan.keymaster";
    private const string InspectAction = "Inspect";

    private static Func<string, string, bool>? isPressed;
    private static Func<string, string, KeyboardShortcut>? getKey;
    private static Func<string, string, bool>? isHeld;

    public static bool UsingKeymaster => isPressed != null;

    public static void Register(string guid)
    {
        if (!Chainloader.PluginInfos.TryGetValue(KeymasterGuid, out var info) || info.Instance == null)
        {
            return;
        }

        try
        {
            Type? api = info.Instance.GetType().Assembly.GetType("Keymaster.KeymasterApi");
            MethodInfo? register = api?.GetMethod("Register", new[] { typeof(string), typeof(string), typeof(KeyboardShortcut), typeof(string), typeof(string) });
            MethodInfo? pressed = api?.GetMethod("IsPressed", new[] { typeof(string), typeof(string) });
            MethodInfo? key = api?.GetMethod("GetKey", new[] { typeof(string), typeof(string) });
            MethodInfo? held = api?.GetMethod("IsHeld", new[] { typeof(string), typeof(string) });
            if (register == null || pressed == null || key == null)
            {
                HearthSense.logger.LogWarning("Keymaster is installed but its API was not found; using Hearth Sense's own hotkey setting.");
                return;
            }

            object? ok = register.Invoke(null, new object[]
            {
                guid, InspectAction, (KeyboardShortcut)HearthSense.inspectHotkey.DefaultValue, "in-game",
                "Shows the cause of what you're looking at (glow, cover rays, smoke paths, support colours), then fades. With nothing in view it checks the area around you."
            });
            if (ok is true)
            {
                isPressed = Bind<Func<string, string, bool>>(pressed);
                getKey = Bind<Func<string, string, KeyboardShortcut>>(key);
                isHeld = held != null ? Bind<Func<string, string, bool>>(held) : null;
                guidCache = guid;
                HearthSense.logger.LogInfo("Inspect key registered with Keymaster; rebind it there.");
            }
        }
        catch (Exception e)
        {
            HearthSense.logger.LogWarning($"Could not register with Keymaster, using Hearth Sense's own hotkey setting: {e.Message}");
            isPressed = null;
            getKey = null;
        }
    }

    private static T Bind<T>(MethodInfo method) where T : Delegate => (T)Delegate.CreateDelegate(typeof(T), method);

    private static string guidCache = "";

    // Nothing was pressed this frame: skip the shortcut checks, which allocate a little each call.
    public static bool InspectPressed() => UnityEngine.Input.anyKeyDown && (isPressed != null ? isPressed(guidCache, InspectAction) : HearthSense.inspectHotkey.Value.IsDown());

    /// <summary>Whether the inspect key is still down, for telling a hold from a press.</summary>
    public static bool InspectHeld() => UnityEngine.Input.anyKey && (isHeld != null ? isHeld(guidCache, InspectAction) : InspectKey.IsPressed());

    public static KeyboardShortcut InspectKey => getKey != null ? getKey(guidCache, InspectAction) : HearthSense.inspectHotkey.Value;
}
