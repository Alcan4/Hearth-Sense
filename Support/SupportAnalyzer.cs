using System.Collections.Generic;
using UnityEngine;

namespace HearthSense.Support;

internal enum SupportKind
{
    Ground,
    Static,
    Below,
    Angled,
    Side,
    BothSides,
    Unsupported
}

/// <summary>How one piece gets its support, worked out the same way as WearNTear.UpdateSupport.</summary>
internal sealed class SupportNode
{
    public WearNTear Piece = null!;
    public float Support;
    public float Max;
    public float Min;
    public float HorizontalLoss;
    public float VerticalLoss;
    public SupportKind Kind;

    /// <summary>The neighbour giving the best value, and its support.</summary>
    public WearNTear? Source;
    public float SourceSupport;

    /// <summary>Distance the game used, and the loss per metre it applied.</summary>
    public float Distance;
    public float LossPerMetre;

    /// <summary>Value before the material cap (Max) was applied.</summary>
    public float Uncapped;

    /// <summary>Support lost to distance on this step (not the material cap).</summary>
    public float Lost => Kind is SupportKind.Ground or SupportKind.Static ? 0f : Mathf.Max(0f, SourceSupport - Uncapped);

    public bool Failing => Support < Min;
}

internal static class SupportAnalyzer
{
    private static readonly Collider[] overlap = new Collider[128];
    private const int MaxChain = 64;

    /// <summary>
    /// Re-runs the neighbour search from WearNTear.UpdateSupport without changing anything, keeping which
    /// neighbour won and why. The piece's real support always comes from GetSupport, so what we show matches
    /// the game's colour even if our replay picks a slightly different winner.
    /// </summary>
    public static SupportNode Analyze(WearNTear piece)
    {
        piece.GetMaterialProperties(out float max, out float min, out float horizontal, out float vertical);
        var node = new SupportNode
        {
            Piece = piece, Support = piece.GetSupport(), Max = max, Min = min, HorizontalLoss = horizontal, VerticalLoss = vertical,
            Kind = SupportKind.Unsupported
        };

        if (piece.m_colliders == null || piece.m_bounds == null)
        {
            piece.SetupColliders();
        }

        if (WearNTear.s_rayMask == 0 || piece.m_bounds == null)
        {
            return node;
        }

        int terrainLayer = LayerMask.NameToLayer("terrain");
        Vector3 com = piece.GetCOM();
        float best = 0f;
        var points = new List<(Vector3 point, float value, WearNTear source)>();

        foreach (WearNTear.BoundData bound in piece.m_bounds)
        {
            int count = Physics.OverlapBoxNonAlloc(bound.m_pos, bound.m_size, overlap, bound.m_rot, WearNTear.s_rayMask);
            for (int i = 0; i < count; i++)
            {
                Collider collider = overlap[i];
                if (collider.attachedRigidbody != null || collider.isTrigger || System.Array.IndexOf(piece.m_colliders, collider) >= 0)
                {
                    continue;
                }

                if (collider.gameObject.layer == terrainLayer)
                {
                    node.Kind = SupportKind.Ground;
                    node.Uncapped = max;
                    return node;
                }

                WearNTear? other = collider.GetComponentInParent<WearNTear>();
                if (other == null)
                {
                    // Rocks, location walls and other static objects give full support.
                    node.Kind = SupportKind.Static;
                    node.Uncapped = max;
                    return node;
                }

                if (!other.m_supports || other == piece)
                {
                    continue;
                }

                float distance = Vector3.Distance(com, other.GetCOM()) + 0.1f;
                float toPosition = Vector3.Distance(com, other.transform.position) + 0.1f;
                if (toPosition < distance && !piece.m_forceCorrectCOMCalculation)
                {
                    distance = toPosition;
                }

                float support = other.GetSupport();
                Consider(node, ref best, support - horizontal * distance * support, SupportKind.Side, other, support, distance, horizontal);

                Vector3 point = WearNTear.FindSupportPoint(com, other, collider);
                if (point.y < com.y + 0.05f)
                {
                    Vector3 direction = (point - com).normalized;
                    if (direction.y < 0f)
                    {
                        float t = Mathf.Acos(1f - Mathf.Abs(direction.y)) / (Mathf.PI / 2f);
                        float loss = Mathf.Lerp(horizontal, vertical, t);
                        Consider(node, ref best, support - loss * distance * support, t > 0.9f ? SupportKind.Below : SupportKind.Angled,
                            other, support, distance, loss);
                    }

                    points.Add((point, support - vertical * distance * support, other));
                }
            }
        }

        // Held from two sides at least 100 degrees apart: the game averages them.
        for (int a = 0; a < points.Count - 1; a++)
        {
            Vector3 first = points[a].point - com;
            first.y = 0f;
            for (int b = a + 1; b < points.Count; b++)
            {
                float average = (points[a].value + points[b].value) * 0.5f;
                if (average <= best)
                {
                    continue;
                }

                Vector3 second = points[b].point - com;
                second.y = 0f;
                if (Vector3.Angle(first, second) >= 100f)
                {
                    best = average;
                    WearNTear stronger = points[a].value >= points[b].value ? points[a].source : points[b].source;
                    node.Kind = SupportKind.BothSides;
                    node.Source = stronger;
                    node.SourceSupport = stronger.GetSupport();
                    node.Distance = Vector3.Distance(com, stronger.GetCOM()) + 0.1f;
                    node.LossPerMetre = vertical;
                    node.Uncapped = average;
                }
            }
        }

        return node;
    }

    private static void Consider(SupportNode node, ref float best, float value, SupportKind kind, WearNTear source, float sourceSupport,
        float distance, float loss)
    {
        if (value <= best)
        {
            return;
        }

        best = value;
        node.Kind = kind;
        node.Source = source;
        node.SourceSupport = sourceSupport;
        node.Distance = distance;
        node.LossPerMetre = loss;
        node.Uncapped = value;
    }

    /// <summary>The path from the hovered piece down to whatever stands on the ground, hovered piece first.</summary>
    public static List<SupportNode> Chain(WearNTear start)
    {
        var chain = new List<SupportNode>();
        var seen = new HashSet<WearNTear>();
        WearNTear? current = start;
        while (current != null && chain.Count < MaxChain && seen.Add(current))
        {
            SupportNode node = Analyze(current);
            chain.Add(node);
            current = node.Source;
        }

        return chain;
    }

    /// <summary>The step that lost the most support to distance.</summary>
    public static SupportNode? WeakLink(List<SupportNode> chain)
    {
        SupportNode? weakest = null;
        foreach (SupportNode node in chain)
        {
            if (node.Lost > 0.5f && (weakest == null || node.Lost > weakest.Lost))
            {
                weakest = node;
            }
        }

        return weakest;
    }

    /// <summary>How many more pieces of the same size and material fit before support drops below the minimum.</summary>
    public static int Headroom(SupportNode node, float step, float lossPerMetre)
    {
        float support = node.Support;
        int count = 0;
        while (count < 99)
        {
            support = Mathf.Min(node.Max, support - lossPerMetre * (step + 0.1f) * support);
            if (support < node.Min)
            {
                break;
            }

            count++;
        }

        return count;
    }
}
