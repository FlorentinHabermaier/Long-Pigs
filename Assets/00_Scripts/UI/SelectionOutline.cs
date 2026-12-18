using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Selection highlight as a real silhouette outline (no screen-space frame): every mesh of the selected building gets
/// an inverted hull - a copy of the mesh, grown by <see cref="Width"/> world units around its centre, drawn unlit in
/// the focus colour with front faces culled. Only the rim that sticks out behind the building is visible.
/// Living units, port arrows, badges and UI are skipped. Hulls are children of the meshes, so they move and die with them.
/// </summary>
public static class SelectionOutline
{
    public static float Width = 0.05f;
    public static Color OutlineColor = new Color(1f, 0.82f, 0.25f, 1f);

    private const string HullName = "__SelectionHull";
    private static readonly List<GameObject> hulls = new List<GameObject>();
    private static readonly List<GameObject> targets = new List<GameObject>();
    private static Material material;
    private static int lastMeshCount = -1;
    private static float nextCheck;

    /// <summary>Outlines these building roots (replaces the previous outline). Null or empty clears.</summary>
    public static void Show(IList<GameObject> roots)
    {
        Clear();
        if (roots == null) return;
        foreach (var r in roots) if (r != null) targets.Add(r);
        Build();
    }

    public static void Clear()
    {
        foreach (var h in hulls) if (h != null) Object.Destroy(h);
        hulls.Clear();
        targets.Clear();
        lastMeshCount = -1;
    }

    /// <summary>Call once per frame: rebuilds the hulls when the building's meshes changed (pen visuals, belt runs).</summary>
    public static void Tick()
    {
        if (targets.Count == 0 || Time.unscaledTime < nextCheck) return;
        nextCheck = Time.unscaledTime + 0.5f;
        targets.RemoveAll(t => t == null);
        if (CountMeshes() != lastMeshCount)
        {
            foreach (var h in hulls) if (h != null) Object.Destroy(h);
            hulls.Clear();
            Build();
        }
    }

    private static void Build()
    {
        int count = 0;
        foreach (var root in targets)
            foreach (var mf in root.GetComponentsInChildren<MeshFilter>())
            {
                if (!Eligible(mf)) continue;
                count++;
                AddHull(mf);
            }
        lastMeshCount = count;
    }

    private static int CountMeshes()
    {
        int count = 0;
        foreach (var root in targets)
            foreach (var mf in root.GetComponentsInChildren<MeshFilter>())
                if (Eligible(mf)) count++;
        return count;
    }

    private static bool Eligible(MeshFilter mf)
    {
        if (mf == null || mf.sharedMesh == null || mf.gameObject.name == HullName) return false;
        var mr = mf.GetComponent<MeshRenderer>();
        if (mr == null || !mr.enabled || !mf.gameObject.activeInHierarchy) return false;
        if (mf.GetComponentInParent<LongPigView>() != null) return false;      // units move: no outline on them
        if (mf.GetComponentInParent<BeltPortMarkers>() != null) return false;  // port arrows
        if (mf.GetComponentInParent<Canvas>() != null) return false;
        return true;
    }

    private static void AddHull(MeshFilter src)
    {
        Bounds lb = src.sharedMesh.bounds;
        Vector3 ls = src.transform.lossyScale;
        Vector3 size = new Vector3(Mathf.Abs(lb.size.x * ls.x), Mathf.Abs(lb.size.y * ls.y), Mathf.Abs(lb.size.z * ls.z));
        Vector3 f = new Vector3(Grow(size.x), Grow(size.y), Grow(size.z));
        Vector3 c = lb.center;

        var go = new GameObject(HullName);
        go.layer = src.gameObject.layer;
        var t = go.transform;
        t.SetParent(src.transform, false);
        t.localRotation = Quaternion.identity;
        t.localScale = f;
        t.localPosition = new Vector3(c.x - f.x * c.x, c.y - f.y * c.y, c.z - f.z * c.z); // grow around the mesh centre
        go.AddComponent<MeshFilter>().sharedMesh = src.sharedMesh;
        var mr = go.AddComponent<MeshRenderer>();
        // One hull material per sub-mesh: the Blender models carry several material slots in one mesh.
        var hullMats = new Material[Mathf.Max(1, src.sharedMesh.subMeshCount)];
        for (int i = 0; i < hullMats.Length; i++) hullMats[i] = Material;
        mr.sharedMaterials = hullMats;
        mr.shadowCastingMode = ShadowCastingMode.Off;
        mr.receiveShadows = false;
        hulls.Add(go);
    }

    private static float Grow(float worldSize) => worldSize < 0.0001f ? 1f : (worldSize + 2f * Width) / worldSize;

    private static Material Material
    {
        get
        {
            if (material != null) return material;
            Shader s = Shader.Find("Universal Render Pipeline/Unlit");
            if (s == null) s = Shader.Find("Unlit/Color");
            material = new Material(s) { name = "LP_SelectionOutline" };
            if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", OutlineColor);
            if (material.HasProperty("_Color")) material.SetColor("_Color", OutlineColor);
            if (material.HasProperty("_Cull")) material.SetFloat("_Cull", (float)CullMode.Front); // only the back faces: a rim
            material.renderQueue = (int)RenderQueue.Geometry + 10;
            return material;
        }
    }
}
