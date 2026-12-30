using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;

namespace HearthSense.Diagnosis;

internal static class Text
{
    /// <summary>Looks up a $hs_ key from translations/*.yml and fills in {0}, {1} ...</summary>
    public static string T(string key, params object[] args)
    {
        string text = Localization.instance != null ? Localization.instance.Localize("$hs_" + key) : key;
        if (args.Length == 0)
        {
            return text;
        }

        try
        {
            return string.Format(text, args);
        }
        catch (FormatException)
        {
            return text;
        }
    }

    public static string Localize(string token) => Localization.instance != null ? Localization.instance.Localize(token) : token;

    public static string Item(ItemDrop? item) => item == null ? "?" : Localize(item.m_itemData.m_shared.m_name);

    public static string Biomes(Heightmap.Biome mask)
    {
        var names = new List<string>();
        foreach (Heightmap.Biome biome in Enum.GetValues(typeof(Heightmap.Biome)))
        {
            if (biome != Heightmap.Biome.None && biome != Heightmap.Biome.All && (mask & biome) == biome && IsSingleFlag(biome))
            {
                names.Add(Localize(BiomeSector.GetBiomeName(biome)));
            }
        }

        return string.Join(", ", names.Distinct());
    }

    private static bool IsSingleFlag(Heightmap.Biome biome)
    {
        int value = (int)biome;
        return value != 0 && (value & (value - 1)) == 0;
    }

    public static string Name(GameObject? obj)
    {
        if (obj == null)
        {
            return "?";
        }

        Piece? piece = obj.GetComponent<Piece>();
        if (piece != null)
        {
            return Localize(piece.m_name);
        }

        Hoverable? hoverable = obj.GetComponentInParent<Hoverable>();
        if (hoverable != null)
        {
            string name = hoverable.GetHoverName();
            if (!string.IsNullOrEmpty(name))
            {
                return name;
            }
        }

        return Utils.GetPrefabName(obj).Replace('_', ' ');
    }

    /// <summary>Builds the lines added under the vanilla hover text.</summary>
    public static string Render(Report report, bool placementOnly = false)
    {
        var builder = new StringBuilder();
        if (placementOnly)
        {
            AppendFindings(builder, report, true);
            return builder.ToString();
        }

        string infoHex = ColorUtility.ToHtmlStringRGB(HearthSense.infoColor.Value);
        foreach (string info in report.Info)
        {
            builder.Append("\n<color=#").Append(infoHex).Append('>').Append(info).Append("</color>");
        }

        if (report.Findings.Count == 0)
        {
            if (HearthSense.showAllGood.Value)
            {
                builder.Append("\n<color=#").Append(ColorUtility.ToHtmlStringRGB(HearthSense.goodColor.Value)).Append('>')
                    .Append(T("all_good")).Append("</color>");
            }

            return builder.ToString();
        }

        AppendFindings(builder, report, false);
        return builder.ToString();
    }

    private static void AppendFindings(StringBuilder builder, Report report, bool placementOnly)
    {
        string problemHex = ColorUtility.ToHtmlStringRGB(HearthSense.problemColor.Value);
        string fixHex = ColorUtility.ToHtmlStringRGB(HearthSense.fixColor.Value);
        foreach (Finding finding in report.Findings)
        {
            if (placementOnly && !finding.Placement)
            {
                continue;
            }

            builder.Append("\n<color=#").Append(problemHex).Append('>').Append(finding.Problem).Append("</color>");
            if (HearthSense.showFixes.Value && !string.IsNullOrEmpty(finding.Fix))
            {
                builder.Append("\n<size=85%><color=#").Append(fixHex).Append(">  ").Append(finding.Fix).Append("</color></size>");
            }
        }
    }
}
