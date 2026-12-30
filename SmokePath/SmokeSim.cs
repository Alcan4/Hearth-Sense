using System.Collections.Generic;
using HearthSense.Diagnosis;
using UnityEngine;

namespace HearthSense.SmokePath;

internal enum SmokeOutcome
{
    /// <summary>Leaves the building: nothing above it when it thins out.</summary>
    Escapes,

    /// <summary>Ends pressed against a ceiling: puffs pile up here and work their way back down to the fire.</summary>
    Trapped,

    /// <summary>Runs out of lift in mid-air under a high roof. Fine unless the roof is low.</summary>
    Stalls
}

internal sealed class SmokePathResult
{
    public readonly List<Vector3> Points = new();
    public SmokeOutcome Outcome;
    public GameObject? Ceiling;
    public Vector3 CeilingPoint;
    public float HeightAboveVent;

    /// <summary>Trapped smoke piles up down to the vent and puts the fire out (SmokeSpawner.TestBlocked).</summary>
    public bool Smothers;

    /// <summary>Where the arrow points when the smoke smothers the fire: the lid holding it down.</summary>
    public Vector3 VentPoint;

    /// <summary>The smoke gets out, but through a hole that also lets rain straight onto the fire.</summary>
    public bool RainExposed;

    /// <summary>Index of the first point that is out from under the roof, or -1 if it never gets out.</summary>
    public int ExitIndex = -1;
}

/// <summary>
/// The physics of a single puff for <see cref="PuffSim"/>: its prefab values, how it slides along what it touches,
/// and where its finished path ended up.
/// </summary>
internal static class SmokeSim
{
    private const float Skin = 0.02f;
    private static int collisionMask = -1;

    internal struct PuffSettings
    {
        public Vector3 Velocity;
        public float Force;
        public float Ttl;
        public float Fade;
        public float Radius;
        public float RandomVel;
        public float Drag;
        public bool Gravity;

        /// <summary>Combined friction between a puff and a build piece (Unity's default material for pieces).</summary>
        public float Friction;

        /// <summary>How much of its sliding speed friction can take: all of it if the puff can't spin, else a rolling sphere keeps 5/7.</summary>
        public float MaxFrictionLoss;
    }

    private static readonly Dictionary<GameObject, PuffSettings> settingsCache = new();

    /// <summary>Decides where a finished path ended up: outside, against a ceiling, or thinned out in mid-air.</summary>
    internal static void Classify(SmokePathResult result, Vector3 position, Vector3 vent, bool endedOnCeiling)
    {
        result.HeightAboveVent = position.y - vent.y;
        bool underRoof = CoverProbe.IsUnderRoof(position, out GameObject? roof);
        if (!underRoof)
        {
            result.Outcome = SmokeOutcome.Escapes;
            for (int i = 0; i < result.Points.Count; i++)
            {
                if (!CoverProbe.IsUnderRoof(result.Points[i], out _))
                {
                    result.ExitIndex = i;
                    break;
                }
            }

            result.RainExposed = !CoverProbe.IsUnderRoof(vent + Vector3.up * 0.5f, out _);
        }
        else
        {
            result.Outcome = endedOnCeiling ? SmokeOutcome.Trapped : SmokeOutcome.Stalls;
            result.Ceiling ??= roof;
        }
    }

    /// <summary>
    /// Moves a puff by its velocity, sliding along anything it touches like the rigidbody would (with the contact
    /// friction PhysX applies), and drops the speed it had into those surfaces. Returns true when it pressed against a ceiling.
    /// </summary>
    internal static bool Move(ref Vector3 position, ref Vector3 velocity, float dt, float radius, int mask, out RaycastHit ceiling,
        float friction = 0f, float maxFrictionLoss = 1f)
    {
        ceiling = default;
        // A sphere cast ignores colliders it starts inside, so a puff already overlapping a thin roof plank
        // would pass straight through it. Push it back out first, the way the rigidbody would.
        Depenetrate(ref position, ref velocity, radius, mask);
        bool touchedCeiling = false;
        Vector3 move = velocity * dt;
        for (int bounce = 0; bounce < 3 && move.sqrMagnitude > 1e-8f; bounce++)
        {
            float distance = move.magnitude;
            Vector3 direction = move / distance;
            if (!Physics.SphereCast(position, radius, direction, out RaycastHit hit, distance + Skin, mask, QueryTriggerInteraction.Ignore))
            {
                position += move;
                break;
            }

            float travel = Mathf.Max(0f, hit.distance - Skin);
            position += direction * travel;
            Vector3 normal = hit.normal;
            if (normal.y < -0.3f)
            {
                touchedCeiling = true;
                ceiling = hit;
            }

            float into = Vector3.Dot(velocity, normal);
            if (into < 0f)
            {
                velocity -= normal * into;
                ApplyFriction(ref velocity, normal, -into, friction, maxFrictionLoss);
            }

            Vector3 remaining = direction * (distance - travel);
            float remainingInto = Vector3.Dot(remaining, normal);
            move = remainingInto < 0f ? remaining - normal * remainingInto : remaining;
        }

        return touchedCeiling;
    }

    /// <summary>
    /// Coulomb friction from one contact: the sliding speed drops by friction times the speed lost into the
    /// surface. A puff pressed up under a ceiling by its own lift is slowed this way as it slides along it.
    /// </summary>
    private static void ApplyFriction(ref Vector3 velocity, Vector3 normal, float pressed, float friction, float maxLoss)
    {
        if (friction <= 0f)
        {
            return;
        }

        Vector3 tangent = velocity - normal * Vector3.Dot(velocity, normal);
        float speed = tangent.magnitude;
        if (speed < 1e-5f)
        {
            return;
        }

        float loss = Mathf.Min(friction * pressed, speed * maxLoss);
        velocity -= tangent / speed * loss;
    }

    private static readonly Collider[] overlaps = new Collider[16];
    private static SphereCollider? probe;

    /// <summary>Moves a puff out of any solid it overlaps and drops its speed into that surface.</summary>
    private static void Depenetrate(ref Vector3 position, ref Vector3 velocity, float radius, int mask)
    {
        int count = Physics.OverlapSphereNonAlloc(position, radius, overlaps, mask, QueryTriggerInteraction.Ignore);
        if (count == 0)
        {
            return;
        }

        if (probe == null)
        {
            var obj = new GameObject("HearthSense_SmokeProbe");
            Object.DontDestroyOnLoad(obj);
            obj.SetActive(false);
            probe = obj.AddComponent<SphereCollider>();
        }

        probe.radius = radius;
        for (int i = 0; i < count; i++)
        {
            Collider other = overlaps[i];
            if (Physics.ComputePenetration(probe, position, Quaternion.identity, other, other.transform.position, other.transform.rotation,
                    out Vector3 direction, out float distance))
            {
                position += direction * (distance + Skin);
                float into = Vector3.Dot(velocity, direction);
                if (into < 0f)
                {
                    velocity -= direction * into;
                }
            }
        }
    }

    /// <summary>Shifts a puff by an offset without letting it pass through anything solid.</summary>
    internal static void Displace(ref Vector3 position, Vector3 offset, float radius, int mask)
    {
        Vector3 unit = offset;
        Move(ref position, ref unit, 1f, radius, mask, out _);
    }

    /// <summary>
    /// When the vent gets blocked, the smoke sitting on it is held down by whatever is closest above the fire,
    /// not by a roof far overhead (puffs thin out and fade long before they could pile down from there).
    /// </summary>
    internal static void BlameLid(SmokePathResult path, Vector3 vent, float radius, int mask)
    {
        if (Physics.SphereCast(vent, Mathf.Max(0.1f, radius * 0.5f), Vector3.up, out RaycastHit lid, 20f, mask, QueryTriggerInteraction.Ignore))
        {
            path.Ceiling = Culprit.Of(lid.collider);
            path.CeilingPoint = lid.point;
            path.HeightAboveVent = lid.point.y - vent.y;
        }
    }

    internal static PuffSettings Settings(GameObject? prefab)
    {
        if (prefab != null && settingsCache.TryGetValue(prefab, out PuffSettings cached))
        {
            return cached;
        }

        var settings = new PuffSettings
            { Velocity = Vector3.up, Force = 0.1f, Ttl = 10f, Fade = 3f, Radius = 0.4f, Friction = DefaultFriction, MaxFrictionLoss = 2f / 7f };
        if (prefab != null)
        {
            if (prefab.GetComponent<Smoke>() is { } smoke)
            {
                // Smoke.Awake always starts from Vector3.up and adds the random sideways part.
                settings.Velocity = Vector3.up;
                settings.Force = smoke.m_force;
                settings.Ttl = Mathf.Max(0.5f, smoke.m_ttl);
                settings.Fade = smoke.m_fadetime;
                settings.RandomVel = smoke.m_randomVel;
            }

            if (prefab.GetComponent<Rigidbody>() is { } body)
            {
                settings.Drag = Damping(body);
                settings.Gravity = body.useGravity;
                if ((body.constraints & RigidbodyConstraints.FreezeRotation) == RigidbodyConstraints.FreezeRotation)
                {
                    settings.MaxFrictionLoss = 1f;
                }
            }

            if (prefab.GetComponentInChildren<SphereCollider>() is { } sphere)
            {
                settings.Radius = sphere.radius * Mathf.Max(prefab.transform.localScale.x, 0.01f);
                settings.Friction = CombinedFriction(sphere);
            }

            settingsCache[prefab] = settings;
        }

        return settings;
    }

    // Build pieces have no physics material, so Unity uses its default: friction 0.6, combined by averaging.
    private const float DefaultFriction = 0.6f;

    /// <summary>
    /// The friction PhysX uses between the puff's collider and a piece. Read through reflection because the
    /// material type was renamed in Unity 6 (PhysicMaterial to PhysicsMaterial).
    /// </summary>
    private static float CombinedFriction(Collider collider)
    {
        try
        {
            object? material = collider.GetType().GetProperty("sharedMaterial")?.GetValue(collider, null);
            if (material == null)
            {
                return DefaultFriction;
            }

            float own = System.Convert.ToSingle(material.GetType().GetProperty("dynamicFriction")?.GetValue(material, null) ?? DefaultFriction);
            int combine = System.Convert.ToInt32(material.GetType().GetProperty("frictionCombine")?.GetValue(material, null) ?? 0);
            // Average = 0, Multiply = 1, Minimum = 2, Maximum = 3; the other side uses Average, so the puff's mode wins.
            return combine switch
            {
                1 => own * DefaultFriction,
                2 => Mathf.Min(own, DefaultFriction),
                3 => Mathf.Max(own, DefaultFriction),
                _ => (own + DefaultFriction) * 0.5f
            };
        }
        catch (System.Exception)
        {
            return DefaultFriction;
        }
    }

    /// <summary>Rigidbody drag was renamed linearDamping in Unity 6; read whichever this game has.</summary>
    private static float Damping(Rigidbody body)
    {
        foreach (string name in new[] { "linearDamping", "drag" })
        {
            System.Reflection.PropertyInfo? property = typeof(Rigidbody).GetProperty(name);
            if (property != null && property.GetValue(body) is float value)
            {
                return value;
            }
        }

        return 0f;
    }

    /// <summary>The solid layers a smoke puff actually collides with.</summary>
    internal static int Mask()
    {
        if (collisionMask != -1)
        {
            return collisionMask;
        }

        int solid = LayerMask.GetMask("Default", "static_solid", "Default_small", "piece", "terrain", "vehicle");
        int smokeLayer = LayerMask.NameToLayer("smoke");
        if (smokeLayer < 0)
        {
            return collisionMask = solid;
        }

        int mask = 0;
        for (int layer = 0; layer < 32; layer++)
        {
            if (!Physics.GetIgnoreLayerCollision(smokeLayer, layer))
            {
                mask |= 1 << layer;
            }
        }

        collisionMask = mask & solid;
        return collisionMask == 0 ? collisionMask = solid : collisionMask;
    }
}
