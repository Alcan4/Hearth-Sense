using UnityEngine;
using static HearthSense.Diagnosis.Text;

namespace HearthSense.Diagnosis;

/// <summary>Checks for any build piece: rain wear with the gap it comes through, and base zone and ward when inspecting.</summary>
internal static class PieceChecks
{
    private static readonly RaycastHit[] hits = new RaycastHit[64];

    public static Report? Add(Report? r, WearNTear wnt, bool inspecting)
    {
        if (HearthSense.checkRain.Value && wnt.m_noRoofWear)
        {
            RainCheck(ref r, wnt);
        }

        if (inspecting && HearthSense.showBaseZone.Value)
        {
            r ??= new Report(wnt.gameObject);
            Vector3 pos = wnt.transform.position;
            r.Info.Add(EffectArea.IsPointInsideArea(pos, EffectArea.Type.PlayerBase) != null ? T("zone_base") : T("zone_wild"));
            string? owner = null;
            foreach (PrivateArea area in PrivateArea.m_allAreas)
            {
                if (area != null && area.IsEnabled() && area.IsInside(pos, 0f))
                {
                    owner = area.GetCreatorName();
                    break;
                }
            }

            r.Info.Add(owner != null ? T("ward_yes", owner) : T("ward_no"));
        }

        return r;
    }

    /// <summary>WearNTear.UpdateWear: a piece with nothing solid above loses health in the rain until it is at half.</summary>
    private static void RainCheck(ref Report? r, WearNTear wnt)
    {
        Vector3 start = wnt.transform.position + Vector3.up * wnt.m_roofCheckOffset;
        if (WearNTear.s_rayMask == 0 || ShieldGenerator.IsInsideShield(wnt.transform.position) ||
            WearNTear.RoofCheck(wnt.transform, wnt.transform.position, out _, wnt.m_roofCheckOffset))
        {
            return;
        }

        // Rain comes through: find a leaky piece in the way (thatch and the like don't count as a roof).
        GameObject? leak = null;
        float nearest = float.MaxValue;
        Vector3 leakPoint = start + Vector3.up * 3f;
        int count = Physics.SphereCastNonAlloc(start, 0.1f, Vector3.up, hits, 100f, WearNTear.s_rayMask);
        for (int i = 0; i < count; i++)
        {
            if (hits[i].distance < nearest && !Utils.IsAncestor(hits[i].collider.transform, wnt.transform) &&
                hits[i].collider.gameObject.CompareTag("leaky"))
            {
                nearest = hits[i].distance;
                leak = Culprit.Of(hits[i].collider);
                leakPoint = hits[i].point;
            }
        }

        r ??= new Report(wnt.gameObject);
        int health = Checks.Pct(wnt.GetHealthPercentage());
        if (leak == null)
        {
            // Open sky is normal for outer walls and roofs, so it is a note rather than a problem.
            r.Info.Add(T("rain_wear", health));
            return;
        }

        // The rain-gap trace: from the leaky piece down onto this one.
        Finding finding = r.Add(T("rain_leak", Name(leak), health), T("rain_leak_fix")).Blame(leak);
        finding.Arrow = (leakPoint, start);
    }
}
