using System.Collections.Generic;
using HearthSense.Support;
using HearthSense.Visuals;
using UnityEngine;

namespace HearthSense.Diagnosis;

/// <summary>Watches what the player hovers (or inspects) and keeps a fresh report for it.</summary>
internal static class Doctor
{
    // Same object: the text only holds slow things (fuel, honey, a countdown), so every 2 s; lateness is fine.
    private const float RescanInterval = 2f;
    private static bool urgent;
    private static float waitingSince = -1f;
    private static Vector3 lastGhostPosition;
    private static float lastScanTime;
    private static Quaternion lastGhostRotation;
    private static GameObject? lastHover;
    private static float nextScan;
    private static Report? current;
    private static string hoverText = "";
    private static bool visualsShown;
    private static GameObject? lookingAt;

    /// <summary>Lines to add under the vanilla hover text, or empty.</summary>
    public static string HoverText => hoverText;

    /// <summary>What the inspect key would pick up right now.</summary>
    public static GameObject? CurrentTarget => lookingAt != null ? lookingAt : null;

    public static Report? Current => current;

    /// <summary>Whether the full details are wanted now: switched on for good, sensing something, or visuals on hover.</summary>
    public static bool DetailsShown => HearthSense.alwaysShowDetails.Value || Inspector.Active || HearthSense.visualsOnHover.Value;

    public static void Tick()
    {
        Player? player = Player.m_localPlayer;
        if (!HearthSense.hoverEnabled.Value || player == null)
        {
            Clear();
            return;
        }

        // Idle: details off, nothing sensed, no hammer. Only remember what is in view, for the key press.
        if (!DetailsShown && !player.InPlaceMode())
        {
            lookingAt = player.GetHoverObject();
            lastHover = null;
            if (current != null || hoverText.Length > 0 || visualsShown)
            {
                current = null;
                hoverText = "";
                visualsShown = false;
                Highlighter.Show(null, 1f);
            }

            return;
        }

        GameObject? ghost = Placement.CheckableGhost(player);
        lookingAt = ghost != null ? ghost : LookingAt(player);

        GameObject? hover = lookingAt;
        if (Inspector.Active && !Inspector.Area)
        {
            // Unity's == also catches an inspected piece that has been destroyed since.
            if (Inspector.Target == null)
            {
                Inspector.Lost(player);
            }
            else
            {
                hover = Inspector.Target;
            }
        }

        bool showVisuals = Inspector.Active || HearthSense.visualsOnHover.Value;
        bool fading = Inspector.Active && Inspector.Alpha < 1f;
        // The placement ghost is rechecked as soon as it moves, and not at all while it sits still.
        bool ghostMoved = false;
        if (ghost != null && hover == ghost && Time.time - lastScanTime >= 0.2f)
        {
            ghostMoved = (ghost.transform.position - lastGhostPosition).sqrMagnitude > 0.0025f || ghost.transform.rotation != lastGhostRotation;
            if (ghostMoved)
            {
                lastGhostPosition = ghost.transform.position;
                lastGhostRotation = ghost.transform.rotation;
            }
        }

        // Something new to look at, a moved ghost or a key press goes now; the timed recheck waits for a quiet frame.
        bool due = hover != lastHover || ghostMoved || urgent ||
                   (Time.time >= nextScan && QuietFrames.Allow(ref waitingSince));
        if (!due)
        {
            if (fading && current != null)
            {
                Highlighter.Show(current, Inspector.Alpha);
            }

            return;
        }

        lastHover = hover;
        urgent = false;
        waitingSince = -1f;
        lastScanTime = Time.time;
        nextScan = Time.time + RescanInterval;
        // With the details off and nothing being sensed, nothing is diagnosed at all: only the placement reason.
        bool details = DetailsShown;
        current = details && hover != null ? Diagnose(hover, ghost, player) : null;
        current = Placement.AddStatus(current, player);
        if (current != null && Inspector.Active && !Inspector.Area && hover == Inspector.Target)
        {
            current.Info.Insert(0, Text.T("inspecting", Text.Name(current.Target), Mathf.CeilToInt(Inspector.SecondsLeft),
                Hotkeys.InspectKey.ToString()));
        }

        bool allText = HearthSense.alwaysShowDetails.Value || Inspector.Active;
        hoverText = current != null ? Text.Render(current, !allText) : "";
        if (showVisuals)
        {
            Highlighter.Show(current, Inspector.Active ? Inspector.Alpha : 1f);
            visualsShown = true;
        }
        else if (visualsShown)
        {
            Highlighter.Show(null, 1f);
            visualsShown = false;
        }
    }

    private static GameObject? LookingAt(Player player)
    {
        // With the hammer out the game clears the normal hover object and tracks the piece under the crosshair.
        GameObject? hover = player.GetHoverObject();
        Piece? piece = player.InPlaceMode() ? player.GetHoveringPiece() : null;
        if (hover == null && piece != null)
        {
            hover = piece.gameObject;
        }

        return hover;
    }

    private static Report? Diagnose(GameObject hover, GameObject? ghost, Player player)
    {
        if (hover == ghost)
        {
            return Placement.DiagnoseGhost(hover, player);
        }

        Report? report = Checks.Diagnose(hover, player);
        WearNTear? wnt = hover.GetComponentInParent<WearNTear>();
        if (report == null && wnt != null && WantsSupport(player))
        {
            report = SupportReport.Build(wnt, player);
        }

        if (wnt != null && wnt.GetComponent<Piece>() != null)
        {
            report = PieceChecks.Add(report, wnt, Inspector.Active && hover == Inspector.Target);
        }

        return report;
    }

    private static bool WantsSupport(Player player)
    {
        return HearthSense.supportOnHover.Value switch
        {
            SupportHoverMode.Off => false,
            SupportHoverMode.Always => true,
            _ => player.InPlaceMode() || Inspector.Active
        };
    }

    /// <summary>The objects Hearth Sense is colouring itself, so the area view leaves them alone.</summary>
    public static ICollection<GameObject> OwnHighlights => Highlighter.Owned;

    /// <summary>Background news (a smoke simulation finished): rescan on the next quiet frame.</summary>
    public static void Refresh() => nextScan = 0f;

    /// <summary>Forces a rescan on the next frame, used when a setting changes.</summary>
    public static void Invalidate()
    {
        nextScan = 0f;
        urgent = true;
        lastHover = null;
        if (!HearthSense.modEnabled.Value || !HearthSense.hoverEnabled.Value)
        {
            Clear();
        }
    }

    public static void Clear()
    {
        if (current == null && hoverText.Length == 0 && lastHover == null && !visualsShown)
        {
            return;
        }

        current = null;
        hoverText = "";
        lastHover = null;
        lookingAt = null;
        visualsShown = false;
        Highlighter.Show(null, 1f);
    }
}
