using HearthSense.Diagnosis;
using HarmonyLib;

namespace HearthSense.Patches;

/// <summary>When a fermenter refuses what you hand it, says why: still busy, waiting to be tapped, or the wrong item.</summary>
[HarmonyPatch(typeof(Fermenter), nameof(Fermenter.UseItem))]
internal static class FermenterPatch
{
    private static void Postfix(Fermenter __instance, Humanoid user, ItemDrop.ItemData item, bool __result)
    {
        if (__result || !HearthSense.modEnabled.Value || !HearthSense.checkFermenters.Value || user != Player.m_localPlayer ||
            item == null || !__instance.m_nview.IsValid() || !PrivateArea.CheckAccess(__instance.transform.position, 0f, false))
        {
            return;
        }

        string? why = __instance.GetStatus() switch
        {
            Fermenter.Status.Fermenting => Text.T("ferm_refuse_busy", Checks.Minutes(__instance.m_fermentationDuration - __instance.GetFermentationTime())),
            Fermenter.Status.Ready => Text.T("ferm_ready"),
            _ when !__instance.IsItemAllowed(item) => Text.T("ferm_refuse_item", Text.Localize(item.m_shared.m_name)),
            _ => null
        };

        if (why != null)
        {
            Player.m_localPlayer.Message(MessageHud.MessageType.Center, why);
        }
    }
}
