using HearthSense.Diagnosis;
using HarmonyLib;
using TMPro;

namespace HearthSense.Patches;

/// <summary>Adds Hearth Sense's lines under the vanilla hover text, so it reads like part of the game.</summary>
[HarmonyPatch(typeof(Hud), nameof(Hud.UpdateCrosshair))]
internal static class HudPatch
{
    private static string lastVanilla = "";
    private static string lastExtra = "";
    private static string lastJoined = "";

    [HarmonyPriority(Priority.Low)]
    private static void Postfix(Hud __instance)
    {
        string extra = Doctor.HoverText;
        if (extra.Length == 0 || __instance.m_hoverName == null)
        {
            return;
        }

        // With the hammer out there is no vanilla hover text, so Hearth Sense's lines stand on their own.
        // The game rewrites the text every frame; reuse the joined string while neither part changes.
        TMP_Text text = __instance.m_hoverName;
        string vanilla = text.text;
        if (ReferenceEquals(vanilla, lastJoined) && ReferenceEquals(extra, lastExtra))
        {
            return; // the game left our text in place this frame
        }

        if (!ReferenceEquals(vanilla, lastVanilla) && vanilla != lastVanilla || !ReferenceEquals(extra, lastExtra))
        {
            lastVanilla = vanilla;
            lastExtra = extra;
            lastJoined = vanilla.Length > 0 ? vanilla + extra : extra.TrimStart('\n');
        }

        text.text = lastJoined;
    }
}
