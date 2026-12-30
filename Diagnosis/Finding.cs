using System.Collections.Generic;
using HearthSense.Support;
using UnityEngine;

namespace HearthSense.Diagnosis;

/// <summary>One thing that stops a piece working: what is wrong, how to fix it, and which objects cause it.</summary>
internal sealed class Finding
{
    public Finding(string problem, string? fix = null)
    {
        Problem = problem;
        Fix = fix;
    }

    public string Problem { get; }
    public string? Fix { get; }
    public List<GameObject> Culprits { get; } = new();

    /// <summary>Why the held piece won't place: shown even when the other details are switched off.</summary>
    public bool Placement { get; set; }

    /// <summary>Set when the problem is about cover, so the cover rays are worth drawing.</summary>
    public CoverResult? Cover { get; set; }

    /// <summary>An arrow to draw for this problem, such as from a smothered fire up to the piece trapping its smoke.</summary>
    public (Vector3 from, Vector3 to)? Arrow { get; set; }

    public Finding Blame(GameObject? culprit)
    {
        if (culprit != null && !Culprits.Contains(culprit))
        {
            Culprits.Add(culprit);
        }

        return this;
    }

    public Finding Blame(IEnumerable<GameObject> culprits)
    {
        foreach (GameObject culprit in culprits)
        {
            Blame(culprit);
        }

        return this;
    }
}

/// <summary>Everything Hearth Sense found for the hovered object.</summary>
internal sealed class Report
{
    public Report(GameObject target) => Target = target;

    public GameObject Target { get; }
    public List<Finding> Findings { get; } = new();

    /// <summary>The cover measurement for this object, if it has one, even when cover is fine.</summary>
    public CoverResult? Cover { get; set; }

    /// <summary>Neutral lines shown above the problems, such as the support numbers.</summary>
    public List<string> Info { get; } = new();

    /// <summary>For build pieces: the pieces holding this one up, hovered piece first, and the weak link.</summary>
    public List<SupportNode>? Chain { get; set; }
    public SupportNode? WeakLink { get; set; }

    public Finding Add(string problem, string? fix = null)
    {
        var finding = new Finding(problem, fix);
        Findings.Add(finding);
        return finding;
    }
}
