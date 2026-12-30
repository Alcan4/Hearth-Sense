using UnityEngine;

namespace HearthSense.Diagnosis;

/// <summary>
/// The single inspect key. Pressing it on something holds that object for a while and shows the visuals for its
/// cause (glow, cover rays, smoke paths, support colours), then fades them out. Pressing it with nothing in view
/// inspects the whole area around the player instead.
/// </summary>
internal static class Inspector
{
    private static GameObject? target;
    private static bool area;
    private static Vector3 areaCenter;
    private static float until;

    public static bool Active => Time.time < until;

    /// <summary>The object being inspected, or null in area mode or when nothing is inspected.</summary>
    public static GameObject? Target => Active && !area && target != null ? target : null;

    public static bool Area => Active && area;

    /// <summary>1 while showing, running down to 0 over the fade at the end.</summary>
    public static float Alpha
    {
        get
        {
            if (!Active)
            {
                return 0f;
            }

            float fade = HearthSense.fadeSeconds.Value;
            return fade <= 0.01f ? 1f : Mathf.Clamp01((until - Time.time) / fade);
        }
    }

    public static float SecondsLeft => Mathf.Max(0f, until - Time.time);

    public static Vector3 Center(Player player) =>
        Target is { } t ? t.transform.position : area ? areaCenter : player.transform.position;

    /// <summary>The smoke vent of the inspected fire or smelter, if any.</summary>
    public static SmokeSpawner? Spawner => Target != null && spawner != null ? spawner : null;

    private static SmokeSpawner? spawner;

    public static void Press(Player player, GameObject? hover)
    {
        if (Active && (hover == null || hover == target || area))
        {
            Stop();
            return;
        }

        target = hover;
        area = hover == null;
        spawner = hover != null
            ? hover.GetComponentInParent<Fireplace>()?.m_smokeSpawner ?? hover.GetComponentInParent<Smelter>()?.m_smokeSpawner
            : null;
        areaCenter = player.transform.position;
        until = Time.time + HearthSense.inspectSeconds.Value;
        Doctor.Invalidate();
        SmokePath.SmokeView.Kick();
        if (area)
        {
            player.Message(MessageHud.MessageType.TopLeft, Text.T("inspect_area", Mathf.RoundToInt(HearthSense.inspectSeconds.Value)));
        }
    }

    /// <summary>Called when the inspected object is destroyed or removed.</summary>
    public static void Lost(Player player)
    {
        Stop();
        player.Message(MessageHud.MessageType.TopLeft, Text.T("inspect_gone"));
    }

    public static void Stop()
    {
        if (until <= 0f)
        {
            return;
        }

        until = 0f;
        target = null;
        spawner = null;
        area = false;
        Doctor.Invalidate();
    }
}
