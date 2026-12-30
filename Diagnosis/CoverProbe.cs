using System.Collections.Generic;
using UnityEngine;

namespace HearthSense.Diagnosis;

internal struct CoverRay
{
    public Vector3 Origin;
    public Vector3 Direction;
    public bool Hit;
    public Vector3 End;
    public GameObject? HitObject;

    /// <summary>The ray hit the ground, or a rock or cliff that can't glow.</summary>
    public bool HitGround;
}

/// <summary>The same measurement as the game's Cover.GetCoverForPoint, with each ray kept.</summary>
internal sealed class CoverResult
{
    public Vector3 Point;
    public float Percentage;
    public bool UnderRoof;
    public GameObject? Roof;
    public readonly List<CoverRay> Rays = new();

    public int Percent => Mathf.RoundToInt(Percentage * 100f);

    /// <summary>
    /// What blocks the rays, for the text: the pieces by name (most hits first) and "the ground" for terrain and
    /// rocks, which can't glow. Pieces in <paramref name="ignore"/> (the thing itself) are left out.
    /// </summary>
    public string Blockers(GameObject? ignore, out bool anyPieces, out bool ground)
    {
        var counts = new Dictionary<GameObject, int>();
        ground = false;
        foreach (CoverRay ray in Rays)
        {
            if (!ray.Hit)
            {
                continue;
            }

            if (ray.HitObject != null && ray.HitObject != ignore)
            {
                counts[ray.HitObject] = counts.TryGetValue(ray.HitObject, out int n) ? n + 1 : 1;
            }
            else if (ray.HitGround)
            {
                ground = true;
            }
        }

        var names = new List<string>();
        foreach (KeyValuePair<GameObject, int> pair in System.Linq.Enumerable.OrderByDescending(counts, p => p.Value))
        {
            string name = Text.Name(pair.Key);
            if (!names.Contains(name))
            {
                names.Add(name);
            }
        }

        anyPieces = names.Count > 0;
        if (names.Count > 3)
        {
            names.RemoveRange(3, names.Count - 3);
        }

        if (ground)
        {
            names.Add(Text.T("the_ground"));
        }

        return string.Join(", ", names);
    }

    public IEnumerable<GameObject> HitObjects()
    {
        var seen = new HashSet<GameObject>();
        foreach (CoverRay ray in Rays)
        {
            if (ray.HitObject != null && seen.Add(ray.HitObject))
            {
                yield return ray.HitObject;
            }
        }
    }
}

internal static class CoverProbe
{
    private static readonly RaycastHit[] roofHits = new RaycastHit[128];

    /// <summary>
    /// Asks the game's own Cover.GetCoverForPoint and reads which of its rays hit what, so the percentage always
    /// matches what the fermenter, bed, beehive or fire sees. Casting the rays again here gave another result close to
    /// a limit: the game's diagonal rays aren't normalised, which counts for its batched rays but not for Physics.Raycast.
    /// </summary>
    public static CoverResult Measure(Vector3 point, float minDistance = 0.5f)
    {
        var result = new CoverResult { Point = point };
        Cover.GetCoverForPoint(point, out result.Percentage, out _, minDistance);
        for (int i = 0; i < Cover.m_coverRays.Length; i++)
        {
            Vector3 ray = Cover.m_coverRays[i];
            Vector3 origin = point + ray * minDistance;
            Vector3 direction = ray.normalized;
            var coverRay = new CoverRay { Origin = origin, Direction = direction };
            RaycastHit hit = Cover.m_results[i];
            if (hit.distance > 0f)
            {
                coverRay.Hit = true;
                coverRay.End = hit.point;
                coverRay.HitObject = Culprit.Of(hit.collider);
                coverRay.HitGround = coverRay.HitObject == null;
            }
            else
            {
                coverRay.End = origin + direction * (Cover.m_coverRayDistance - minDistance);
            }

            result.Rays.Add(coverRay);
        }

        result.UnderRoof = IsUnderRoof(point, out result.Roof);
        return result;
    }

    /// <summary>Same as Cover.IsUnderRoof, but also returns what the roof is.</summary>
    public static bool IsUnderRoof(Vector3 point, out GameObject? roof)
    {
        Cover.Setup();
        roof = null;
        int count = Physics.SphereCastNonAlloc(point, 0.1f, Vector3.up, roofHits, 100f, Cover.m_coverRayMask);
        float best = float.MaxValue;
        bool covered = false;
        for (int i = 0; i < count; i++)
        {
            RaycastHit hit = roofHits[i];
            if (hit.collider.gameObject.CompareTag("leaky"))
            {
                continue;
            }

            covered = true;
            if (hit.distance < best)
            {
                best = hit.distance;
                roof = Culprit.Of(hit.collider);
            }
        }

        return covered;
    }
}

internal static class Culprit
{
    /// <summary>The object a player would recognise for a collider: the build piece, tree or rock it belongs to.</summary>
    public static GameObject? Of(Collider? collider)
    {
        if (collider == null)
        {
            return null;
        }

        Piece? piece = collider.GetComponentInParent<Piece>();
        if (piece != null)
        {
            return piece.gameObject;
        }

        ZNetView? view = collider.GetComponentInParent<ZNetView>();
        if (view != null)
        {
            return view.gameObject;
        }

        // Terrain and static location meshes have nothing to glow.
        return null;
    }
}
