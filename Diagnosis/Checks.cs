using System.Collections.Generic;
using System.Linq;
using HearthSense.SmokePath;
using BepInEx.Configuration;
using UnityEngine;
using static HearthSense.Diagnosis.Text;

namespace HearthSense.Diagnosis;

/// <summary>
/// One check per kind of piece. Each mirrors the exact test the game runs (thresholds, check points and layer
/// masks), so Hearth Sense never disagrees with what the piece itself does.
/// </summary>
internal static partial class Checks
{
    private const float StationMinCover = 0.7f; // CraftingStation.CheckUsable and Fermenter.UpdateCover
    private const float FireWindCover = 0.7f; // Fireplace.CheckWet
    private const float BedMinCover = 0.8f; // Bed.CheckExposure
    private const float SmokeBuildUpRadius = 6f;

    private static readonly Collider[] overlap = new Collider[64];
    private static int solidMask;
    private static int plantRoofMask;
    private static int plantSpaceMask;

    public static Report? Diagnose(GameObject hover, Player player)
    {
        if (HearthSense.checkSmelters.Value && hover.GetComponentInParent<Smelter>() is { } smelter)
        {
            return Run(smelter.gameObject, r => SmelterCheck(smelter, r));
        }

        if (HearthSense.checkFires.Value && hover.GetComponentInParent<Fireplace>() is { } fire)
        {
            return Run(fire.gameObject, r => FireCheck(fire, r));
        }

        if (HearthSense.checkFermenters.Value && hover.GetComponentInParent<Fermenter>() is { } fermenter)
        {
            return Run(fermenter.gameObject, r => FermenterCheck(fermenter, r));
        }

        if (HearthSense.checkBeehives.Value && hover.GetComponentInParent<Beehive>() is { } hive)
        {
            return Run(hive.gameObject, r => BeehiveCheck(hive, r));
        }

        if (HearthSense.checkBeds.Value && hover.GetComponentInParent<Bed>() is { } bed &&
            !(HearthSense.leaveBedsToComfortTweaks.Value && HearthSense.IsComfortTweaksLoaded()))
        {
            return Run(bed.gameObject, r => BedCheck(bed, player, r, false));
        }

        if (HearthSense.checkCraftingStations.Value && hover.GetComponentInParent<CraftingStation>() is { } station)
        {
            return Run(station.gameObject, r => StationCheck(station, r, false));
        }

        if (HearthSense.checkCrops.Value && hover.GetComponentInParent<Plant>() is { } plant)
        {
            return Run(plant.gameObject, r => PlantCheck(plant, r));
        }

        return DiagnoseMore(hover, player);
    }

    private static Report? Run(GameObject target, System.Action<Report> check)
    {
        ZNetView? view = target.GetComponentInParent<ZNetView>();
        if (view == null || !view.IsValid())
        {
            return null;
        }

        var report = new Report(target);
        check(report);
        return report;
    }

    #region Fires

    private static void FireCheck(Fireplace fire, Report r)
    {
        ZDO zdo = fire.m_nview.GetZDO();
        Vector3 pos = fire.transform.position;

        if (fire.m_canTurnOff && zdo.GetInt(ZDOVars.s_state, 1) != 1)
        {
            r.Add(T("fire_off"), T("fire_off_fix"));
        }

        if (!fire.m_infiniteFuel && fire.m_secPerFuel > 0f && zdo.GetFloat(ZDOVars.s_fuel) <= 0f)
        {
            r.Add(T("fire_no_fuel"), T("fire_no_fuel_fix", Item(fire.m_fuelItem)));
        }

        if (fire.m_checkWaterLevel)
        {
            WaterVolume? water = null;
            Vector3 flame = fire.m_enabledObject != null ? fire.m_enabledObject.transform.position : pos;
            if (Floating.IsUnderWater(flame, ref water))
            {
                r.Add(T("fire_underwater"), T("fire_underwater_fix"));
            }
        }

        // Fireplace.CheckUnderTerrain: buried, a solid piece right above the flame, or smoke with nowhere to go.
        if (!fire.m_disableCoverCheck)
        {
            if (Heightmap.GetHeight(pos, out float height) && height > pos.y + fire.m_checkTerrainOffset)
            {
                r.Add(T("fire_buried"), T("fire_buried_fix"));
            }
            else if (Physics.Raycast(pos + Vector3.up * fire.m_coverCheckOffset, Vector3.up, out RaycastHit hit, 0.5f, SolidMask()))
            {
                GameObject? culprit = Culprit.Of(hit.collider);
                r.Add(T("fire_piece_above", Name(culprit)), T("fire_piece_above_fix")).Blame(culprit);
            }
            else if (fire.m_smokeSpawner != null)
            {
                SmokeCheck(fire.m_smokeSpawner, fire.gameObject, fire.m_blocked, r);
            }
        }

        FireCoverCheck(fire, r);
    }

    private static void FireCoverCheck(Fireplace fire, Report r)
    {
        Vector3 pos = fire.transform.position;
        // Fireplace.CheckWet only runs for fires with a low and a high flame.
        if (fire.m_enabledObjectLow != null && fire.m_enabledObjectHigh != null)
        {
            CoverResult cover = CoverProbe.Measure(pos + Vector3.up * fire.m_coverCheckOffset);
            r.Cover = cover;
            string effect = fire.m_canTurnOff ? T("fire_effect_out") : T("fire_effect_low");
            if (!cover.UnderRoof)
            {
                r.Add(T("fire_no_roof", effect), T("fire_no_roof_fix")).Cover = cover;
            }

            if (cover.Percentage < FireWindCover)
            {
                r.Add(T("fire_exposed", cover.Percent, Pct(FireWindCover), effect), T("gaps_fix")).Cover = cover;
            }
        }
    }

    /// <summary>"(F8 shows the smoke path)" with the real key, only when inspecting shows smoke paths.</summary>
    internal static string? SmokePathHint()
    {
        KeyboardShortcut key = Hotkeys.InspectKey;
        return key.MainKey == KeyCode.None || !HearthSense.smokeView.Value ? null : T("smoke_path_hint", key.ToString());
    }

    private static int SolidMask()
    {
        if (solidMask == 0)
        {
            solidMask = Fireplace.m_solidRayMask != 0
                ? Fireplace.m_solidRayMask
                : LayerMask.GetMask("Default", "static_solid", "Default_small", "piece", "terrain");
        }

        return solidMask;
    }

    /// <summary>
    /// SmokeSpawner.IsBlocked: no puff could spawn for 4 s because something sits in the 0.5 m test sphere at the
    /// spawner. That is either a piece or smoke that has pooled back down onto the fire.
    /// </summary>
    private static void SmokeCheck(SmokeSpawner spawner, GameObject owner, bool gameBlocked, Report r)
    {
        Vector3 vent = spawner.transform.position;
        bool blocked = gameBlocked;
        var pieces = new List<GameObject>();
        int count = Physics.OverlapSphereNonAlloc(vent, spawner.m_testRadius, overlap, spawner.m_testMask.value);
        for (int i = 0; i < count; i++)
        {
            if (overlap[i].GetComponentInParent<Smoke>() != null)
            {
                continue;
            }

            GameObject? culprit = Culprit.Of(overlap[i]);
            if (culprit != null && culprit != owner && !pieces.Contains(culprit))
            {
                pieces.Add(culprit);
            }
        }

        int nearby = Smoke.s_smoke.Count(s => s != null && (s.transform.position - vent).sqrMagnitude < SmokeBuildUpRadius * SmokeBuildUpRadius);

        if (pieces.Count > 0)
        {
            r.Add(T("smoke_vent_blocked", Name(pieces[0])), T("smoke_vent_blocked_fix")).Blame(pieces);
        }
        else if (blocked)
        {
            Finding choking = r.Add(T("smoke_choking", nearby), SmokePathHint());
            // Point at whatever sits above the fire holding the smoke down onto it.
            if (Physics.SphereCast(vent, 0.2f, Vector3.up, out RaycastHit lid, 20f, SolidMask(), QueryTriggerInteraction.Ignore))
            {
                GameObject? culprit = Culprit.Of(lid.collider);
                choking.Blame(culprit != owner ? culprit : null);
                choking.Arrow = (vent, lid.point);
            }
        }
        else if (HearthSense.smokeInHover.Value)
        {
            // Not choking yet: predict where the smoke will end up.
            // Only the finished simulation is used; asking queues it, and the text fills in once it is done.
            PuffSim.Result? full = SmokeView.PuffResult(spawner);
            SmokePathResult? path = full != null && full.Paths.Count > 0 ? full.Paths[0] : null;
            if (path != null && path.Smothers)
            {
                r.Add(T("smoke_will_trap", Name(path.Ceiling), path.HeightAboveVent.ToString("0.#")), SmokePathHint())
                    .Blame(path.Ceiling != owner ? path.Ceiling : null);
            }
        }
    }

    #endregion

    #region Fermenter, beehive, stations, bed

    private static void FermenterCheck(Fermenter fermenter, Report r)
    {
        if (fermenter.m_nview != null && fermenter.m_nview.IsValid())
        {
            switch (fermenter.GetStatus())
            {
                case Fermenter.Status.Fermenting:
                    double left = fermenter.m_fermentationDuration - fermenter.GetFermentationTime();
                    r.Info.Add(T("ferm_busy", Minutes(left)));
                    break;
                case Fermenter.Status.Ready:
                    r.Info.Add(T("ferm_ready"));
                    break;
            }
        }

        CoverCheck(fermenter.m_roofCheckPoint.position, StationMinCover, "ferm", r);
    }

    /// <summary>Roof and cover for a piece that needs both; the texts are prefix_no_roof and prefix_exposed.</summary>
    private static void CoverCheck(Vector3 point, float min, string prefix, Report r)
    {
        CoverResult cover = CoverProbe.Measure(point);
        r.Cover = cover;
        if (!cover.UnderRoof)
        {
            r.Add(T(prefix + "_no_roof"), T("roof_fix")).Cover = cover;
        }
        else if (cover.Percentage < min)
        {
            r.Add(T(prefix + "_exposed", cover.Percent, Pct(min)), T("gaps_fix")).Cover = cover;
        }
    }

    private static void BeehiveCheck(Beehive hive, Report r)
    {
        // What a working hive is doing, so looking at one always says something about the bees.
        if (hive.m_nview != null && hive.m_nview.IsValid())
        {
            int honey = hive.GetHoneyLevel();
            if (honey >= hive.m_maxHoney)
            {
                r.Info.Add(T("bee_full", honey, hive.m_maxHoney));
            }
            else
            {
                float made = hive.m_nview.GetZDO().GetFloat(ZDOVars.s_product);
                r.Info.Add(T("bee_honey", honey, hive.m_maxHoney, Minutes(Mathf.Max(1f, hive.m_secPerUnit - made))));
            }

            if (hive.m_effectOnlyInDaylight && !EnvMan.IsDaylight())
            {
                r.Info.Add(T("bee_night"));
            }
        }

        if (!hive.CheckBiome())
        {
            Heightmap.Biome here = Heightmap.FindBiome(hive.transform.position);
            r.Add(T("bee_biome", Localize(BiomeSector.GetBiomeName(here))), T("bee_biome_fix", Biomes(hive.m_biome)));
        }

        if (hive.m_maxCover > 0f)
        {
            CoverResult cover = CoverProbe.Measure(hive.m_coverPoint.position);
            r.Cover = cover;
            r.Info.Add(T("bee_cover", cover.Percent, Pct(hive.m_maxCover)));
            if (cover.Percentage >= hive.m_maxCover)
            {
                string by = cover.Blockers(hive.gameObject, out bool pieces, out bool ground);
                r.Add(T("bee_covered", cover.Percent, Pct(hive.m_maxCover), by), BlockFix("bee_covered_fix", "bee_ground_fix", pieces, ground))
                    .Blame(cover.HitObjects().Where(o => o != hive.gameObject)).Cover = cover;
            }
        }
    }

    private static void SmelterCheck(Smelter smelter, Report r)
    {
        if (smelter.m_maxFuel > 0 && smelter.GetFuel() <= 0f)
        {
            r.Add(T("smelter_no_fuel"), T("smelter_no_fuel_fix", Item(smelter.m_fuelItem)));
        }

        if (smelter.m_maxOre > 0 && smelter.GetQueueSize() <= 0)
        {
            string inputs = string.Join(", ", smelter.m_conversion.Where(c => c.m_from != null).Select(c => Item(c.m_from)).Distinct().Take(3));
            r.Add(T("smelter_empty"), T("smelter_empty_fix", inputs));
        }

        if (smelter.m_requiresRoof && smelter.m_roofCheckPoint != null &&
            !CoverProbe.IsUnderRoof(smelter.m_roofCheckPoint.position, out _))
        {
            r.Add(T("smelter_no_roof"), T("roof_fix"));
        }

        if (smelter.m_smokeSpawner != null)
        {
            SmokeCheck(smelter.m_smokeSpawner, smelter.gameObject, smelter.m_blockedSmoke, r);
        }

        Windmill? windmill = smelter.m_windmill;
        if (windmill != null && windmill.m_propeller != null)
        {
            CoverResult cover = CoverProbe.Measure(windmill.m_propeller.position);
            r.Cover = cover;
            if (cover.Percentage > 0f)
            {
                string by = cover.Blockers(smelter.gameObject, out bool pieces, out bool ground);
                r.Add(T("windmill_blocked", cover.Percent, by), BlockFix("windmill_blocked_fix", "windmill_ground_fix", pieces, ground))
                    .Blame(cover.HitObjects().Where(o => o != smelter.gameObject)).Cover = cover;
            }

            if (EnvMan.instance != null && EnvMan.instance.GetWindIntensity() < windmill.m_minWindSpeed)
            {
                r.Add(T("windmill_no_wind"), T("windmill_no_wind_fix"));
            }
        }
    }

    private static void StationCheck(CraftingStation station, Report r, bool ghost)
    {
        if (station.m_craftRequireRoof && station.m_roofCheckPoint != null)
        {
            CoverCheck(station.m_roofCheckPoint.position, StationMinCover, "station", r);
        }

        if (!ghost && station.m_craftRequireFire && !station.m_haveFire)
        {
            r.Add(T("station_no_fire"), T("station_no_fire_fix"));
        }
    }

    private static void BedCheck(Bed bed, Player player, Report r, bool ghost)
    {
        CoverCheck(bed.GetSpawnPoint(), BedMinCover, "bed", r);

        if (EffectArea.IsPointInsideArea(bed.transform.position, EffectArea.Type.Heat) == null)
        {
            r.Add(T("bed_no_fire"), T("bed_no_fire_fix"));
        }

        if (ghost)
        {
            return;
        }

        if (player.IsSensed())
        {
            r.Add(T("bed_enemies"), T("bed_enemies_fix"));
        }

        if (player.GetSEMan().HaveStatusEffect(SEMan.s_statusEffectWet))
        {
            r.Add(T("bed_wet"), T("bed_wet_fix"));
        }
    }

    #endregion

    #region Crops

    private static void PlantCheck(Plant plant, Report r)
    {
        Vector3 pos = plant.transform.position;
        Heightmap? heightmap = Heightmap.FindHeightmap(pos);
        if (heightmap != null)
        {
            Heightmap.Biome biome = heightmap.GetBiome(pos);
            if ((biome & plant.m_biome) == 0)
            {
                r.Add(T("plant_biome", Localize(BiomeSector.GetBiomeName(biome))), T("plant_biome_fix", Biomes(plant.m_biome)));
            }

            if (plant.m_needCultivatedGround && !heightmap.IsCultivated(pos))
            {
                r.Add(T("plant_not_cultivated"), T("plant_not_cultivated_fix"));
            }

            bool shielded = ShieldGenerator.IsInsideShield(pos);
            if (!plant.m_tolerateHeat && biome == Heightmap.Biome.AshLands && !shielded)
            {
                r.Add(T("plant_too_hot"), T("plant_shield_fix"));
            }

            if (!plant.m_tolerateCold && (biome == Heightmap.Biome.DeepNorth || biome == Heightmap.Biome.Mountain) && !shielded)
            {
                r.Add(T("plant_too_cold"), T("plant_shield_fix"));
            }
        }

        // Plant.HaveRoof: anything solid straight above, up to 100 m.
        if (plantRoofMask == 0)
        {
            plantRoofMask = LayerMask.GetMask("Default", "static_solid", "piece");
        }

        if (Physics.Raycast(pos, Vector3.up, out RaycastHit roof, 100f, plantRoofMask))
        {
            GameObject? culprit = Culprit.Of(roof.collider);
            r.Add(T("plant_no_sun", Name(culprit), Mathf.RoundToInt(roof.distance)), T("plant_no_sun_fix")).Blame(culprit);
        }

        // Plant.HaveGrowSpace: nothing but unhealthy plants inside the grow radius.
        if (plantSpaceMask == 0)
        {
            plantSpaceMask = LayerMask.GetMask("Default", "static_solid", "Default_small", "piece", "piece_nonsolid");
        }

        var crowding = new List<GameObject>();
        int count = Physics.OverlapSphereNonAlloc(pos, plant.m_growRadius, overlap, plantSpaceMask);
        for (int i = 0; i < count; i++)
        {
            Plant? other = overlap[i].GetComponent<Plant>();
            if (other == plant)
            {
                continue;
            }

            if (other == null || other.GetStatus() == Plant.Status.Healthy)
            {
                GameObject? culprit = other != null ? other.gameObject : Culprit.Of(overlap[i]);
                if (culprit != null && culprit != plant.gameObject && !crowding.Contains(culprit))
                {
                    crowding.Add(culprit);
                }
            }
        }

        if (crowding.Count > 0)
        {
            r.Add(T("plant_no_space", Name(crowding[0]), crowding.Count), T("plant_no_space_fix", plant.m_growRadius.ToString("0.#")))
                .Blame(crowding);
        }

        if (plant.m_attachDistance > 0f && !plant.GetClosestAttachPosRot(out _, out _, out _))
        {
            r.Add(T("plant_no_wall"), T("plant_no_wall_fix"));
        }
    }

    #endregion

    /// <summary>The fix for blocked rays: clear the glowing pieces, and/or what to do about the ground, which can't glow.</summary>
    private static string BlockFix(string pieceKey, string groundKey, bool pieces, bool ground) =>
        pieces && ground ? T(pieceKey) + " " + T(groundKey) : ground ? T(groundKey) : T(pieceKey);

    internal static int Pct(float fraction) => Mathf.RoundToInt(fraction * 100f);

    internal static string Minutes(double seconds) =>
        seconds >= 90 ? T("minutes", Mathf.CeilToInt((float)(seconds / 60))) : T("seconds", Mathf.Max(1, Mathf.CeilToInt((float)seconds)));
}
