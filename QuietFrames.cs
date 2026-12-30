using UnityEngine;

namespace HearthSense;

/// <summary>
/// Puts Hearth Sense's timed background work on "quiet" frames: a frame that isn't noticeably slower than the
/// recent average, and where no other Hearth Sense check has started yet. Work that has waited 5 seconds runs anyway.
/// Things you asked for (pressing the key, looking at something new, moving a piece) never wait.
/// </summary>
internal static class QuietFrames
{
    private const float MaxWait = 5f;
    private const float SlowFactor = 1.25f;
    private static float average = 1f / 60f;
    private static int usedFrame = -1;
    private static bool quiet = true;

    /// <summary>Called once per frame before any checks.</summary>
    public static void BeginFrame()
    {
        float dt = Time.unscaledDeltaTime;
        quiet = dt <= average * SlowFactor;
        // A slow-moving average, so one hitch doesn't make the next frames look quiet.
        average = Mathf.Lerp(average, Mathf.Clamp(dt, 0.001f, 0.25f), 0.05f);
    }

    /// <summary>
    /// True when timed work may start now. <paramref name="waitingSince"/> is when this work first became due;
    /// pass a field set to -1 when idle, it is reset once the work is allowed.
    /// </summary>
    public static bool Allow(ref float waitingSince)
    {
        if (!HearthSense.quietFrames.Value)
        {
            waitingSince = -1f;
            return true;
        }

        if (waitingSince < 0f)
        {
            waitingSince = Time.time;
        }

        bool overdue = Time.time - waitingSince >= MaxWait;
        if (!overdue && (!quiet || usedFrame == Time.frameCount))
        {
            return false;
        }

        usedFrame = Time.frameCount;
        waitingSince = -1f;
        return true;
    }

    /// <summary>Whether this frame is still free for background work, without claiming it.</summary>
    public static bool IsFree => !HearthSense.quietFrames.Value || (quiet && usedFrame != Time.frameCount);

    /// <summary>Marks this frame as used by background work that doesn't go through Allow.</summary>
    public static void Claim() => usedFrame = Time.frameCount;
}
