using System.Collections.Generic;
using UnityEngine;

namespace HearthSense.Support;

/// <summary>
/// Colours every piece around the inspected spot by support, with the game's own hammer colours. The colours are
/// set once and stay put, instead of the game's highlight that fades after 0.2 s and needs constant re-lighting.
/// Each pass works out the colours a slice per frame into a fresh buffer, and only when the pass is complete are
/// the changes swapped in, so nothing sweeps across the base.
/// </summary>
internal static class SupportView
{
    // Support values settle over a few of the game's support updates after a change, so a change triggers a short
    // series of passes and then nothing more until the next change.
    private static readonly float[] SettleDelays = { 0.25f, 1f, 2.5f };
    private static int settleStep = int.MaxValue;
    private static float settleStart;
    private static bool active;

    public static bool Listening => active;
    private const double ScanBudgetMs = 0.3;
    private const double ApplyBudgetMs = 0.6;

    private static readonly Dictionary<WearNTear, Color> lit = new();
    private static readonly Dictionary<WearNTear, Color> next = new();
    private static readonly List<(WearNTear piece, Color? color)> pending = new();
    private static readonly System.Diagnostics.Stopwatch watch = new();
    private static readonly List<(float distance, int index)> sortKeys = new();
    private static readonly List<(WearNTear piece, Color? color)> sorted = new();
    private static List<WearNTear>? scanList;
    private static int scanIndex;
    private static bool scanning;
    private static float nextPass;
    private static Vector3 center;

    /// <summary>On while inspecting the area, or a build piece whose support is the story.</summary>
    private static bool Wanted()
    {
        if (!HearthSense.supportColours.Value || !Diagnosis.Inspector.Active)
        {
            return false;
        }

        if (Diagnosis.Inspector.Area)
        {
            return true;
        }

        return Diagnosis.Doctor.Current?.Chain != null;
    }

    public static void Tick(Player player, ICollection<GameObject> skip)
    {
        // Idle: nothing inspected and nothing left to undo.
        if (!active && !scanning && lit.Count == 0 && pending.Count == 0 && !Diagnosis.Inspector.Active)
        {
            return;
        }

        // The colours can't fade, so they drop out halfway through the inspection's fade.
        if (!Wanted() || Diagnosis.Inspector.Alpha < 0.5f)
        {
            if (lit.Count > 0 || scanning)
            {
                ClearAll();
            }

            active = false;

            Apply();
            return;
        }

        if (!active || Vector3.Distance(center, Diagnosis.Inspector.Center(player)) > 1f)
        {
            // A new inspection, or a different spot: colour it now, then follow the usual settling passes.
            active = true;
            center = Diagnosis.Inspector.Center(player);
            nextPass = 0f;
            settleStep = int.MaxValue;
            firstPass = true;
        }

        // The first colouring of an inspection goes now; the passes after a build change wait for quiet frames.
        if (!scanning && pending.Count == 0 && Time.time >= nextPass && (firstPass || QuietFrames.Allow(ref passWaiting)))
        {
            nextPass = float.MaxValue;
            if (settleStep < SettleDelays.Length)
            {
                settleStep++;
                nextPass = settleStep < SettleDelays.Length ? settleStart + SettleDelays[settleStep] : float.MaxValue;
            }

            scanning = true;
            scanIndex = 0;
            scanList = WearNTear.GetAllInstances();
            next.Clear();
        }

        if (scanning && (firstPass || QuietFrames.IsFree))
        {
            QuietFrames.Claim();
            Scan(skip);
        }

        if (firstPass || QuietFrames.IsFree)
        {
            Apply();
        }

        if (firstPass && !scanning && pending.Count == 0)
        {
            firstPass = false;
        }
    }

    private static bool firstPass;
    private static float passWaiting = -1f;

    /// <summary>Works out the wanted colours a slice at a time; on the last slice, queues only what changed.</summary>
    private static void Scan(ICollection<GameObject> skip)
    {
        float radius = HearthSense.supportRadius.Value;
        float radiusSqr = radius * radius;
        float threshold = HearthSense.supportOnlyWeak.Value ? 0.5f : 2f;
        int max = HearthSense.supportMaxPieces.Value;
        watch.Restart();
        List<WearNTear> all = scanList!;
        while (scanIndex < all.Count && next.Count < max)
        {
            if ((scanIndex & 31) == 0 && watch.Elapsed.TotalMilliseconds > ScanBudgetMs)
            {
                return;
            }

            WearNTear piece = all[scanIndex++];
            if (piece == null || (piece.transform.position - center).sqrMagnitude > radiusSqr || skip.Contains(piece.gameObject))
            {
                continue;
            }

            // -1 means full support (vanilla shows blue); 0..1 runs red to green.
            float value = piece.GetSupportColorValue();
            if (value > threshold || (threshold < 1f && value < 0f))
            {
                continue;
            }

            next[piece] = ColorFor(value);
        }

        // Pass complete: swap in the differences only.
        foreach (KeyValuePair<WearNTear, Color> pair in lit)
        {
            if (pair.Key != null && !next.ContainsKey(pair.Key))
            {
                pending.Add((pair.Key, null));
            }
        }

        foreach (KeyValuePair<WearNTear, Color> pair in next)
        {
            if (!lit.TryGetValue(pair.Key, out Color old) || !Similar(old, pair.Value))
            {
                pending.Add((pair.Key, pair.Value));
            }
        }

        // Nearest first, so a fresh view fills in as a quick ring outwards rather than a sweep. Distances are
        // worked out once per piece, not inside every comparison.
        if (pending.Count > 1)
        {
            sortKeys.Clear();
            for (int i = 0; i < pending.Count; i++)
            {
                WearNTear p = pending[i].piece;
                sortKeys.Add((p != null ? (p.transform.position - center).sqrMagnitude : 0f, i));
            }

            sortKeys.Sort((a, b) => a.distance.CompareTo(b.distance));
            sorted.Clear();
            foreach ((float _, int index) in sortKeys)
            {
                sorted.Add(pending[index]);
            }

            pending.Clear();
            pending.AddRange(sorted);
        }

        scanning = false;
        scanList = null;
    }

    /// <summary>A piece appeared or disappeared: if it is in the coloured area, recolour after support settles.</summary>
    public static void PiecesChanged(Bounds area)
    {
        if (!active)
        {
            return;
        }

        float radius = HearthSense.supportRadius.Value + 2f;
        if (area.SqrDistance(center) > radius * radius)
        {
            return;
        }

        settleStart = Time.time;
        settleStep = 0;
        nextPass = Mathf.Min(nextPass, Time.time + SettleDelays[0]);
    }

    /// <summary>Sets or clears colours within a small time budget per frame.</summary>
    private static void Apply()
    {
        MaterialMan? materials = MaterialMan.instance;
        if (pending.Count == 0 || materials == null)
        {
            pending.Clear();
            return;
        }

        watch.Restart();
        int done = 0;
        while (done < pending.Count && watch.Elapsed.TotalMilliseconds < ApplyBudgetMs)
        {
            (WearNTear piece, Color? color) = pending[done++];
            if (piece == null)
            {
                continue;
            }

            if (color is { } c)
            {
                materials.SetValue(piece.gameObject, ShaderProps._EmissionColor, c * 0.4f);
                materials.SetValue(piece.gameObject, ShaderProps._Color, c);
                lit[piece] = c;
            }
            else
            {
                materials.ResetValue(piece.gameObject, ShaderProps._EmissionColor);
                materials.ResetValue(piece.gameObject, ShaderProps._Color);
                lit.Remove(piece);
            }
        }

        pending.RemoveRange(0, done);
    }

    /// <summary>Takes every colour off at once, for when the mod is switched off or the player is gone.</summary>
    public static void ResetNow()
    {
        if (lit.Count == 0 && pending.Count == 0)
        {
            return;
        }

        ClearAll();
        MaterialMan? materials = MaterialMan.instance;
        foreach ((WearNTear piece, Color? _) in pending)
        {
            if (piece != null && materials != null)
            {
                materials.ResetValue(piece.gameObject, ShaderProps._EmissionColor);
                materials.ResetValue(piece.gameObject, ShaderProps._Color);
            }
        }

        pending.Clear();
    }

    private static void ClearAll()
    {
        scanning = false;
        scanList = null;
        pending.Clear();
        foreach (WearNTear piece in lit.Keys)
        {
            if (piece != null)
            {
                pending.Add((piece, null));
            }
        }

        lit.Clear();
        nextPass = 0f;
        active = false;
    }

    /// <summary>The colour WearNTear.Highlight uses: blue on the ground, red to green by support.</summary>
    private static Color ColorFor(float value)
    {
        if (value < 0f)
        {
            return new Color(0.6f, 0.8f, 1f);
        }

        Color.RGBToHSV(Color.Lerp(new Color(1f, 0f, 0f), new Color(0f, 1f, 0f), value), out float h, out _, out _);
        return Color.HSVToRGB(h, Mathf.Lerp(1f, 0.5f, value), Mathf.Lerp(1.2f, 0.9f, value));
    }

    private static bool Similar(Color a, Color b) =>
        Mathf.Abs(a.r - b.r) + Mathf.Abs(a.g - b.g) + Mathf.Abs(a.b - b.b) < 0.03f;
}
