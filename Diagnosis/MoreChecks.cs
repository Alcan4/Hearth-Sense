using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using static HearthSense.Diagnosis.Text;

namespace HearthSense.Diagnosis;

/// <summary>Creatures, portals, carts, ships, station extensions and the check-before-placing ghost.</summary>
internal static partial class Checks
{
    private static Report? DiagnoseMore(GameObject hover, Player player)
    {
        if (HearthSense.checkCreatures.Value && hover.GetComponentInParent<Tameable>() is { } tame)
        {
            return Run(tame.gameObject, r => CreatureCheck(tame, r));
        }

        if (HearthSense.checkTravel.Value)
        {
            if (hover.GetComponentInParent<TeleportWorld>() is { } portal)
            {
                return Run(portal.gameObject, r => PortalCheck(portal, player, r));
            }

            if (hover.GetComponentInParent<Vagon>() is { } cart)
            {
                return Run(cart.gameObject, r => CartCheck(cart, r));
            }

            if (hover.GetComponentInParent<Ship>() is { } ship)
            {
                return Run(ship.gameObject, r => ShipCheck(ship, r));
            }
        }

        if (HearthSense.checkCraftingStations.Value && hover.GetComponentInParent<StationExtension>() is { } extension)
        {
            return Run(extension.gameObject, r => ExtensionCheck(extension, r));
        }

        return null;
    }

    #region Taming and breeding

    private static void CreatureCheck(Tameable tame, Report r)
    {
        MonsterAI? ai = tame.m_monsterAI;
        bool alerted = ai != null && ai.IsAlerted();
        if (!tame.IsTamed())
        {
            float left = tame.GetRemainingTime();
            r.Info.Add(T("tame_progress", Pct(1f - left / Mathf.Max(1f, tame.m_tamingTime))));
            // Tameable.TamingUpdate: every 3 s takes 3 s off, but only when fed and calm.
            if (tame.IsHungry())
            {
                r.Add(T("tame_hungry"), T("tame_hungry_fix", Foods(ai)));
            }

            if (alerted)
            {
                r.Add(T("tame_alerted"), T("tame_alerted_fix"));
            }

            if (!tame.IsHungry() && !alerted)
            {
                r.Info.Add(T("tame_eta", Minutes(left)));
            }

            if (ai != null && (ai.m_afraidOfFire || ai.m_avoidFire) &&
                EffectArea.IsPointInsideArea(tame.transform.position, EffectArea.Type.Fire, 3f) is { } fire)
            {
                GameObject culprit = fire.GetComponentInParent<Piece>()?.gameObject ?? fire.gameObject;
                r.Add(T("tame_fire", Name(culprit)), T("tame_fire_fix")).Blame(culprit);
            }

            return;
        }

        if (tame.GetComponent<Procreation>() is { } love)
        {
            BreedCheck(tame, love, ai, alerted, r);
        }
    }

    private static void BreedCheck(Tameable tame, Procreation love, MonsterAI? ai, bool alerted, Report r)
    {
        if (love.IsPregnant())
        {
            r.Info.Add(T("breed_pregnant"));
            return;
        }

        if (tame.IsHungry())
        {
            r.Add(T("breed_hungry"), T("tame_hungry_fix", Foods(ai)));
        }

        if (alerted)
        {
            r.Add(T("breed_alerted"), T("tame_alerted_fix"));
        }

        ZNetScene? scene = ZNetScene.instance;
        GameObject? self = scene != null ? scene.GetPrefab(tame.m_nview.GetZDO().GetPrefab()) : null;
        if (self == null)
        {
            return;
        }

        Vector3 pos = tame.transform.position;
        GameObject? offspring = love.m_offspring != null ? scene!.GetPrefab(Utils.GetPrefabName(love.m_offspring)) : null;
        int crowd = SpawnSystem.GetNrOfInstances(self, pos, love.m_totalCheckRange) +
                    (offspring != null ? SpawnSystem.GetNrOfInstances(offspring, pos, love.m_totalCheckRange) : 0);
        if (crowd >= love.m_maxCreatures)
        {
            r.Add(T("breed_crowded", crowd, love.m_maxCreatures, Mathf.RoundToInt(love.m_totalCheckRange)),
                T("breed_crowded_fix", love.m_maxCreatures - 1));
        }

        if (love.m_noPartnerOffspring == null)
        {
            GameObject partner = love.m_seperatePartner != null ? love.m_seperatePartner : self;
            int partners = SpawnSystem.GetNrOfInstances(partner, pos, love.m_partnerCheckRange, false, true);
            int need = love.m_seperatePartner != null ? 1 : 2;
            if (partners < need)
            {
                r.Add(T("breed_no_partner", love.m_partnerCheckRange.ToString("0.#")), T("breed_no_partner_fix"));
            }
        }

        r.Info.Add(T("breed_love", love.GetLovePoints(), love.m_requiredLovePoints));
    }

    private static string Foods(MonsterAI? ai) =>
        ai?.m_consumeItems is { Count: > 0 } items
            ? string.Join(", ", items.Where(i => i != null).Select(Item).Distinct().Take(4))
            : "?";

    #endregion

    #region Portals, carts, ships

    private static void PortalCheck(TeleportWorld portal, Player player, Report r)
    {
        if (!portal.HaveTarget())
        {
            string tag = portal.GetText();
            r.Add(string.IsNullOrEmpty(tag) ? T("portal_no_tag") : T("portal_unlinked", tag), T("portal_unlinked_fix"));
        }

        if (!player.IsTeleportable(portal.m_allowAllItems))
        {
            bool teleportAll = portal.m_allowAllItems || (ZoneSystem.instance != null && ZoneSystem.instance.GetGlobalKey(GlobalKeys.TeleportAll));
            List<string> blocking = player.GetInventory().GetAllItems()
                .Where(i => i.m_shared.m_toolTier >= 1000 || (!teleportAll && !i.m_shared.m_teleportable))
                .Select(i => Localize(i.m_shared.m_name)).Distinct().ToList();
            string list = string.Join(", ", blocking.Take(5)) + (blocking.Count > 5 ? T("and_more", blocking.Count - 5) : "");
            r.Add(T("portal_items", list), T("portal_items_fix"));
        }
    }

    private static void CartCheck(Vagon cart, Report r)
    {
        float weight = cart.m_container != null ? cart.m_container.GetInventory().GetTotalWeight() : 0f;
        float mass = cart.m_baseMass + weight * cart.m_itemWeightMassFactor;
        r.Info.Add(T("cart_load", Mathf.RoundToInt(weight), Mathf.RoundToInt(mass)));
        if (cart.GetComponent<WearNTear>() is { } wnt && wnt.GetHealthPercentage() < 0.99f)
        {
            r.Info.Add(T("health", Pct(wnt.GetHealthPercentage())));
        }

        if (cart.m_nview.IsValid() && cart.m_bodies.Length > 0 && cart.IsAttached() && cart.m_bodies[0].GetPointVelocity(cart.transform.position).sqrMagnitude < 0.04f &&
            Player.m_localPlayer != null && Player.m_localPlayer.GetVelocity().sqrMagnitude > 1f)
        {
            r.Add(T("cart_stuck"), T("cart_stuck_fix"));
        }
    }

    private static void ShipCheck(Ship ship, Report r)
    {
        if (ship.GetComponent<WearNTear>() is { } wnt)
        {
            r.Info.Add(T("health", Pct(wnt.GetHealthPercentage())));
        }

        if (ship.transform.up.y < 0f)
        {
            r.Add(T("ship_upside_down", Mathf.RoundToInt(ship.m_upsideDownDmg / Mathf.Max(0.1f, ship.m_upsideDownDmgInterval))), T("ship_upside_down_fix"));
        }

        if (!ship.m_ashlandsReady && WorldGenerator.GetAshlandsOceanGradient(ship.transform.position) >= 0f)
        {
            r.Add(T("ship_ashlands"), T("ship_ashlands_fix"));
        }

        if (Time.time - ship.m_lastWaterImpactTime < 5f)
        {
            r.Add(T("ship_impact"), T("ship_impact_fix"));
        }

        if (ZoneSystem.instance != null &&
            ZoneSystem.instance.GetGroundHeight(ship.transform.position) > ship.transform.position.y - 0.5f)
        {
            r.Add(T("ship_aground"), T("ship_aground_fix"));
        }
    }

    #endregion

    private static void ExtensionCheck(StationExtension extension, Report r)
    {
        CraftingStation? station = extension.FindClosestStationInRange(extension.transform.position);
        string name = extension.m_craftingStation != null ? Localize(extension.m_craftingStation.m_name) : "?";
        if (station == null)
        {
            r.Add(T("ext_no_station", name, extension.m_maxStationDistance.ToString("0.#")), T("ext_no_station_fix", name));
        }
        else
        {
            r.Info.Add(T("ext_connected", Name(station.gameObject)));
        }
    }

    #region Check before placing

    /// <summary>The same checks as for a placed piece, run on the placement ghost where it would go.</summary>
    public static Report DiagnoseGhost(GameObject ghost, Player player)
    {
        var r = new Report(ghost);
        if (ghost.GetComponent<Fermenter>() is { } fermenter)
        {
            CoverCheck(fermenter.m_roofCheckPoint.position, StationMinCover, "ferm", r);
        }
        else if (ghost.GetComponent<Beehive>() is { } hive)
        {
            BeehiveCheck(hive, r);
        }
        else if (ghost.GetComponent<Bed>() is { } bed)
        {
            BedCheck(bed, player, r, true);
        }
        else if (ghost.GetComponent<CraftingStation>() is { } station)
        {
            StationCheck(station, r, true);
        }
        else if (ghost.GetComponent<Fireplace>() is { } fire)
        {
            FireCoverCheck(fire, r);
        }
        else if (ghost.GetComponent<Plant>() is { } plant)
        {
            PlantCheck(plant, r);
        }

        r.Info.Insert(0, r.Findings.Count == 0 ? T("ghost_good") : T("ghost_here"));
        return r;
    }

    #endregion
}
