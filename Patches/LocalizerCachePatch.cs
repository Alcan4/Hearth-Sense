using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using LocalizationManager;

namespace HearthSense.Patches;

/// <summary>
/// LocalizationManager reads and parses the translation files again every time the game reloads its language,
/// which other mods trigger many times while loading. Each language is parsed once here and then reused, so a
/// reload only puts the cached words back.
/// </summary>
[HarmonyPatch]
internal static class LocalizerCachePatch
{
    private static readonly Dictionary<string, Dictionary<string, string>> parsed = new();
    private static FieldInfo? loadedTexts;

    private static MethodBase TargetMethod() => AccessTools.DeclaredMethod(typeof(Localizer), "LoadLocalization");

    // The patched method's own first parameter is called __instance, which Harmony reserves, so arguments go by position.
    private static bool Prefix(Localization __0, string __1)
    {
        if (__0 == null || __1 == null || !parsed.TryGetValue(__1, out Dictionary<string, string> words))
        {
            return true;
        }

        foreach (KeyValuePair<string, string> word in words)
        {
            __0.AddWord(word.Key, word.Value);
        }

        return false;
    }

    private static void Postfix(string __1)
    {
        if (__1 == null || parsed.ContainsKey(__1))
        {
            return;
        }

        loadedTexts ??= AccessTools.Field(typeof(Localizer), "loadedTexts");
        if (loadedTexts?.GetValue(null) is Dictionary<string, Dictionary<string, string>> texts && texts.TryGetValue(__1, out var words))
        {
            parsed[__1] = new Dictionary<string, string>(words);
        }
    }
}
