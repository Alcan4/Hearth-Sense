using System.Collections.Generic;
using HearthSense.Diagnosis;
using UnityEngine;
using static HearthSense.Diagnosis.Text;

namespace HearthSense.Support;

/// <summary>The hover text for a build piece: its support, the weak link below it, room left and a fix.</summary>
internal static class SupportReport
{
    public static Report? Build(WearNTear piece, Player player)
    {
        if (piece.m_nview == null || !piece.m_nview.IsValid() || !piece.m_supports)
        {
            return null;
        }

        var report = new Report(piece.gameObject);
        List<SupportNode> chain = SupportAnalyzer.Chain(piece);
        SupportNode top = chain[0];
        report.Chain = chain;

        int support = Mathf.RoundToInt(top.Support);
        int max = Mathf.RoundToInt(top.Max);
        int min = Mathf.RoundToInt(top.Min);

        if (top.Kind is SupportKind.Ground or SupportKind.Static)
        {
            report.Info.Add(T(top.Kind == SupportKind.Ground ? "support_ground" : "support_static", support, max));
        }
        else
        {
            report.Info.Add(T("support_line", support, max, min));
        }

        if (top.Failing)
        {
            report.Add(T("support_failing"), T("support_failing_fix"));
        }

        // Wood on top of stone or iron still tops out at its own maximum.
        if (top.Kind is not (SupportKind.Ground or SupportKind.Static) && top.SourceSupport > top.Max + 0.5f && top.Support >= top.Max - 0.5f)
        {
            report.Info.Add(T("support_capped", Name(piece.gameObject), max));
        }

        SupportNode? weak = SupportAnalyzer.WeakLink(chain);
        report.WeakLink = weak;
        if (weak != null && weak.Lost >= 1f)
        {
            report.Info.Add(T("support_weak", Name(weak.Piece.gameObject), Mathf.RoundToInt(weak.Lost), weak.Distance.ToString("0.#"),
                T("dir_" + weak.Kind.ToString().ToLowerInvariant())));
        }

        if (HearthSense.showHeadroom.Value && top.Kind != SupportKind.Unsupported)
        {
            Bounds bounds = PieceBounds(piece);
            int up = SupportAnalyzer.Headroom(top, Mathf.Max(0.5f, bounds.size.y), top.VerticalLoss);
            int side = SupportAnalyzer.Headroom(top, Mathf.Max(0.5f, Mathf.Max(bounds.size.x, bounds.size.z)), top.HorizontalLoss);
            report.Info.Add(T("support_headroom", up, side));
        }

        if (HearthSense.showSupportSuggestions.Value)
        {
            Suggestion? suggestion = Advisor.Suggest(chain, weak, player, HearthSense.suggestionMinGain.Value);
            if (suggestion != null)
            {
                string line = suggestion.Column
                    ? T("suggest_column", suggestion.Option.Name, Mathf.RoundToInt(suggestion.ColumnHeight), support, Mathf.RoundToInt(suggestion.NewSupport))
                    : T("suggest_swap", suggestion.Option.Name, Name(weak!.Piece.gameObject), support, Mathf.RoundToInt(suggestion.NewSupport));
                report.Info.Add(line);
            }
        }

        return report;
    }

    private static Bounds PieceBounds(WearNTear piece)
    {
        Bounds bounds = new(piece.transform.position, Vector3.zero);
        bool first = true;
        foreach (Collider collider in piece.GetComponentsInChildren<Collider>())
        {
            if (collider.isTrigger)
            {
                continue;
            }

            if (first)
            {
                bounds = collider.bounds;
                first = false;
            }
            else
            {
                bounds.Encapsulate(collider.bounds);
            }
        }

        return bounds;
    }
}
