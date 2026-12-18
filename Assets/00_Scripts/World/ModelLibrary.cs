using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Runtime loader for the few models that are still spawned from code (the long pigs and the belt crates) out of
/// <c>Assets/Resources/Models/&lt;id&gt;.fbx</c>: instantiated as a child named "Model" and fitted by their mesh bounds.
/// Buildings, conveyors, the floor and the name plaque are prefabs / scene objects and do not come through here.
/// Orientation and size fixes live in ONE place: <see cref="Tunes"/> below.
/// </summary>
public static class ModelLibrary
{
    // ------------------------------------------------------------------ per-asset table (fix orientation here)

    /// <summary>Per-asset correction applied after loading.</summary>
    public struct Tune
    {
        /// <summary>Extra rotation around Y (degrees). The Blender exports face Blender -Y, which arrives as Unity +Z
        /// (away from the camera); 180 turns the front to -Z (towards the camera). Set 0 if a model shows its back.</summary>
        public float yaw;
        /// <summary>Extra uniform scale on top of the automatic fit (1 = as fitted).</summary>
        public float scale;
        /// <summary>Share of the footprint the model may fill (0.97 = the modellers' 3 % margin).</summary>
        public float fill;

        public Tune(float yaw, float scale = 1f, float fill = 0.97f)
        {
            this.yaw = yaw;
            this.scale = scale;
            this.fill = fill;
        }
    }

    /// <summary>
    /// Orientation / scale table. Keys are model ids (file names) or "Props/&lt;part&gt;" for the parts of Props.fbx.
    /// LongPig is authored 0.79 x 0.57 x 1.00 m (front = Blender -Y, ground centre pivot).
    /// </summary>
    public static readonly Dictionary<string, Tune> Tunes = new Dictionary<string, Tune>
    {
        { "LongPig",            new Tune(180f) },
        { "Props/BeltCrate",    new Tune(0f) },
    };

    public static Tune TuneFor(string key) => Tunes.TryGetValue(key, out Tune t) ? t : new Tune(180f);

    /// <summary>The automatic fit keeps the authored size when the model already fits and is at most this much
    /// smaller than the footprint allows (so the modellers' exact proportions survive); otherwise it rescales.</summary>
    private const float KeepAuthoredSizeUpTo = 1.25f;

    // ------------------------------------------------------------------ loading

    private static readonly Dictionary<string, GameObject> cache = new Dictionary<string, GameObject>();
    private static readonly HashSet<string> missing = new HashSet<string>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        cache.Clear();
        missing.Clear();
        textured.Clear();
        atlases.Clear();
    }

    /// <summary>The imported model prefab Models/&lt;id&gt;, or null (logged once) when it is not there.</summary>
    public static GameObject Load(string id)
    {
        if (string.IsNullOrEmpty(id) || missing.Contains(id)) return null;
        if (cache.TryGetValue(id, out GameObject go) && go != null) return go;
        go = Resources.Load<GameObject>("Models/" + id);
        if (go == null)
        {
            missing.Add(id);
            Debug.LogWarning($"ModelLibrary: Resources/Models/{id} not found, using the placeholder geometry.");
            return null;
        }
        cache[id] = go;
        return go;
    }

    /// <summary>A named descendant of a loaded model (e.g. "BeltCrate" inside Props), or null.</summary>
    public static GameObject LoadPart(string id, string part)
    {
        GameObject root = Load(id);
        if (root == null) return null;
        Transform t = FindDeep(root.transform, part);
        return t != null ? t.gameObject : null;
    }

    /// <summary>Instantiates <paramref name="source"/> under <paramref name="parent"/> at local identity + the table's yaw.</summary>
    public static GameObject Spawn(GameObject source, Transform parent, string tuneKey, string name = "Model")
    {
        if (source == null) return null;
        GameObject go = Object.Instantiate(source, parent, false);
        go.name = name;
        go.SetActive(true);
        Transform t = go.transform;
        t.localPosition = Vector3.zero;
        t.localRotation = Quaternion.Euler(0f, TuneFor(tuneKey).yaw, 0f);
        t.localScale = Vector3.one;
        EnsureTextures(go);
        return go;
    }

    /// <summary>
    /// Scales <paramref name="model"/> uniformly so its bounds fit <paramref name="footprint"/> (x, z) in the space of
    /// <paramref name="space"/>, then moves it so bottom = 0 and the XZ centre = 0. The model must sit at local
    /// position 0 / scale 1 under <paramref name="space"/> (as <see cref="Spawn"/> leaves it). Returns the scale used.
    /// </summary>
    public static float FitInto(Transform model, Transform space, Vector2 footprint, float extraScale = 1f)
    {
        if (!TryGetBounds(model, space, out Bounds b)) return 1f;
        float sx = b.size.x > 1e-4f ? footprint.x / b.size.x : float.MaxValue;
        float sz = b.size.z > 1e-4f ? footprint.y / b.size.z : float.MaxValue;
        float fit = Mathf.Min(sx, sz);
        if (fit == float.MaxValue || fit <= 0f) fit = 1f;
        // Keep the authored metres when they already fit (and are not absurdly small, e.g. a cm/m import mix-up).
        float s = fit >= 1f && fit <= KeepAuthoredSizeUpTo ? 1f : fit;
        s *= extraScale <= 0f ? 1f : extraScale;
        ApplyScaleAndCentre(model, b, s);
        return s;
    }

    /// <summary>Scales <paramref name="model"/> so its bounds are <paramref name="height"/> tall, feet at 0, XZ centred.</summary>
    public static float FitHeight(Transform model, Transform space, float height, float extraScale = 1f)
    {
        if (!TryGetBounds(model, space, out Bounds b) || b.size.y < 1e-4f) return 1f;
        float s = height / b.size.y * (extraScale <= 0f ? 1f : extraScale);
        ApplyScaleAndCentre(model, b, s);
        return s;
    }

    private static void ApplyScaleAndCentre(Transform model, Bounds b, float s)
    {
        // Bounds were measured with the model at local 0 / scale 1: scaling around the local origin scales them too.
        model.localScale = Vector3.one * s;
        model.localPosition = new Vector3(-b.center.x * s, -b.min.y * s, -b.center.z * s);
    }

    /// <summary>
    /// Combined mesh bounds of everything under <paramref name="root"/>, expressed in <paramref name="space"/>.
    /// Uses the meshes' own bounds (not Renderer.bounds), so it works for inactive objects and templates too.
    /// </summary>
    public static bool TryGetBounds(Transform root, Transform space, out Bounds bounds)
    {
        bounds = default;
        bool has = false;
        Matrix4x4 toSpace = space != null ? space.worldToLocalMatrix : Matrix4x4.identity;
        foreach (MeshFilter mf in root.GetComponentsInChildren<MeshFilter>(true))
            if (mf.sharedMesh != null) Encapsulate(ref bounds, ref has, toSpace * mf.transform.localToWorldMatrix, mf.sharedMesh.bounds);
        foreach (SkinnedMeshRenderer sr in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            if (sr.sharedMesh != null) Encapsulate(ref bounds, ref has, toSpace * sr.transform.localToWorldMatrix, sr.sharedMesh.bounds);
        return has;
    }

    private static void Encapsulate(ref Bounds bounds, ref bool has, Matrix4x4 m, Bounds local)
    {
        Vector3 c = local.center, e = local.extents;
        for (int i = 0; i < 8; i++)
        {
            Vector3 p = m.MultiplyPoint3x4(c + new Vector3((i & 1) == 0 ? -e.x : e.x, (i & 2) == 0 ? -e.y : e.y, (i & 4) == 0 ? -e.z : e.z));
            if (!has) { bounds = new Bounds(p, Vector3.zero); has = true; }
            else bounds.Encapsulate(p);
        }
    }

    // ------------------------------------------------------------------ texture fallback

    private static readonly int BaseMapId = Shader.PropertyToID("_BaseMap");
    private static readonly int MainTexId = Shader.PropertyToID("_MainTex");
    private static readonly int SmoothnessId = Shader.PropertyToID("_Smoothness");
    /// <summary>Imported material -> the shared textured stand-in (itself when it already has its atlas).</summary>
    private static readonly Dictionary<Material, Material> textured = new Dictionary<Material, Material>();
    /// <summary>Atlas id -> Resources texture (null cached when there is none).</summary>
    private static readonly Dictionary<string, Texture2D> atlases = new Dictionary<string, Texture2D>();

    /// <summary>
    /// Safety net for the FBX material-to-texture link: every "LP_&lt;Id&gt;" material (LP_Skin / LP_LongPig -> LongPig)
    /// that arrives without a base map gets Resources/Models/Textures/&lt;Id&gt;_Albedo as _BaseMap, white base colour and
    /// smoothness 0.1. One shared copy per imported material, so instances never leak materials. Materials without
    /// an atlas (e.g. the floor's flat LP_Ground) stay as they are.
    /// </summary>
    public static void EnsureTextures(GameObject go)
    {
        if (go == null) return;
        foreach (Renderer r in go.GetComponentsInChildren<Renderer>(true))
        {
            Material[] mats = r.sharedMaterials;
            bool changed = false;
            for (int i = 0; i < mats.Length; i++)
            {
                Material m = mats[i];
                if (m == null) continue;
                Material t = TexturedFor(m);
                if (t != m) { mats[i] = t; changed = true; }
            }
            if (changed) r.sharedMaterials = mats;
        }
    }

    private static Material TexturedFor(Material m)
    {
        if (textured.TryGetValue(m, out Material known) && known != null) return known;
        Material result = m;
        string id = AtlasIdFor(m.name);
        bool hasMap = m.HasProperty(BaseMapId) ? m.GetTexture(BaseMapId) != null : m.HasProperty(MainTexId) && m.GetTexture(MainTexId) != null;
        if (id != null && !hasMap)
        {
            Texture2D tex = Atlas(id);
            if (tex != null)
            {
                result = new Material(m) { name = m.name + " (atlas)" };
                if (result.HasProperty(BaseMapId)) result.SetTexture(BaseMapId, tex);
                if (result.HasProperty(MainTexId)) result.SetTexture(MainTexId, tex);
                if (result.HasProperty(BaseColorId)) result.SetColor(BaseColorId, Color.white);
                if (result.HasProperty(ColorId)) result.SetColor(ColorId, Color.white);
                if (result.HasProperty(SmoothnessId)) result.SetFloat(SmoothnessId, 0.1f);
            }
        }
        textured[m] = result;
        return result;
    }

    private static Texture2D Atlas(string id)
    {
        if (atlases.TryGetValue(id, out Texture2D tex)) return tex;
        tex = Resources.Load<Texture2D>("Models/Textures/" + id + "_Albedo");
        atlases[id] = tex;
        return tex;
    }

    /// <summary>"LP_Butchery" -> "Butchery"; LP_Skin and LP_LongPig share the LongPig atlas; null for other names.</summary>
    public static string AtlasIdFor(string materialName)
    {
        if (string.IsNullOrEmpty(materialName) || !materialName.StartsWith("LP_")) return null;
        string id = materialName.Substring(3);
        int cut = id.IndexOfAny(new[] { ' ', '.' });
        if (cut > 0) id = id.Substring(0, cut);
        if (id.Length == 0) return null;
        return id == "Skin" || id == "LongPig" ? "LongPig" : id;
    }

    // ------------------------------------------------------------------ helpers

    public static Transform FindDeep(Transform root, string name)
    {
        if (root == null) return null;
        if (root.name == name) return root;
        for (int i = 0; i < root.childCount; i++)
        {
            Transform r = FindDeep(root.GetChild(i), name);
            if (r != null) return r;
        }
        return null;
    }

    private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    private static readonly int ColorId = Shader.PropertyToID("_Color");
    private static MaterialPropertyBlock block;

    /// <summary>Sets the colour of one material slot of a renderer through a property block (shared materials untouched).</summary>
    public static void SetSlotColor(Renderer r, int slot, Color c)
    {
        if (r == null) return;
        if (block == null) block = new MaterialPropertyBlock();
        r.GetPropertyBlock(block, slot);
        block.SetColor(BaseColorId, c);
        block.SetColor(ColorId, c);
        r.SetPropertyBlock(block, slot);
    }

    /// <summary>The authored base colour of a material (URP _BaseColor, else _Color, else white).</summary>
    public static Color BaseColorOf(Material m)
    {
        if (m == null) return Color.white;
        if (m.HasProperty(BaseColorId)) return m.GetColor(BaseColorId);
        if (m.HasProperty(ColorId)) return m.GetColor(ColorId);
        return Color.white;
    }
}
