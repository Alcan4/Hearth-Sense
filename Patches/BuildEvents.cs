using HarmonyLib;
using HearthSense.SmokePath;
using HearthSense.Support;
using UnityEngine;

namespace HearthSense.Patches;

/// <summary>
/// Tells the support colours and the smoke paths when a build piece appears or disappears, so they only redo
/// work after something actually changed instead of checking on a timer.
/// </summary>
internal static class BuildEvents
{
    private static bool any;
    private static Bounds area;

    /// <summary>
    /// Only notes where something changed: a base loading or unloading sends a thousand pieces in one frame, and
    /// they are handed on together once, at the start of the next update.
    /// </summary>
    public static void Changed(Vector3 position)
    {
        if (any)
        {
            area.Encapsulate(position);
        }
        else
        {
            area = new Bounds(position, Vector3.zero);
            any = true;
        }
    }

    public static bool Listening => SupportView.Listening || SmokeView.Listening;

    public static void Flush()
    {
        if (!any)
        {
            return;
        }

        any = false;
        SupportView.PiecesChanged(area);
        SmokeView.PiecesChanged(area);
    }
}

[HarmonyPatch(typeof(WearNTear), nameof(WearNTear.Awake))]
internal static class WearNTearAwakePatch
{
    private static void Postfix(WearNTear __instance)
    {
        if (BuildEvents.Listening)
        {
            BuildEvents.Changed(__instance.transform.position);
        }
    }
}

[HarmonyPatch(typeof(WearNTear), nameof(WearNTear.OnDestroy))]
internal static class WearNTearOnDestroyPatch
{
    private static void Prefix(WearNTear __instance)
    {
        // Nobody listening (nothing inspected, no smoke paths kept): skip even reading the position.
        if (BuildEvents.Listening && (object)__instance != null)
        {
            BuildEvents.Changed(__instance.transform.position);
        }
    }
}
