using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HearthSense.Visuals;
using UnityEngine;

namespace HearthSense.SmokePath;

/// <summary>
/// Draws where the smoke from nearby fires and smelters will go, with arrows that flow along the path. Paths
/// that leave the building are green, smoke that thins out under a high roof is yellow, and smoke that gets
/// trapped against a ceiling is red, with an arrow at the piece holding it down. Paths are worked out again
/// after a piece near the vent is built or removed, so the arrows find their way out as you open the roof.
/// </summary>
internal static class SmokeView
{
    private const float Repredict = 5f; // re-pick the vents to show when you have moved, or every 5 s for fires lit or put out
    private const float ArrowSpacing = 0.9f;
    private const float ArrowSpeed = 0.8f;
    private const int ExitTailPoints = 5; // about 1.5 m past the exit

    private static readonly LinePool pool = new("HearthSense_SmokePaths");
    private static readonly List<(SmokeSpawner spawner, List<SmokePathResult> paths)> predictions = new();
    private static readonly List<SmokeSpawner> stale = new();
    private static readonly Dictionary<SmokeSpawner, bool> rainCache = new();
    private static readonly List<SmokeSpawner> wanted = new();
    private static readonly Dictionary<SmokeSpawner, Entry> entries = new();

    public static bool Listening => entries.Count > 0;
    private static readonly System.Diagnostics.Stopwatch pumpWatch = new();
    private static Job? job;
    private static float nextPredict;
    private const float RequestKeep = 3f;
    private const float PuffNeighbourhood = 10f;

    /// <summary>What Hearth Sense knows about one vent: the pieces around it and its last finished simulation.</summary>
    private sealed class Entry
    {
        public int Hash;
        public float HashTime = -100f;
        public int ResultHash;
        public PuffSim.Result? Result;
        public float Requested = -100f;

        /// <summary>A run that was set aside for a fire you asked about; picked up again instead of starting over.</summary>
        public Job? Paused;
    }

    /// <summary>A simulation in progress, advanced a slice at a time.</summary>
    private sealed class Job
    {
        public SmokeSpawner Spawner = null!;
        public int Hash;
        public IEnumerator<bool> Steps = null!;
        public PuffSim.Result Result = null!;
    }

    /// <summary>Full puff simulation while inspecting the area or one fire.</summary>
    private static bool Inspecting => HearthSense.smokeView.Value && Diagnosis.Inspector.Active &&
                                      (Diagnosis.Inspector.Area || Diagnosis.Inspector.Spawner != null);

    public static bool Active(Player player) =>
        Inspecting || (HearthSense.smokeWithHammer.Value && player.InPlaceMode());

    private static float burstUntil;
    private static Vector3 lastCenter;
    private static bool wasPlacing;
    private const float BurstSeconds = 4f;
    private const double BurstBudgetMs = 2.2; // a step can overrun by ~0.5 ms; keeps the burst under 3 ms a frame

    /// <summary>
    /// Called when the player asks for smoke paths (inspect key, hammer out): the nearest or inspected fire is
    /// worked out right away with a bigger time slice for a moment, instead of waiting in the background queue.
    /// </summary>
    public static void Kick()
    {
        burstUntil = Time.time + BurstSeconds;
        nextPredict = 0f;
        kicked = true;
    }

    private static bool kicked;
    private static float lastRequested = -100f;
    private static float findWaiting = -1f;
    private static float hashWaiting = -1f;

    public static void Tick(Player player)
    {
        bool placing = player.InPlaceMode();
        if (placing && !wasPlacing && HearthSense.smokeWithHammer.Value)
        {
            Kick();
        }

        wasPlacing = placing;
        bool active = Active(player);
        // Idle: no paths shown, none being worked out, no hover asking for one.
        if (!active && job == null && wanted.Count == 0 && predictions.Count == 0 && Time.time - lastRequested >= RequestKeep)
        {
            return;
        }

        Vector3 here = Diagnosis.Inspector.Center(player);
        bool findDue = active && (Time.time >= nextPredict || (here - lastCenter).sqrMagnitude > 4f);
        if (findDue && (kicked || QuietFrames.Allow(ref findWaiting)))
        {
            kicked = false;
            nextPredict = Time.time + Repredict;
            lastCenter = here;
            FindVents(here, HearthSense.smokeRadius.Value);
        }

        // During a burst, fingerprint the first vent straight away so its simulation can start this frame.
        // Only while the paths are shown: once they are put away the list below is emptied, and a run in progress
        // carries on in the background instead.
        bool burst = active && Time.time < burstUntil && wanted.Count > 0 && wanted[0] != null &&
                     entries.TryGetValue(wanted[0], out Entry first) && (first.Result == null || first.HashTime < 0f || first.ResultHash != first.Hash);
        if (burst && entries[wanted[0]].HashTime < 0f)
        {
            entries[wanted[0]].Hash = Surroundings(wanted[0].transform.position);
            entries[wanted[0]].HashTime = Time.time;
        }
        else if (!active && wanted.Count > 0)
        {
            wanted.Clear();
        }

        if (burst && job != null && job.Spawner != wanted[0])
        {
            // The fire you asked about goes first. The other run is kept and carries on later: throwing it away
            // meant a slow fire could be restarted on every key press and never finish.
            if (job.Spawner != null && entries.TryGetValue(job.Spawner, out Entry parked))
            {
                parked.Paused = job;
            }

            job = null;
        }

        // Background work waits for quiet frames; the fire you just asked about does not.
        if (burst)
        {
            Pump(BurstBudgetMs);
        }
        else
        {
            if (AnyDirty() && QuietFrames.Allow(ref hashWaiting))
            {
                RefreshOneHash();
            }

            if ((job != null || AnyWork()) && QuietFrames.IsFree)
            {
                QuietFrames.Claim();
                Pump(HearthSense.smokeSimBudget.Value);
            }
        }

        if (!active)
        {
            if (predictions.Count > 0)
            {
                predictions.Clear();
                pool.Clear();
            }

            return;
        }

        predictions.Clear();
        foreach (SmokeSpawner spawner in wanted)
        {
            if (spawner != null && entries.TryGetValue(spawner, out Entry entry) && entry.Result is { Paths.Count: > 0 } result)
            {
                predictions.Add((spawner, result.Paths));
            }
        }

        bool hammer = HearthSense.smokeWithHammer.Value && player.InPlaceMode();
        pool.Alpha = Inspecting && !hammer ? Diagnosis.Inspector.Alpha : 1f;
        Draw();
    }

    public static void Invalidate()
    {
        nextPredict = 0f;
        entries.Clear();
        finished.Clear();
        job = null;
    }

    /// <summary>
    /// Every finished run, by vent spot, smoke budget and surroundings. A vent that is forgotten and seen again,
    /// or whose surroundings go back to how they were (a fire relit, pieces loaded again), reuses its old run
    /// instead of simulating again.
    /// </summary>
    private static readonly Dictionary<long, PuffSim.Result> finished = new();

    private static long RunKey(SmokeSpawner spawner, int hash)
    {
        Vector3 at = spawner.transform.position;
        int spot = Mathf.RoundToInt(at.x * 20f);
        spot = unchecked(spot * 397 + Mathf.RoundToInt(at.y * 20f));
        spot = unchecked(spot * 397 + Mathf.RoundToInt(at.z * 20f));
        spot = unchecked(spot * 397 + PuffBudget(spawner));
        return ((long)spot << 32) ^ (uint)hash;
    }

    /// <summary>Takes a finished run from the store if there is one, so the vent needs no new simulation.</summary>
    private static bool Reused(SmokeSpawner spawner, Entry entry)
    {
        if (!finished.TryGetValue(RunKey(spawner, entry.Hash), out PuffSim.Result result))
        {
            return false;
        }

        entry.Result = result;
        entry.ResultHash = entry.Hash;
        entry.Paused = null;
        Diagnosis.Doctor.Refresh();
        return true;
    }

    /// <summary>
    /// The last finished puff simulation for a vent, or null while it is still being worked out. Asking also puts
    /// the vent in the queue, so hover text never does the heavy work itself.
    /// </summary>
    public static PuffSim.Result? PuffResult(SmokeSpawner spawner)
    {
        if (!entries.TryGetValue(spawner, out Entry entry))
        {
            entry = new Entry();
            entries[spawner] = entry;
        }

        entry.Requested = Time.time;
        lastRequested = Time.time;
        return entry.Result;
    }

    /// <summary>The vents to show, nearest first; inspecting one fire shows only that one.</summary>
    private static void FindVents(Vector3 center, float radius)
    {
        wanted.Clear();
        SmokeSpawner? focus = Inspecting && !Diagnosis.Inspector.Area ? Diagnosis.Inspector.Spawner : null;
        if (focus != null)
        {
            wanted.Add(focus);
        }
        else
        {
            // SmokeSpawner keeps its own list of live vents, far shorter than every piece in the world.
            float radiusSqr = radius * radius;
            foreach (IMonoUpdater updater in SmokeSpawner.Instances)
            {
                if (updater is SmokeSpawner spawner && spawner != null && (spawner.transform.position - center).sqrMagnitude <= radiusSqr &&
                    IsBaseVent(spawner) && !wanted.Contains(spawner))
                {
                    wanted.Add(spawner);
                }
            }

            wanted.Sort((x, y) => (x.transform.position - center).sqrMagnitude.CompareTo((y.transform.position - center).sqrMagnitude));
        }

        foreach (SmokeSpawner spawner in wanted)
        {
            if (!entries.ContainsKey(spawner))
            {
                entries[spawner] = new Entry();
            }
        }

        // Forget vents nobody has looked at for a while.
        stale.Clear();
        foreach (KeyValuePair<SmokeSpawner, Entry> pair in entries)
        {
            if (pair.Key == null || (!wanted.Contains(pair.Key) && Time.time - pair.Value.Requested > 60f))
            {
                stale.Add(pair.Key!);
            }
        }

        foreach (SmokeSpawner key in stale)
        {
            entries.Remove(key);
        }
    }

    private static bool Interesting(SmokeSpawner spawner, Entry entry) =>
        wanted.Contains(spawner) || Time.time - entry.Requested < RequestKeep;

    private static bool AnyDirty()
    {
        foreach (KeyValuePair<SmokeSpawner, Entry> pair in entries)
        {
            if (pair.Key != null && pair.Value.HashTime < 0f && Interesting(pair.Key, pair.Value))
            {
                return true;
            }
        }

        return false;
    }

    private static bool AnyWork()
    {
        foreach (KeyValuePair<SmokeSpawner, Entry> pair in entries)
        {
            if (pair.Key != null && NeedsRun(pair.Value) && Interesting(pair.Key, pair.Value))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>A piece appeared or disappeared here: vents close enough to be affected need a fresh look.</summary>
    public static void PiecesChanged(Bounds area)
    {
        if (entries.Count == 0)
        {
            return;
        }

        float reach = (PuffNeighbourhood + 1f) * (PuffNeighbourhood + 1f);
        foreach (KeyValuePair<SmokeSpawner, Entry> pair in entries)
        {
            if (pair.Key != null && area.SqrDistance(pair.Key.transform.position) <= reach)
            {
                pair.Value.HashTime = -1f;
            }
        }
    }

    /// <summary>Re-fingerprints the surroundings of one vent per frame, so building changes are noticed cheaply.</summary>
    private static void RefreshOneHash()
    {
        // Only vents near a piece that was built or removed get re-fingerprinted; nothing runs on a timer.
        foreach (KeyValuePair<SmokeSpawner, Entry> pair in entries)
        {
            if (pair.Key != null && pair.Value.HashTime < 0f && Interesting(pair.Key, pair.Value))
            {
                pair.Value.Hash = Surroundings(pair.Key.transform.position);
                pair.Value.HashTime = Time.time;
                return;
            }
        }
    }

    /// <summary>Advances the simulation queue for at most the configured milliseconds this frame.</summary>
    private static void Pump(double budget)
    {
        pumpWatch.Restart();
        if (job == null || job.Spawner == null)
        {
            job = null;
            Entry? pick = null;
            SmokeSpawner? pickSpawner = null;
            foreach (SmokeSpawner spawner in wanted)
            {
                if (spawner != null && entries.TryGetValue(spawner, out Entry entry) && NeedsRun(entry) && !Reused(spawner, entry))
                {
                    pick = entry;
                    pickSpawner = spawner;
                    break;
                }
            }

            if (pick == null)
            {
                foreach (KeyValuePair<SmokeSpawner, Entry> pair in entries)
                {
                    if (pair.Key != null && Time.time - pair.Value.Requested < RequestKeep && NeedsRun(pair.Value) && !Reused(pair.Key, pair.Value))
                    {
                        pick = pair.Value;
                        pickSpawner = pair.Key;
                        break;
                    }
                }
            }

            if (pick == null || pickSpawner == null)
            {
                return;
            }

            Job? paused = pick.Paused;
            pick.Paused = null;
            if (paused != null && paused.Hash == pick.Hash)
            {
                job = paused;
            }
            else
            {
                job = StartRun(pickSpawner, pick);
            }
        }

        while (pumpWatch.Elapsed.TotalMilliseconds < budget)
        {
            if (job.Spawner == null)
            {
                job = null;
                return;
            }

            if (!job.Steps.MoveNext() || job.Steps.Current)
            {
                if (entries.TryGetValue(job.Spawner, out Entry entry))
                {
                    entry.Result = job.Result;
                    entry.ResultHash = job.Hash;
                }

                if (finished.Count >= 512)
                {
                    finished.Clear();
                }

                finished[RunKey(job.Spawner, job.Hash)] = job.Result;

                job = null;
                Diagnosis.Doctor.Refresh();
                return;
            }
        }
    }

    /// <summary>A fresh simulation for a vent. Its own method so a profiler can count how often runs start.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Job StartRun(SmokeSpawner spawner, Entry entry)
    {
        var result = new PuffSim.Result();
        return new Job
        {
            Spawner = spawner, Hash = entry.Hash, Result = result,
            Steps = PuffSim.Steps(spawner, PuffBudget(spawner), result).GetEnumerator()
        };
    }

    private static bool NeedsRun(Entry entry) => entry.HashTime > 0f && (entry.Result == null || entry.ResultHash != entry.Hash);

    /// <summary>
    /// The game caps smoke for everything at once, so a vent gets its share of the cap among the vents around it.
    /// Counted around the vent itself, so the result doesn't depend on where you stand or what you inspect.
    /// </summary>
    private static int PuffBudget(SmokeSpawner spawner)
    {
        float radius = HearthSense.smokeRadius.Value;
        float radiusSqr = radius * radius;
        int vents = 0;
        foreach (IMonoUpdater updater in SmokeSpawner.Instances)
        {
            if (updater is SmokeSpawner other && other != null && (other.transform.position - spawner.transform.position).sqrMagnitude <= radiusSqr)
            {
                vents++;
            }
        }

        return Mathf.Max(10, SmokeSpawner.m_maxGlobalSmoke / Mathf.Max(1, vents));
    }

    private static readonly Dictionary<SmokeSpawner, bool> baseVent = new();

    /// <summary>Only fires and smelters, not smoke from dungeons or locations.</summary>
    private static bool IsBaseVent(SmokeSpawner spawner)
    {
        if (!baseVent.TryGetValue(spawner, out bool yes))
        {
            yes = spawner.GetComponentInParent<Fireplace>() != null || spawner.GetComponentInParent<Smelter>() != null;
            if (baseVent.Count > 512)
            {
                baseVent.Clear();
            }

            baseVent[spawner] = yes;
        }

        return yes;
    }

    /// <summary>A fingerprint of the pieces around a vent, so the simulation reruns only after building changes.</summary>
    private static int Surroundings(Vector3 position)
    {
        // A physics query only touches what is near, unlike walking every piece in the world.
        int count = Physics.OverlapSphereNonAlloc(position, PuffNeighbourhood, hashColliders, PieceMask(), QueryTriggerInteraction.Ignore);
        int hash = count;
        for (int i = 0; i < count; i++)
        {
            // By where the pieces stand, not by object id: a piece that is unloaded and loaded again, or rebuilt in
            // the same spot, gets a new id but changes nothing for the smoke. The piece's own root is used, so a door
            // swinging open (a child that turns) doesn't count as a change either.
            Transform part = hashColliders[i].transform;
            Transform root = part.root;
            Vector3 at = root.position;
            Vector3 turn = root.eulerAngles;
            Vector3 local = part == root ? Vector3.zero : root.InverseTransformPoint(part.position);
            int one = Mathf.RoundToInt(at.x * 20f);
            one = unchecked(one * 397 + Mathf.RoundToInt(at.y * 20f));
            one = unchecked(one * 397 + Mathf.RoundToInt(at.z * 20f));
            one = unchecked(one * 397 + Mathf.RoundToInt(turn.y) % 360);
            one = unchecked(one * 397 + Mathf.RoundToInt(local.x * 20f));
            one = unchecked(one * 397 + Mathf.RoundToInt(local.y * 20f));
            one = unchecked(one * 397 + Mathf.RoundToInt(local.z * 20f));
            // Order-independent, since the query order shifts when pieces change.
            hash = unchecked(hash + one * 486187739);
        }

        return hash;
    }

    private static readonly Collider[] hashColliders = new Collider[2048];
    private static int pieceMask;

    private static int PieceMask() => pieceMask != 0 ? pieceMask : pieceMask = LayerMask.GetMask("piece", "piece_nonsolid");

    private static void Draw()
    {
        pool.Begin();
        Camera? camera = Utils.GetMainCamera();
        Vector3 view = camera != null ? camera.transform.forward : Vector3.forward;
        foreach ((SmokeSpawner spawner, List<SmokePathResult> paths) in predictions)
        {
            if (spawner == null)
            {
                continue;
            }

            bool rainSensitive = RainPutsOut(spawner);
            for (int i = 0; i < paths.Count; i++)
            {
                DrawPath(paths[i], paths[0], view, i == 0, rainSensitive);
            }

            SmokePathResult main = paths[0];
            if (main.Smothers)
            {
                DrawVentHint(main, spawner.transform.position, view);
            }
        }

        pool.End();
    }

    /// <summary>Only fires that Fireplace.CheckWet can put out care about a hole straight above them.</summary>
    private static bool RainPutsOut(SmokeSpawner spawner)
    {
        if (rainCache.TryGetValue(spawner, out bool cached))
        {
            return cached;
        }

        if (rainCache.Count > 256)
        {
            rainCache.Clear();
        }

        return rainCache[spawner] = RainPutsOutUncached(spawner);
    }

    private static bool RainPutsOutUncached(SmokeSpawner spawner)
    {
        Fireplace? fire = spawner.GetComponentInParent<Fireplace>();
        return fire != null && !fire.m_disableCoverCheck && fire.m_enabledObjectLow != null && fire.m_enabledObjectHigh != null;
    }

    // Only smoke that would pile down onto the fire is red; trapped but harmless smoke counts as thinning out.
    private static Color ColorFor(SmokePathResult path, SmokePathResult main, bool rainSensitive) => path.Outcome switch
    {
        SmokeOutcome.Escapes when path.RainExposed && rainSensitive => HearthSense.smokeStallColor.Value,
        SmokeOutcome.Escapes => HearthSense.smokeClearColor.Value,
        SmokeOutcome.Trapped when main.Smothers => HearthSense.smokeTrappedColor.Value,
        _ => HearthSense.smokeStallColor.Value
    };

    private static void DrawPath(SmokePathResult path, SmokePathResult mainPath, Vector3 view, bool main, bool rainSensitive)
    {
        if (path.Points.Count < 2)
        {
            return;
        }

        Color color = ColorFor(path, mainPath, rainSensitive);
        Color faint = new(color.r, color.g, color.b, color.a * (main ? 0.45f : 0.2f));

        // Once the smoke is out of the building, only a short tail is drawn, ending at a ring on the exit.
        int count = path.Points.Count;
        if (path.ExitIndex >= 0)
        {
            count = Mathf.Min(count, path.ExitIndex + ExitTailPoints + 1);
        }

        if (count < 2)
        {
            return;
        }

        Color tail = new(faint.r, faint.g, faint.b, path.ExitIndex >= 0 ? 0f : faint.a);
        LineRenderer? line = pool.Get(count, main ? 0.03f : 0.015f, faint, tail);
        if (line == null)
        {
            return;
        }

        for (int i = 0; i < count; i++)
        {
            line.SetPosition(i, path.Points[i]);
        }

        if (path.ExitIndex >= 0)
        {
            DrawExitRing(path.Points[path.ExitIndex], ExitNormal(path), main ? 0.3f : 0.18f, new Color(color.r, color.g, color.b, color.a * (main ? 1f : 0.5f)));
        }

        if (!main && !HearthSense.smokeAllArrows.Value)
        {
            return;
        }

        // Arrowheads that travel along the path, so it reads as moving smoke.
        float total = 0f;
        if (lengthBuffer.Length < count)
        {
            lengthBuffer = new float[Mathf.NextPowerOfTwo(count)];
        }

        float[] lengths = lengthBuffer;
        lengths[0] = 0f;
        for (int i = 1; i < count; i++)
        {
            total += Vector3.Distance(path.Points[i - 1], path.Points[i]);
            lengths[i] = total;
        }

        float phase = Time.time * ArrowSpeed % ArrowSpacing;
        int segment = 1;
        for (float at = phase; at < total; at += ArrowSpacing)
        {
            while (segment < count - 1 && lengths[segment] < at)
            {
                segment++;
            }

            float span = lengths[segment] - lengths[segment - 1];
            float t = span > 0f ? (at - lengths[segment - 1]) / span : 0f;
            Vector3 a = path.Points[segment - 1];
            Vector3 b = path.Points[segment];
            Vector3 tip = Vector3.Lerp(a, b, t);
            Vector3 direction = (b - a).normalized;
            float fade = Mathf.Clamp01(1f - at / Mathf.Max(total, 0.01f) * 0.6f);
            DrawArrowHead(tip, direction, view, main ? 0.18f : 0.12f, new Color(color.r, color.g, color.b, color.a * fade));
        }
    }

    /// <summary>
    /// Which way the smoke is heading as it leaves: straight up through a roof hole gives a ring lying flat, out
    /// sideways through a wall gap or under the eaves gives a ring standing upright, facing out.
    /// </summary>
    private static Vector3 ExitNormal(SmokePathResult path)
    {
        int from = Mathf.Max(0, path.ExitIndex - 2);
        int to = Mathf.Min(path.Points.Count - 1, path.ExitIndex + 1);
        Vector3 heading = path.Points[to] - path.Points[from];
        Vector3 flat = new(heading.x, 0f, heading.z);
        return heading.y >= flat.magnitude || flat.sqrMagnitude < 1e-4f ? Vector3.up : flat.normalized;
    }

    private static float[] lengthBuffer = new float[64];

    private static void DrawExitRing(Vector3 center, Vector3 normal, float radius, Color color)
    {
        const int segments = 16;
        LineRenderer? ring = pool.Get(segments + 1, 0.035f, color, color);
        if (ring == null)
        {
            return;
        }

        // Two axes across the ring's face.
        Vector3 u = Mathf.Abs(normal.y) > 0.9f ? Vector3.right : Vector3.up;
        Vector3 v = Vector3.Cross(normal, u).normalized;
        u = Vector3.Cross(v, normal).normalized;
        for (int i = 0; i <= segments; i++)
        {
            float angle = i * Mathf.PI * 2f / segments;
            ring.SetPosition(i, center + (u * Mathf.Cos(angle) + v * Mathf.Sin(angle)) * radius);
        }
    }

    private static void DrawArrowHead(Vector3 tip, Vector3 direction, Vector3 view, float size, Color color)
    {
        if (direction == Vector3.zero)
        {
            return;
        }

        Vector3 side = Vector3.Cross(direction, view);
        if (side.sqrMagnitude < 1e-4f)
        {
            side = Vector3.Cross(direction, Vector3.right);
        }

        side.Normalize();
        LineRenderer? head = pool.Get(3, 0.035f, color, color);
        if (head == null)
        {
            return;
        }

        head.SetPosition(0, tip - direction * size + side * size * 0.6f);
        head.SetPosition(1, tip);
        head.SetPosition(2, tip - direction * size - side * size * 0.6f);
    }

    /// <summary>A red arrow from the fire up to the piece holding its smoke down, with a pulsing ring on it.</summary>
    private static void DrawVentHint(SmokePathResult path, Vector3 vent, Vector3 view)
    {
        Color color = HearthSense.smokeTrappedColor.Value;
        Vector3 center = path.VentPoint;
        const int segments = 20;
        float pulse = 0.35f + Mathf.PingPong(Time.time * 0.4f, 0.15f);
        LineRenderer? ring = pool.Get(segments + 1, 0.04f, color, color);
        if (ring != null)
        {
            for (int i = 0; i <= segments; i++)
            {
                float angle = i * Mathf.PI * 2f / segments;
                ring.SetPosition(i, center + new Vector3(Mathf.Cos(angle), -0.05f, Mathf.Sin(angle)) * pulse);
            }
        }

        Vector3 top = center - Vector3.up * 0.08f;
        LineRenderer? shaft = pool.Get(2, 0.05f, color, color);
        if (shaft != null)
        {
            shaft.SetPosition(0, vent);
            shaft.SetPosition(1, top);
        }

        DrawArrowHead(top, (top - vent).normalized, view, 0.35f, color);
    }

    public static void Clear()
    {
        predictions.Clear();
        pool.Clear();
    }
}
