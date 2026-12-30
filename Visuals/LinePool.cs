using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace HearthSense.Visuals;

/// <summary>Reuses LineRenderers frame to frame: Begin, Get as many as needed, End hides the rest.</summary>
internal sealed class LinePool
{
    private readonly string name;
    private readonly int capVertices;
    private readonly List<LineRenderer> lines = new();
    private GameObject? root;
    private Material? material;
    private int used;

    public LinePool(string name, int capVertices = 2)
    {
        this.name = name;
        this.capVertices = capVertices;
    }

    /// <summary>A plain unlit material for lines, or null if the game doesn't have the shader.</summary>
    public static Material? CreateMaterial() => Shader.Find("Sprites/Default") is { } shader ? new Material(shader) : null;

    /// <summary>Multiplies the alpha of every line handed out, for fading out.</summary>
    public float Alpha = 1f;

    public void Begin() => used = 0;

    public LineRenderer? Get(int points, float width, Color start, Color end)
    {
        if (root == null)
        {
            root = new GameObject(name);
            Object.DontDestroyOnLoad(root);
            lines.Clear();
            used = 0;
        }

        material ??= CreateMaterial();
        if (material == null)
        {
            return null;
        }

        if (used >= lines.Count)
        {
            var obj = new GameObject("line");
            obj.transform.SetParent(root.transform, false);
            LineRenderer created = obj.AddComponent<LineRenderer>();
            created.useWorldSpace = true;
            created.material = material;
            created.shadowCastingMode = ShadowCastingMode.Off;
            created.receiveShadows = false;
            created.numCapVertices = capVertices;
            lines.Add(created);
        }

        LineRenderer line = lines[used++];
        line.positionCount = points;
        line.widthMultiplier = width;
        start.a *= Alpha;
        end.a *= Alpha;
        line.startColor = start;
        line.endColor = end;
        if (!line.gameObject.activeSelf)
        {
            line.gameObject.SetActive(true);
        }

        return line;
    }

    public void End()
    {
        for (int i = used; i < lines.Count; i++)
        {
            if (lines[i] != null && lines[i].gameObject.activeSelf)
            {
                lines[i].gameObject.SetActive(false);
            }
        }
    }

    public void Clear()
    {
        Begin();
        End();
    }
}
