using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Code-only placeholder art for the Long Pigs prototype: primitive meshes, tinted URP Lit materials and small
/// procedural textures (grid floor, straw, stripes). Nothing here is saved as an asset (hideFlags DontSave) and
/// every object created through this class is destroyed again by <see cref="ReleaseAll"/> (the bootstrap calls it
/// when the Game scene unloads), so repeated restarts and play sessions do not leak materials or textures.
///
/// Palette: cozy farm colours pushed towards a cold grey-blue ("cozy surface, rotten core").
/// </summary>
public static class PlaceholderArt
{
    // ------------------------------------------------------------------ palette

    public static readonly Color Ground      = new Color(0.47f, 0.53f, 0.55f);
    public static readonly Color GroundLine  = new Color(0.39f, 0.44f, 0.47f);
    public static readonly Color Straw       = new Color(0.68f, 0.62f, 0.47f);
    public static readonly Color FenceWood   = new Color(0.58f, 0.60f, 0.62f);
    public static readonly Color PostWood    = new Color(0.42f, 0.44f, 0.47f);
    public static readonly Color Concrete    = new Color(0.56f, 0.59f, 0.62f);
    public static readonly Color Slate       = new Color(0.29f, 0.32f, 0.37f);
    public static readonly Color DarkOpening = new Color(0.16f, 0.16f, 0.19f);
    public static readonly Color BarnRed     = new Color(0.53f, 0.29f, 0.31f);
    public static readonly Color AwningPink  = new Color(0.86f, 0.60f, 0.64f);
    public static readonly Color SteelBlue   = new Color(0.37f, 0.45f, 0.55f);
    public static readonly Color SiloGrey    = new Color(0.67f, 0.70f, 0.73f);
    public static readonly Color Mustard     = new Color(0.71f, 0.61f, 0.37f);
    public static readonly Color RoofBrown   = new Color(0.42f, 0.35f, 0.32f);
    public static readonly Color Sack        = new Color(0.80f, 0.75f, 0.62f);
    public static readonly Color GrowMaxSack = new Color(0.56f, 0.80f, 0.47f);
    public static readonly Color Trough      = new Color(0.33f, 0.37f, 0.42f);
    public static readonly Color FeedMash    = new Color(0.50f, 0.42f, 0.33f);
    public static readonly Color Plaque      = new Color(0.20f, 0.22f, 0.26f);
    public static readonly Color PlaqueText  = new Color(0.94f, 0.91f, 0.83f);
    public static readonly Color Hazard      = new Color(0.86f, 0.74f, 0.36f);
    // Automation (conveyors, crates, shipping dock)
    public static readonly Color BeltRubber  = new Color(0.20f, 0.22f, 0.26f);
    public static readonly Color BeltFrame   = new Color(0.50f, 0.55f, 0.60f);
    public static readonly Color BeltSlat    = new Color(0.34f, 0.37f, 0.42f);
    public static readonly Color BeltArrow   = new Color(0.86f, 0.74f, 0.36f);
    public static readonly Color BeltBlocked = new Color(0.92f, 0.33f, 0.30f);
    public static readonly Color GhostOk     = new Color(0.47f, 0.72f, 0.62f);
    public static readonly Color GhostBad    = new Color(0.86f, 0.38f, 0.36f);
    public static readonly Color GhostReuse  = new Color(0.55f, 0.64f, 0.78f);
    public static readonly Color CrateWood   = new Color(0.62f, 0.56f, 0.47f);
    public static readonly Color DockBlue    = new Color(0.33f, 0.41f, 0.50f);
    public static readonly Color DockDeck    = new Color(0.45f, 0.43f, 0.41f);
    public static readonly Color TruckWhite  = new Color(0.86f, 0.87f, 0.88f);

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

    private static readonly List<Object> created = new List<Object>();
    private static readonly Dictionary<string, Material> materialCache = new Dictionary<string, Material>();
    private static Material sourceMaterial;
    private static Mesh cubeMesh, cylinderMesh;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        created.Clear();
        materialCache.Clear();
        sourceMaterial = null;
        cubeMesh = null;
        cylinderMesh = null;
    }

    /// <summary>
    /// Sets the material every tinted material is cloned from (ideally an existing URP Lit material that the scene
    /// already references, so the shader is guaranteed to be in builds).
    /// </summary>
    public static void Begin(Material source)
    {
        if (source != null) sourceMaterial = source;
        if (sourceMaterial == null)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null) shader = Shader.Find("Universal Render Pipeline/Simple Lit");
            if (shader == null) shader = Shader.Find("Standard");
            if (shader != null)
            {
                sourceMaterial = Track(new Material(shader) { name = "LP_Source" });
            }
        }
    }

    /// <summary>Destroys every mesh, material and texture this class created.</summary>
    public static void ReleaseAll()
    {
        for (int i = 0; i < created.Count; i++)
        {
            if (created[i] != null) Object.Destroy(created[i]);
        }
        created.Clear();
        materialCache.Clear();
        cubeMesh = null;
        cylinderMesh = null;
        // A source material that came from the scene is not ours to destroy; a generated one was in 'created'.
        sourceMaterial = null;
    }

    /// <summary>Registers a runtime object for cleanup and marks it DontSave.</summary>
    public static T Track<T>(T obj) where T : Object
    {
        if (obj == null) return null;
        obj.hideFlags |= HideFlags.DontSave;
        created.Add(obj);
        return obj;
    }

    // ------------------------------------------------------------------ meshes

    public static Mesh CubeMesh => cubeMesh != null ? cubeMesh : (cubeMesh = Harvest(PrimitiveType.Cube));
    public static Mesh CylinderMesh => cylinderMesh != null ? cylinderMesh : (cylinderMesh = Harvest(PrimitiveType.Cylinder));

    private static Mesh Harvest(PrimitiveType type)
    {
        GameObject tmp = GameObject.CreatePrimitive(type);
        Mesh mesh = tmp.GetComponent<MeshFilter>().sharedMesh;
        Object.DestroyImmediate(tmp);
        return mesh; // built-in mesh, shared, never destroyed by us
    }

    // ------------------------------------------------------------------ materials

    /// <summary>A tinted, matte clone of the source Lit material (cached per colour / texture).</summary>
    public static Material Lit(Color color, Texture texture = null, Vector2? tiling = null, float smoothness = 0.08f)
    {
        Vector2 t = tiling ?? Vector2.one;
        string key = ColorUtility.ToHtmlStringRGBA(color) + "|" + (texture != null ? System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(texture).ToString() : "-")
                     + "|" + t.x.ToString("0.###") + "x" + t.y.ToString("0.###") + "|" + smoothness.ToString("0.##");
        if (materialCache.TryGetValue(key, out Material cached) && cached != null) return cached;

        Begin(null);
        Material m = sourceMaterial != null ? new Material(sourceMaterial) : new Material(Shader.Find("Sprites/Default"));
        m.name = "LP_Lit_" + ColorUtility.ToHtmlStringRGB(color);
        SetColor(m, color);
        if (m.HasProperty("_BaseMap"))
        {
            m.SetTexture("_BaseMap", texture);
            m.SetTextureScale("_BaseMap", t);
        }
        if (m.HasProperty("_MainTex"))
        {
            m.SetTexture("_MainTex", texture);
            m.SetTextureScale("_MainTex", t);
        }
        if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smoothness);
        if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", smoothness);
        if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", 0f);
        m.enableInstancing = true;
        Track(m);
        materialCache[key] = m;
        return m;
    }

    private static void SetColor(Material m, Color c)
    {
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
        if (m.HasProperty("_Color")) m.SetColor("_Color", c);
    }

    // ------------------------------------------------------------------ textures

    /// <summary>One grid cell: flat ground with a thin darker border (tile it once per world unit).</summary>
    public static Texture2D GridTexture(Color fill, Color line, int size = 64, int lineWidth = 1)
    {
        var tex = NewTexture(size, size, "LP_Grid", FilterMode.Trilinear);
        var px = new Color32[size * size];
        var rng = new System.Random(7);
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                bool edge = x < lineWidth || y < lineWidth || x >= size - lineWidth || y >= size - lineWidth;
                Color c = edge ? line : fill;
                // Very faint mottling so the ground does not look like a flat UI colour.
                float n = (float)rng.NextDouble() * 0.03f - 0.015f;
                c = new Color(c.r + n, c.g + n, c.b + n, 1f);
                px[y * size + x] = c;
            }
        }
        tex.SetPixels32(px);
        tex.Apply(true, false);
        return tex;
    }

    /// <summary>Straw bedding: noisy warm strands, slightly dirty.</summary>
    public static Texture2D StrawTexture(int size = 32)
    {
        var tex = NewTexture(size, size, "LP_Straw", FilterMode.Point);
        var px = new Color32[size * size];
        var rng = new System.Random(11);
        for (int i = 0; i < px.Length; i++)
        {
            float v = 0.82f + (float)rng.NextDouble() * 0.30f;
            bool dirt = rng.NextDouble() < 0.05;
            Color c = dirt ? new Color(0.55f, 0.52f, 0.50f) : new Color(v, v * 0.94f, v * 0.78f);
            px[i] = c;
        }
        // A few diagonal strands.
        for (int s = 0; s < size / 2; s++)
        {
            int x0 = rng.Next(size), y0 = rng.Next(size), len = 3 + rng.Next(5);
            for (int k = 0; k < len; k++)
            {
                int x = (x0 + k) % size, y = (y0 + k / 2) % size;
                px[y * size + x] = new Color(1f, 0.95f, 0.75f);
            }
        }
        tex.SetPixels32(px);
        tex.Apply(true, false);
        return tex;
    }

    /// <summary>Vertical two-colour stripes (awnings, hazard strips, shutters).</summary>
    public static Texture2D StripeTexture(Color a, Color b, int stripes = 4, int size = 32)
    {
        var tex = NewTexture(size, size, "LP_Stripes", FilterMode.Point);
        var px = new Color32[size * size];
        int w = Mathf.Max(1, size / (stripes * 2));
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
                px[y * size + x] = ((x / w) % 2 == 0) ? a : b;
        tex.SetPixels32(px);
        tex.Apply(true, false);
        return tex;
    }

    private static Texture2D NewTexture(int w, int h, string name, FilterMode filter)
    {
        var tex = new Texture2D(w, h, TextureFormat.RGBA32, true)
        {
            name = name,
            filterMode = filter,
            wrapMode = TextureWrapMode.Repeat,
            anisoLevel = 4,
        };
        return Track(tex);
    }

    // ------------------------------------------------------------------ geometry helpers (no colliders)

    /// <summary>A collider-free cube renderer centred at localCenter.</summary>
    public static GameObject Box(Transform parent, string name, Vector3 localCenter, Vector3 size, Material material,
                                 Vector3? euler = null)
    {
        return MeshObject(parent, name, CubeMesh, localCenter, size, material, euler);
    }

    /// <summary>
    /// A collider-free cylinder renderer centred at localCenter. 'size' is the full diameter (x, z) and full height (y);
    /// Unity's cylinder mesh is 2 units tall, which is compensated here.
    /// </summary>
    public static GameObject Cylinder(Transform parent, string name, Vector3 localCenter, Vector3 size, Material material)
    {
        return MeshObject(parent, name, CylinderMesh, localCenter, new Vector3(size.x, size.y * 0.5f, size.z), material, null);
    }

    private static GameObject MeshObject(Transform parent, string name, Mesh mesh, Vector3 localCenter, Vector3 scale,
                                         Material material, Vector3? euler)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localCenter;
        go.transform.localRotation = euler.HasValue ? Quaternion.Euler(euler.Value) : Quaternion.identity;
        go.transform.localScale = scale;
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var r = go.AddComponent<MeshRenderer>();
        r.sharedMaterial = material;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
        r.receiveShadows = true;
        return go;
    }

    /// <summary>
    /// A simple gable roof made of two tilted slabs. width = along x (the ridge runs along z), depth along z.
    /// </summary>
    public static void GableRoof(Transform parent, Vector3 ridgeCenter, float width, float depth, float pitchDegrees,
                                 Material material, float thickness = 0.07f)
    {
        float half = width * 0.5f;
        float slab = half / Mathf.Cos(pitchDegrees * Mathf.Deg2Rad) + 0.06f;
        float drop = Mathf.Sin(pitchDegrees * Mathf.Deg2Rad) * slab * 0.5f;
        float run = Mathf.Cos(pitchDegrees * Mathf.Deg2Rad) * slab * 0.5f;
        Box(parent, "RoofL", ridgeCenter + new Vector3(-run, -drop, 0f), new Vector3(slab, thickness, depth), material,
            new Vector3(0f, 0f, pitchDegrees));
        Box(parent, "RoofR", ridgeCenter + new Vector3(run, -drop, 0f), new Vector3(slab, thickness, depth), material,
            new Vector3(0f, 0f, -pitchDegrees));
    }
}
