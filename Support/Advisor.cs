using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace HearthSense.Support;

/// <summary>A building material the player already knows, represented by one of its poles or beams.</summary>
internal sealed class MaterialOption
{
    public Piece Piece = null!;
    public WearNTear.MaterialType Material;
    public float Max;
    public float Min;
    public float Horizontal;
    public float Vertical;
    public string Name => Localization.instance.Localize(Piece.m_name);
}

internal sealed class Suggestion
{
    public MaterialOption Option = null!;
    public bool Column;
    public float ColumnHeight;
    public float NewSupport;
}

/// <summary>Tests material swaps and ground columns with the game's support formula, using only known pieces.</summary>
internal static class Advisor
{
    private const float ColumnSegment = 2f; // Poles and pillars are 2 m tall in vanilla.
    private static readonly string[] structural = { "pole", "beam", "pillar", "column" };
    private static List<MaterialOption> cache = new();
    private static int cacheKey = int.MinValue;

    public static List<MaterialOption> KnownOptions(Player player)
    {
        // What you know only changes when you pick up a new material or learn a recipe, so rebuild only then.
        int known = player.GetInstanceID() * 31 + player.m_knownMaterial.Count * 7919 + player.m_knownRecipes.Count;
        if (known == cacheKey && cache.Count > 0)
        {
            return cache;
        }

        cacheKey = known;
        var best = new Dictionary<WearNTear.MaterialType, (MaterialOption option, int score)>();
        PieceTable? table = ObjectDB.instance?.GetItemPrefab("Hammer")?.GetComponent<ItemDrop>()?.m_itemData.m_shared.m_buildPieces;
        if (table != null)
        {
            foreach (GameObject prefab in table.m_pieces)
            {
                Piece? piece = prefab != null ? prefab.GetComponent<Piece>() : null;
                WearNTear? wnt = prefab != null ? prefab.GetComponent<WearNTear>() : null;
                if (piece == null || wnt == null || !wnt.m_supports || !player.HaveRequirements(piece, Player.RequirementMode.IsKnown))
                {
                    continue;
                }

                string name = prefab!.name.ToLowerInvariant();
                int score = structural.Any(name.Contains) ? 2 : 0;
                if (name.Contains("pole") || name.Contains("pillar") || name.Contains("column"))
                {
                    score++;
                }

                if (best.TryGetValue(wnt.m_materialType, out var current) && current.score >= score)
                {
                    continue;
                }

                wnt.GetMaterialProperties(out float max, out float min, out float horizontal, out float vertical);
                best[wnt.m_materialType] = (new MaterialOption
                {
                    Piece = piece, Material = wnt.m_materialType, Max = max, Min = min, Horizontal = horizontal, Vertical = vertical
                }, score);
            }
        }

        cache = best.Values.Select(v => v.option).ToList();
        return cache;
    }

    /// <summary>The best known fix for the hovered piece, or null when nothing the player can build helps.</summary>
    public static Suggestion? Suggest(List<SupportNode> chain, SupportNode? weak, Player player, float minGain)
    {
        if (chain.Count == 0 || chain[0].Kind is SupportKind.Ground or SupportKind.Static)
        {
            return null;
        }

        List<MaterialOption> options = KnownOptions(player);
        float current = chain[0].Support;
        Suggestion? best = null;

        if (weak != null && weak.Source != null)
        {
            int index = chain.IndexOf(weak);
            foreach (MaterialOption option in options)
            {
                if (option.Material == weak.Piece.m_materialType)
                {
                    continue;
                }

                float loss = SwappedLoss(weak, option);
                float value = Mathf.Min(option.Max, weak.SourceSupport - loss * weak.Distance * weak.SourceSupport);
                if (value < option.Min)
                {
                    continue;
                }

                float result = Propagate(chain, index, value);
                if (result > current + minGain && (best == null || result > best.NewSupport))
                {
                    best = new Suggestion { Option = option, NewSupport = result };
                }
            }
        }

        // A column straight down to the ground under the hovered piece.
        SupportNode top = chain[0];
        Vector3 com = top.Piece.GetCOM();
        int terrain = LayerMask.GetMask("terrain");
        if (Physics.Raycast(com, Vector3.down, out RaycastHit ground, 40f, terrain) &&
            !Physics.Raycast(com + Vector3.down * 0.6f, Vector3.down, ground.distance - 0.7f, WearNTear.s_rayMask & ~terrain))
        {
            float height = ground.distance;
            foreach (MaterialOption option in options)
            {
                float value = ColumnTop(option, height);
                if (value < option.Min)
                {
                    continue;
                }

                float result = Mathf.Min(top.Max, value - top.VerticalLoss * 1.1f * value);
                if (result > current + minGain && (best == null || result > best.NewSupport))
                {
                    best = new Suggestion { Option = option, Column = true, ColumnHeight = height, NewSupport = result };
                }
            }
        }

        return best;
    }

    private static float SwappedLoss(SupportNode node, MaterialOption option)
    {
        switch (node.Kind)
        {
            case SupportKind.Side:
                return option.Horizontal;
            case SupportKind.Angled:
                float span = node.VerticalLoss - node.HorizontalLoss;
                float t = Mathf.Abs(span) < 0.0001f ? 1f : Mathf.Clamp01((node.LossPerMetre - node.HorizontalLoss) / span);
                return Mathf.Lerp(option.Horizontal, option.Vertical, t);
            default:
                return option.Vertical;
        }
    }

    /// <summary>Carries a new value at chain[index] up to the hovered piece, step by step.</summary>
    private static float Propagate(List<SupportNode> chain, int index, float value)
    {
        for (int i = index - 1; i >= 0; i--)
        {
            SupportNode node = chain[i];
            value = Mathf.Min(node.Max, value - node.LossPerMetre * node.Distance * value);
        }

        return value;
    }

    private static float ColumnTop(MaterialOption option, float height)
    {
        int segments = Mathf.Max(1, Mathf.CeilToInt(height / ColumnSegment));
        float value = option.Max;
        for (int i = 1; i < segments; i++)
        {
            value = Mathf.Min(option.Max, value - option.Vertical * (ColumnSegment + 0.1f) * value);
        }

        return value;
    }
}
