using System.Collections.Generic;
using HearthSense.Diagnosis;
using HarmonyLib;
using UnityEngine;

namespace HearthSense.Support;

/// <summary>
/// Leaves a marker where a piece fell because it lost support, naming what caused it. Pieces you remove with
/// the hammer never get a marker, but they are remembered as the cause if something falls because of them.
/// Only pieces this client simulates are seen, which is normally everything near you.
/// </summary>
internal static class CollapseTracker
{
    private const float CauseWindow = 30f;
    private const float CauseRadius = 12f;

    private struct Event
    {
        public float Time;
        public Vector3 Position;
        public string Name;
        public string Kind;
    }

    private static readonly Dictionary<ZDOID, float> manualRemovals = new();
    private static readonly List<Event> events = new();
    private static readonly List<GameObject> markers = new();
    private static Material? beamMaterial;

    private const int MaxOutlines = 12;
    private static readonly List<(float time, List<(Matrix4x4 matrix, Bounds bounds)> boxes)> outlines = new();
    private static readonly Visuals.LinePool outlinePool = new("HearthSense_CollapseOutlines");

    /// <summary>
    /// The hammer is taking this piece away: no marker for it, but it is remembered as a possible cause, even when
    /// another player's client destroys it.
    /// </summary>
    public static void OnHammerRemove(WearNTear piece)
    {
        if (!HearthSense.modEnabled.Value || piece.m_nview == null || !piece.m_nview.IsValid())
        {
            return;
        }

        manualRemovals[piece.m_nview.GetZDO().m_uid] = Time.time;
        events.Add(new Event { Time = Time.time, Position = piece.GetCOM(), Name = Text.Name(piece.gameObject), Kind = "removed" });
    }

    public static void OnDestroy(WearNTear piece, HitData? hit)
    {
        if (!HearthSense.modEnabled.Value || piece.m_nview == null || !piece.m_nview.IsValid())
        {
            return;
        }

        Prune();
        ZDOID id = piece.m_nview.GetZDO().m_uid;
        Vector3 position = piece.GetCOM();
        string name = Text.Name(piece.gameObject);

        if (manualRemovals.Remove(id))
        {
            return;
        }

        if (hit != null || piece.HaveSupport())
        {
            events.Add(new Event { Time = Time.time, Position = position, Name = name, Kind = "broke" });
            return;
        }

        string text = Cause(position, name, piece);
        events.Add(new Event { Time = Time.time, Position = position, Name = name, Kind = "fell" });
        if (HearthSense.collapseMarkers.Value)
        {
            SpawnMarker(position, text);
            RememberOutline(piece);
        }
    }

    private static string Cause(Vector3 position, string name, WearNTear piece)
    {
        Event? cause = null;
        float bestDistance = float.MaxValue;
        foreach (Event e in events)
        {
            float distance = Vector3.Distance(e.Position, position);
            if (Time.time - e.Time <= CauseWindow && distance <= CauseRadius && distance < bestDistance)
            {
                bestDistance = distance;
                cause = e;
            }
        }

        if (cause is { } c)
        {
            return Text.T("collapse_after_" + c.Kind, name, c.Name);
        }

        return Text.T("collapse_no_support", name, Mathf.RoundToInt(piece.m_support), Mathf.RoundToInt(piece.GetMinSupport()));
    }

    private static void SpawnMarker(Vector3 position, string text)
    {
        var marker = new GameObject("HearthSense_CollapseMarker");
        marker.transform.position = position;
        beamMaterial ??= Visuals.LinePool.CreateMaterial();
        LineRenderer beam = marker.AddComponent<LineRenderer>();
        beam.useWorldSpace = true;
        beam.positionCount = 2;
        beam.SetPosition(0, position);
        beam.SetPosition(1, position + Vector3.up * 3f);
        beam.widthMultiplier = 0.08f;
        beam.material = beamMaterial;
        Color color = HearthSense.highlightColor.Value;
        beam.startColor = color;
        beam.endColor = new Color(color.r, color.g, color.b, 0f);
        beam.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

        float ttl = HearthSense.collapseMarkerSeconds.Value;
        Chat.instance?.SetNpcText(marker, Vector3.up * 3.2f, 40f, ttl, "", text, false);
        Object.Destroy(marker, ttl);
        markers.Add(marker);
    }

    /// <summary>Keeps the shape of a fallen piece as up to two boxes, drawn as a ghost outline where it stood.</summary>
    private static void RememberOutline(WearNTear piece)
    {
        var boxes = new List<(Matrix4x4, Bounds)>();
        foreach (MeshFilter filter in piece.GetComponentsInChildren<MeshFilter>())
        {
            if (filter.sharedMesh == null || filter.GetComponent<Renderer>() is not { enabled: true } || filter.name.Contains("LOD1") || filter.name.Contains("LOD2"))
            {
                continue;
            }

            Bounds bounds = filter.sharedMesh.bounds;
            if (bounds.size.sqrMagnitude < 0.05f)
            {
                continue;
            }

            boxes.Add((filter.transform.localToWorldMatrix, bounds));
            if (boxes.Count >= 2)
            {
                break;
            }
        }

        if (boxes.Count == 0)
        {
            return;
        }

        outlines.Add((Time.time, boxes));
        if (outlines.Count > MaxOutlines)
        {
            outlines.RemoveAt(0);
        }
    }

    private static readonly Vector3[] cornerBuffer = new Vector3[8];
    private static readonly int[] RingOffsets = { 0, 2 };
    private static readonly int[] Uprights = { 0, 1, 4, 5 };

    /// <summary>Draws the ghost outlines of recent collapses, fading over the last third of their time.</summary>
    public static void Tick()
    {
        if (outlines.Count == 0)
        {
            return;
        }

        float ttl = HearthSense.collapseMarkerSeconds.Value;
        for (int i = outlines.Count - 1; i >= 0; i--)
        {
            if (Time.time - outlines[i].time > ttl)
            {
                outlines.RemoveAt(i);
            }
        }

        outlinePool.Begin();
        Color color = HearthSense.highlightColor.Value;
        Vector3[] corners = cornerBuffer;
        foreach ((float time, List<(Matrix4x4 matrix, Bounds bounds)> boxes) in outlines)
        {
            float age = (Time.time - time) / Mathf.Max(1f, ttl);
            outlinePool.Alpha = Mathf.Clamp01((1f - age) * 3f) * 0.7f;
            foreach ((Matrix4x4 matrix, Bounds bounds) in boxes)
            {
                Vector3 min = bounds.min;
                Vector3 max = bounds.max;
                for (int i = 0; i < 8; i++)
                {
                    corners[i] = matrix.MultiplyPoint3x4(new Vector3((i & 1) == 0 ? min.x : max.x, (i & 2) == 0 ? min.y : max.y, (i & 4) == 0 ? min.z : max.z));
                }

                // Bottom and top rings, then the four uprights.
                foreach (int y in RingOffsets)
                {
                    LineRenderer? ring = outlinePool.Get(5, 0.03f, color, color);
                    if (ring != null)
                    {
                        ring.SetPosition(0, corners[0 + y]);
                        ring.SetPosition(1, corners[1 + y]);
                        ring.SetPosition(2, corners[5 + y]);
                        ring.SetPosition(3, corners[4 + y]);
                        ring.SetPosition(4, corners[0 + y]);
                    }
                }

                foreach (int c in Uprights)
                {
                    LineRenderer? upright = outlinePool.Get(2, 0.03f, color, color);
                    upright?.SetPosition(0, corners[c]);
                    upright?.SetPosition(1, corners[c + 2]);
                }
            }
        }

        outlinePool.End();
    }

    public static void ClearMarkers()
    {
        outlines.Clear();
        outlinePool.Clear();
        foreach (GameObject marker in markers)
        {
            if (marker != null)
            {
                Object.Destroy(marker);
            }
        }

        markers.Clear();
    }

    private static void Prune()
    {
        events.RemoveAll(e => Time.time - e.Time > CauseWindow);
        markers.RemoveAll(m => m == null);
        if (manualRemovals.Count > 64)
        {
            var stale = new List<ZDOID>();
            foreach (KeyValuePair<ZDOID, float> pair in manualRemovals)
            {
                if (Time.time - pair.Value > 30f)
                {
                    stale.Add(pair.Key);
                }
            }

            foreach (ZDOID id in stale)
            {
                manualRemovals.Remove(id);
            }
        }
    }
}

// The game calls this once it is sure a player may take the piece away.
[HarmonyPatch(typeof(WearNTear), nameof(WearNTear.Remove))]
internal static class HammerRemovePatch
{
    private static void Prefix(WearNTear __instance)
    {
        try
        {
            CollapseTracker.OnHammerRemove(__instance);
        }
        catch (System.Exception e)
        {
            HearthSense.logger.LogDebug($"Collapse tracking skipped: {e.Message}");
        }
    }
}

[HarmonyPatch(typeof(WearNTear), nameof(WearNTear.Destroy))]
internal static class WearNTearDestroyPatch
{
    private static void Prefix(WearNTear __instance, HitData? hitData)
    {
        try
        {
            CollapseTracker.OnDestroy(__instance, hitData);
        }
        catch (System.Exception e)
        {
            HearthSense.logger.LogDebug($"Collapse tracking skipped: {e.Message}");
        }
    }
}
