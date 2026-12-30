using System.Collections.Generic;
using HearthSense.Diagnosis;
using UnityEngine;

namespace HearthSense.SmokePath;

/// <summary>
/// Runs the vent's smoke the way the game does, puff by puff, ahead of time: a puff every m_interval unless the
/// vent's test sphere is occupied, each steering towards its own m_vel (straight up plus a small random sideways
/// drift) with the lift fading over its lifetime, getting lighter as it ages, sliding along pieces and shoving the
/// other puffs. Once the pile has had time to build up, a few tracer puffs are followed and their trails become the
/// arrows. If the vent stays blocked for 4 s the fire would go out (SmokeSpawner.IsBlocked).
/// </summary>
internal static class PuffSim
{
    private const float Step = 0.1f;
    private const int Tracers = 5;
    private const float BlockedSeconds = 4f; // SmokeSpawner.m_blockedMinTime

    private sealed class Puff
    {
        public Vector3 Position;
        public Vector3 Velocity;
        public Vector3 Target;
        public float Age;
        public float Fade = -1f;
        public int Tracer = -1;
        public float LastCeiling = -100f;
    }

    public sealed class Result
    {
        public readonly List<SmokePathResult> Paths = new();
        public bool Smothers;
    }

    /// <summary>
    /// The simulation as small slices: each MoveNext does a few puffs' worth of work, so the caller can stop when
    /// its time for the frame is up and carry on next frame. Fills <paramref name="result"/> when it finishes.
    /// </summary>
    public static IEnumerable<bool> Steps(SmokeSpawner spawner, int puffBudget, Result result)
    {
        const int PuffsPerSlice = 12;
        SmokeSim.PuffSettings settings = SmokeSim.Settings(spawner.m_smokePrefab);
        int mask = SmokeSim.Mask();
        Vector3 vent = spawner.transform.position;
        float radius = settings.Radius;
        float lifetime = settings.Ttl + settings.Fade;
        float warmUp = lifetime * 1.5f;
        float tracerGap = Mathf.Max(spawner.m_interval, lifetime / Tracers);
        float total = warmUp + tracerGap * Tracers + lifetime;
        float reach = spawner.m_testRadius + radius;
        int smokeLayer = LayerMask.NameToLayer("smoke");
        bool puffsBlockVent = smokeLayer < 0 || (spawner.m_testMask.value & (1 << smokeLayer)) != 0;
        var random = new System.Random(spawner.GetInstanceID());

        var puffs = new List<Puff>();
        var trails = new SmokePathResult[Tracers];
        var lastPoints = new Vector3[Tracers];
        int nextTracer = 0;
        float spawnTimer = 0f;
        float lastSpawn = 0f;

        for (float time = 0f; time < total; time += Step)
        {
            if (spawner == null)
            {
                yield break;
            }

            // SmokeSpawner.Spawn: only when nothing sits in the test sphere at the vent.
            spawnTimer += Step;
            if (spawnTimer > spawner.m_interval)
            {
                spawnTimer = 0f;
                if (!puffsBlockVent || !Blocked(puffs, vent, reach))
                {
                    if (puffs.Count >= puffBudget)
                    {
                        FadeOldest(puffs);
                    }

                    Puff puff = Spawn(spawner, settings, vent, random);
                    if (time >= warmUp + nextTracer * tracerGap && nextTracer < Tracers)
                    {
                        puff.Tracer = nextTracer;
                        trails[nextTracer] = new SmokePathResult();
                        trails[nextTracer].Points.Add(puff.Position);
                        lastPoints[nextTracer] = puff.Position;
                        nextTracer++;
                    }

                    puffs.Add(puff);
                    lastSpawn = time;
                }
            }

            if (time - lastSpawn > BlockedSeconds)
            {
                result.Smothers = true;
            }

            Collide(puffs, radius, settings.Ttl, mask);
            yield return false;

            int slice = 0;
            for (int i = puffs.Count - 1; i >= 0; i--)
            {
                if (++slice % PuffsPerSlice == 0)
                {
                    yield return false;
                    if (spawner == null)
                    {
                        yield break;
                    }
                }

                Puff puff = puffs[i];
                puff.Age += Step;
                if (puff.Age > settings.Ttl && puff.Fade < 0f)
                {
                    puff.Fade = 0f;
                }

                // Smoke.CustomUpdate
                float lift = 1f - Mathf.Clamp01(puff.Age / settings.Ttl);
                Vector3 target = puff.Target;
                target.y *= lift;
                puff.Velocity += (target - puff.Velocity) * (settings.Force * Step);
                if (settings.Gravity)
                {
                    puff.Velocity += Physics.gravity * Step;
                }

                puff.Velocity *= 1f / (1f + settings.Drag * Step);

                if (SmokeSim.Move(ref puff.Position, ref puff.Velocity, Step, radius, mask, out RaycastHit ceiling,
                        settings.Friction, settings.MaxFrictionLoss))
                {
                    puff.LastCeiling = puff.Age;
                    if (puff.Tracer >= 0)
                    {
                        trails[puff.Tracer].Ceiling = Culprit.Of(ceiling.collider);
                        trails[puff.Tracer].CeilingPoint = ceiling.point;
                    }
                }

                if (puff.Tracer >= 0 && (puff.Position - lastPoints[puff.Tracer]).sqrMagnitude > 0.09f)
                {
                    trails[puff.Tracer].Points.Add(puff.Position);
                    lastPoints[puff.Tracer] = puff.Position;
                }

                if (puff.Fade >= 0f)
                {
                    puff.Fade += Step;
                    if (puff.Fade >= settings.Fade)
                    {
                        Finish(puff, trails, vent, settings);
                        puffs.RemoveAt(i);
                    }
                }
            }
        }

        foreach (Puff puff in puffs)
        {
            Finish(puff, trails, vent, settings);
        }

        foreach (SmokePathResult? trail in trails)
        {
            if (trail != null && trail.Points.Count > 1)
            {
                result.Paths.Add(trail);
            }
        }

        if (result.Paths.Count > 0)
        {
            SmokePathResult main = result.Paths[0];
            main.Smothers = result.Smothers;
            if (result.Smothers)
            {
                SmokeSim.BlameLid(main, vent, radius, mask);
                main.VentPoint = main.CeilingPoint;
            }
        }

        yield return true;
    }

    private static Puff Spawn(SmokeSpawner spawner, SmokeSim.PuffSettings settings, Vector3 vent, System.Random random)
    {
        Vector3 position = vent;
        if (spawner.m_spawnRadius > 0f)
        {
            double angle = random.NextDouble() * Mathf.PI * 2f;
            float distance = Mathf.Lerp(spawner.m_spawnRadius / 2f, spawner.m_spawnRadius, (float)random.NextDouble());
            position += new Vector3(Mathf.Cos((float)angle), 0f, Mathf.Sin((float)angle)) * distance;
        }

        // Smoke.Awake: m_vel = up + a random sideways push of m_randomVel.
        float heading = (float)(random.NextDouble() * 360.0);
        Vector3 target = settings.Velocity + Quaternion.Euler(0f, heading, 0f) * Vector3.forward * settings.RandomVel;
        return new Puff { Position = position, Target = target };
    }

    private static bool Blocked(List<Puff> puffs, Vector3 vent, float reach)
    {
        float reachSqr = reach * reach;
        foreach (Puff puff in puffs)
        {
            if ((puff.Position - vent).sqrMagnitude < reachSqr)
            {
                return true;
            }
        }

        return false;
    }

    private static void FadeOldest(List<Puff> puffs)
    {
        foreach (Puff puff in puffs)
        {
            if (puff.Fade < 0f)
            {
                puff.Fade = 0f;
                return;
            }
        }
    }

    /// <summary>
    /// Puffs are rigidbodies whose mass falls to nothing as they age, so young heavy puffs push old light ones out
    /// of the way. Overlaps are split by mass and the closing speed is shared, like a soft inelastic hit.
    /// </summary>
    private static void Collide(List<Puff> puffs, float radius, float ttl, int mask)
    {
        float diameter = radius * 2f;
        float diameterSqr = diameter * diameter;
        for (int a = 0; a < puffs.Count - 1; a++)
        {
            Puff first = puffs[a];
            for (int b = a + 1; b < puffs.Count; b++)
            {
                Puff second = puffs[b];
                Vector3 offset = second.Position - first.Position;
                float distanceSqr = offset.sqrMagnitude;
                if (distanceSqr >= diameterSqr)
                {
                    continue;
                }

                float distance = Mathf.Sqrt(distanceSqr);
                Vector3 normal = distance > 1e-4f ? offset / distance : Vector3.up;
                float massA = Mass(first, ttl);
                float massB = Mass(second, ttl);
                float share = massA + massB;

                // Unity limits how fast overlapping rigidbodies are pushed apart (maxDepenetrationVelocity = 1).
                float push = Mathf.Min(diameter - distance, Step);
                // Swept, so a crowd of puffs can't shove one through a roof plank.
                SmokeSim.Displace(ref first.Position, -normal * (push * massB / share), radius, mask);
                SmokeSim.Displace(ref second.Position, normal * (push * massA / share), radius, mask);

                float closing = Vector3.Dot(second.Velocity - first.Velocity, normal);
                if (closing < 0f)
                {
                    first.Velocity += normal * (closing * massB / share);
                    second.Velocity -= normal * (closing * massA / share);
                }
            }
        }
    }

    // Smoke.CustomUpdate sets mass = (1 - age / ttl)^2.
    private static float Mass(Puff puff, float ttl)
    {
        float life = 1f - Mathf.Clamp01(puff.Age / ttl);
        return Mathf.Max(0.02f, life * life);
    }

    private static void Finish(Puff puff, SmokePathResult?[] trails, Vector3 vent, SmokeSim.PuffSettings settings)
    {
        if (puff.Tracer < 0 || trails[puff.Tracer] is not { } trail)
        {
            return;
        }

        if (trail.Points[trail.Points.Count - 1] != puff.Position)
        {
            trail.Points.Add(puff.Position);
        }

        float age = puff.Age + Mathf.Max(0f, puff.Fade);
        SmokeSim.Classify(trail, puff.Position, vent, age - puff.LastCeiling < settings.Fade + 2f);
        puff.Tracer = -1;
    }
}
