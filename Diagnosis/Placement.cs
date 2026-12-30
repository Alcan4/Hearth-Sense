using UnityEngine;
using static HearthSense.Diagnosis.Text;

namespace HearthSense.Diagnosis;

/// <summary>While building: why the piece in hand won't place, and the check-before-placing ghost.</summary>
internal static class Placement
{
    /// <summary>The placement ghost when it is a piece Hearth Sense knows how to check before it is placed.</summary>
    public static GameObject? CheckableGhost(Player player)
    {
        if (!HearthSense.checkGhost.Value || !player.InPlaceMode())
        {
            return null;
        }

        GameObject? ghost = player.m_placementGhost;
        if (ghost == null || !ghost.activeSelf)
        {
            return null;
        }

        if (ghost == lastGhost)
        {
            return lastCheckable ? ghost : null;
        }

        lastGhost = ghost;
        bool checkable = ghost.GetComponent<Fermenter>() != null || ghost.GetComponent<Beehive>() != null || ghost.GetComponent<Bed>() != null ||
                         ghost.GetComponent<Fireplace>() != null || ghost.GetComponent<Plant>() != null ||
                         (ghost.GetComponent<CraftingStation>() is { } station && station.m_craftRequireRoof);
        lastCheckable = checkable;
        return checkable ? ghost : null;
    }

    // The ghost object is swapped when you pick another piece, so the type check only runs then.
    private static GameObject? lastGhost;
    private static bool lastCheckable;

    public static Report DiagnoseGhost(GameObject ghost, Player player) => Checks.DiagnoseGhost(ghost, player);

    /// <summary>Puts the reason the piece won't place on top of the report, making one if needed.</summary>
    public static Report? AddStatus(Report? report, Player player)
    {
        if (!HearthSense.checkPlacement.Value || !player.InPlaceMode() || player.m_placementGhost == null ||
            player.m_placementStatus == Player.PlacementStatus.Valid)
        {
            return report;
        }

        Piece? piece = player.m_placementGhost.GetComponent<Piece>();
        (string problem, string? fix, GameObject? culprit) = Explain(player, piece);
        if (problem.Length == 0)
        {
            return report;
        }

        report ??= new Report(player.m_placementGhost);
        var finding = new Finding(problem, fix) { Placement = true };
        finding.Blame(culprit);
        report.Findings.Insert(0, finding);
        return report;
    }

    private static (string, string?, GameObject?) Explain(Player player, Piece? piece)
    {
        switch (player.m_placementStatus)
        {
            case Player.PlacementStatus.NoBuildZone:
                return (T("place_nobuild"), T("place_nobuild_fix"), null);
            case Player.PlacementStatus.PrivateZone:
                return (T("place_ward", WardOwner(player.m_placementGhost.transform.position, out GameObject? ward)), T("place_ward_fix"), ward);
            case Player.PlacementStatus.BlockedbyPlayer:
                return (T("place_player"), null, null);
            case Player.PlacementStatus.MoreSpace:
                return (piece?.GetComponent<StationExtension>() != null ? T("place_ext_space") : T("place_space"), T("place_space_fix"), null);
            case Player.PlacementStatus.NoTeleportArea:
                return (T("place_teleport_area"), null, null);
            case Player.PlacementStatus.ExtensionMissingStation:
                StationExtension? ext = piece?.GetComponent<StationExtension>();
                string station = ext != null && ext.m_craftingStation != null ? Localize(ext.m_craftingStation.m_name) : "?";
                return (T("place_ext_station", station, ext != null ? ext.m_maxStationDistance.ToString("0.#") : "?"), null, null);
            case Player.PlacementStatus.WrongBiome:
                return (T("place_biome"), null, null);
            case Player.PlacementStatus.NeedCultivated:
                return (T("place_cultivated"), T("plant_not_cultivated_fix"), null);
            case Player.PlacementStatus.NeedDirt:
                return (T("place_dirt"), T("place_dirt_fix"), null);
            case Player.PlacementStatus.NotInDungeon:
                return (T("place_dungeon"), null, null);
            case Player.PlacementStatus.DeepSnow:
                return (T("place_deep_snow"), null, null);
            case Player.PlacementStatus.NoSnow:
                return (T("place_no_snow"), null, null);
            case Player.PlacementStatus.NoRayHits:
                return (T("place_too_far"), null, null);
            case Player.PlacementStatus.Invalid:
                return ExplainInvalid(player, piece);
            default:
                return ("", null, null);
        }
    }

    /// <summary>Player.UpdatePlacementGhost sets Invalid for many reasons; work out which one applies here.</summary>
    private static (string, string?, GameObject?) ExplainInvalid(Player player, Piece? piece)
    {
        if (piece == null || !player.PieceRayTest(out Vector3 _, out Vector3 normal, out Piece? target, out Heightmap? heightmap,
                out Collider? water, piece.m_waterPiece || piece.m_noInWater))
        {
            return (T("place_too_far"), null, null);
        }

        WearNTear? targetWear = target != null ? target.GetComponent<WearNTear>() : null;
        if ((piece.m_groundOnly || piece.m_groundPiece) && heightmap == null)
        {
            return (T("place_ground_only"), null, target != null ? target.gameObject : null);
        }

        if (piece.m_notOnWood && targetWear != null &&
            (targetWear.m_materialType == WearNTear.MaterialType.Wood || targetWear.m_materialType == WearNTear.MaterialType.HardWood))
        {
            return (T("place_not_on_wood", Name(target!.gameObject)), T("place_not_on_wood_fix"), target.gameObject);
        }

        if (piece.m_notOnTiltingSurface && normal.y < 0.8f)
        {
            return (T("place_tilted"), T("place_tilted_fix"), null);
        }

        if (piece.m_inCeilingOnly && normal.y > -0.5f)
        {
            return (T("place_ceiling_only"), null, null);
        }

        if (piece.m_notOnFloor && normal.y > 0.1f)
        {
            return (T("place_not_on_floor"), null, null);
        }

        if (piece.m_waterPiece && water == null)
        {
            return (T("place_water_only"), null, null);
        }

        if (piece.m_noInWater && water != null)
        {
            return (T("place_no_water"), null, null);
        }

        if (piece.m_mustConnectTo != null)
        {
            return (T("place_must_connect", Name(piece.m_mustConnectTo.gameObject)), null, null);
        }

        if (targetWear != null && !targetWear.m_supports)
        {
            return (T("place_no_support", Name(target!.gameObject)), T("place_no_support_fix"), target.gameObject);
        }

        return (T("place_invalid"), null, null);
    }

    private static string WardOwner(Vector3 point, out GameObject? ward)
    {
        ward = null;
        foreach (PrivateArea area in PrivateArea.m_allAreas)
        {
            if (area != null && area.IsEnabled() && area.IsInside(point, 0f) && !area.HaveLocalAccess())
            {
                ward = area.gameObject;
                return area.GetCreatorName();
            }
        }

        return "?";
    }
}
