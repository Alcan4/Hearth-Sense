using System.Collections.Generic;
using HearthSense.Diagnosis;
using UnityEngine;

namespace HearthSense.Visuals;

/// <summary>Glows the pieces at fault and draws the game's cover rays for the hovered object.</summary>
internal static class Highlighter
{
    private static readonly HashSet<GameObject> glowing = new();

    /// <summary>Pieces currently glowing because of Hearth Sense.</summary>
    public static ICollection<GameObject> Owned => glowing;

    private static readonly LinePool rays = new("HearthSense_CoverRays", capVertices: 0);
    private static readonly LinePool arrows = new("HearthSense_ProblemArrows");

    private static float alpha = 1f;
    private static readonly Dictionary<GameObject, Color> wantedBuffer = new();

    public static void Show(Report? report, float fade)
    {
        alpha = Mathf.Clamp01(fade);
        if (alpha <= 0.001f)
        {
            report = null;
        }

        Glow(report);
        DrawRays(report);
        DrawArrows(report);
    }

    private static void DrawArrows(Report? report)
    {
        arrows.Begin();
        arrows.Alpha = alpha;
        if (report != null && HearthSense.highlightCulprits.Value)
        {
            Color color = HearthSense.smokeTrappedColor.Value;
            foreach (Finding finding in report.Findings)
            {
                if (finding.Arrow is not { } arrow)
                {
                    continue;
                }

                Vector3 direction = (arrow.to - arrow.from).normalized;
                Vector3 tip = arrow.to - direction * 0.05f;
                LineRenderer? shaft = arrows.Get(2, 0.06f, color, color);
                shaft?.SetPosition(0, arrow.from);
                shaft?.SetPosition(1, tip);
                Vector3 side = Vector3.Cross(direction, Vector3.forward).sqrMagnitude > 0.01f
                    ? Vector3.Cross(direction, Vector3.forward).normalized
                    : Vector3.right;
                foreach (Vector3 wing in new[] { side, Vector3.Cross(direction, side).normalized })
                {
                    LineRenderer? head = arrows.Get(3, 0.05f, color, color);
                    head?.SetPosition(0, tip - direction * 0.35f + wing * 0.22f);
                    head?.SetPosition(1, tip);
                    head?.SetPosition(2, tip - direction * 0.35f - wing * 0.22f);
                }
            }
        }

        arrows.End();
    }

    private static void Glow(Report? report)
    {
        Dictionary<GameObject, Color> wanted = wantedBuffer;
        wanted.Clear();
        if (report != null)
        {
            if (report.Chain != null && HearthSense.highlightChain.Value)
            {
                bool vanillaColoursHovered = Player.m_localPlayer != null && Player.m_localPlayer.InPlaceMode();
                Color chain = HearthSense.chainColor.Value * 0.35f;
                for (int i = vanillaColoursHovered ? 1 : 0; i < report.Chain.Count; i++)
                {
                    if (report.Chain[i].Piece != null)
                    {
                        wanted[report.Chain[i].Piece.gameObject] = chain;
                    }
                }

                if (report.WeakLink?.Piece != null && !(vanillaColoursHovered && report.WeakLink == report.Chain[0]))
                {
                    wanted[report.WeakLink.Piece.gameObject] = HearthSense.highlightColor.Value * 0.45f;
                }
            }

            if (HearthSense.highlightCulprits.Value)
            {
                Color culpritGlow = HearthSense.highlightColor.Value * 0.45f;
                foreach (Finding finding in report.Findings)
                {
                    foreach (GameObject culprit in finding.Culprits)
                    {
                        if (culprit != null)
                        {
                            wanted[culprit] = culpritGlow;
                        }
                    }
                }
            }
        }

        MaterialMan? materials = MaterialMan.instance;
        if (materials == null)
        {
            glowing.Clear();
            return;
        }

        foreach (GameObject old in glowing)
        {
            if (old != null && !wanted.ContainsKey(old))
            {
                materials.ResetValue(old, ShaderProps._EmissionColor);
                materials.ResetValue(old, ShaderProps._Color);
            }
        }

        glowing.Clear();
        foreach (KeyValuePair<GameObject, Color> pair in wanted)
        {
            materials.SetValue(pair.Key, ShaderProps._EmissionColor, pair.Value * alpha);
            // Tint the piece too, like the hammer's own highlight: emission alone barely shows on thatch in daylight.
            float peak = Mathf.Max(pair.Value.r, Mathf.Max(pair.Value.g, pair.Value.b));
            Color hue = peak > 0f ? pair.Value / peak : Color.white;
            hue.a = 1f;
            materials.SetValue(pair.Key, ShaderProps._Color, Color.Lerp(Color.white, hue, 0.75f * alpha));
            glowing.Add(pair.Key);
        }
    }

    private static void DrawRays(Report? report)
    {
        CoverResult? cover = null;
        if (report != null && HearthSense.showCoverRays.Value)
        {
            foreach (Finding finding in report.Findings)
            {
                if (finding.Cover != null)
                {
                    cover = finding.Cover;
                    break;
                }
            }

            if (cover == null && !HearthSense.coverRaysOnlyWhenProblem.Value)
            {
                cover = report.Cover;
            }
        }

        rays.Begin();
        rays.Alpha = alpha;
        if (cover != null)
        {
            foreach (CoverRay ray in cover.Rays)
            {
                Vector3 end = ray.Hit ? ray.End : ray.Origin + ray.Direction * HearthSense.gapRayLength.Value;
                Color color = ray.Hit ? HearthSense.coveredRayColor.Value : HearthSense.gapRayColor.Value;
                Color tail = ray.Hit ? color : new Color(color.r, color.g, color.b, color.a * 0.2f);
                LineRenderer? line = rays.Get(2, ray.Hit ? 0.02f : 0.04f, color, tail);
                line?.SetPosition(0, cover.Point);
                line?.SetPosition(1, end);
            }
        }

        rays.End();
    }
}
