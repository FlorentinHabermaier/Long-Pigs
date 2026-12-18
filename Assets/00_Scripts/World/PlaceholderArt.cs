using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The few runtime-generated looks that have no model yet: the belt placement ghosts and the crate fallback of
/// <see cref="BeltItem"/>. Tinted URP Lit materials (cached per colour, never saved) and collider-free cubes.
/// </summary>
public static class PlaceholderArt
{
    // ------------------------------------------------------------------ palette

    public static readonly Color BeltArrow  = new Color(0.86f, 0.74f, 0.36f);
    public static readonly Color GhostOk    = new Color(0.47f, 0.72f, 0.62f);
    public static readonly Color GhostBad   = new Color(0.86f, 0.38f, 0.36f);
    public static readonly Color GhostReuse = new Color(0.55f, 0.64f, 0.78f);
    public static readonly Color CrateWood  = new Color(0.62f, 0.56f, 0.47f);

    /// <summary>Lid colour of a crate of the given product (Meat pink, Mince rose, Fillet cream, Sausage brown).</summary>
    public static Color ProductColor(ResourceType type)
    {
        switch (type)
        {
            case ResourceType.Meat: return new Color(0.80f, 0.42f, 0.45f);
            case ResourceType.Mince: return new Color(0.88f, 0.58f, 0.60f);
            case ResourceType.Fillet: return new Color(0.93f, 0.85f, 0.74f);
            case ResourceType.Sausage: return new Color(0.62f, 0.38f, 0.33f);
            default: return new Color(0.70f, 0.72f, 0.75f);
        }
    }

    // ------------------------------------------------------------------ state

    private static readonly Dictionary<Color, Material> materialCache = new Dictionary<Color, Material>();
    private static Mesh cubeMesh;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        materialCache.Clear();
        cubeMesh = null;
    }

    private static Mesh CubeMesh
    {
        get
        {
            if (cubeMesh != null) return cubeMesh;
            GameObject tmp = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cubeMesh = tmp.GetComponent<MeshFilter>().sharedMesh; // built-in mesh, shared
            Object.DestroyImmediate(tmp);
            return cubeMesh;
        }
    }

    /// <summary>A tinted, matte URP Lit material (cached per colour; the scene's FloorTest keeps URP Lit in builds).</summary>
    public static Material Lit(Color color)
    {
        if (materialCache.TryGetValue(color, out Material cached) && cached != null) return cached;
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) shader = Shader.Find("Sprites/Default");
        var m = new Material(shader) { name = "LP_Lit_" + ColorUtility.ToHtmlStringRGB(color), hideFlags = HideFlags.DontSave };
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", color);
        if (m.HasProperty("_Color")) m.SetColor("_Color", color);
        if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.08f);
        m.enableInstancing = true;
        materialCache[color] = m;
        return m;
    }

    /// <summary>A collider-free cube renderer centred at localCenter.</summary>
    public static GameObject Box(Transform parent, string name, Vector3 localCenter, Vector3 size, Material material,
                                 Vector3? euler = null)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localCenter;
        go.transform.localRotation = euler.HasValue ? Quaternion.Euler(euler.Value) : Quaternion.identity;
        go.transform.localScale = size;
        go.AddComponent<MeshFilter>().sharedMesh = CubeMesh;
        go.AddComponent<MeshRenderer>().sharedMaterial = material;
        return go;
    }
}
