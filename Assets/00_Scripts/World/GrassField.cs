using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Stylised grass over the building grid (after roystan.net's grass shader), Metal-safe: no geometry or tessellation
/// shader. Blades are baked once into chunk meshes (one root + random data per blade, 7 vertices / 5 triangles each);
/// the shader "LongPigs/Grass" (Assets/Resources/Shaders/Grass.shader) builds the tapered, bent, wind-blown blade in
/// the vertex stage. Occupied grid cells are cut out through a one-texel-per-cell occupancy mask that is rewritten
/// whenever <see cref="BuildingGrid.OccupancyChanged"/> fires (plus a cheap periodic re-check as a safety net).
/// Lives in Game.unity ("Grass"); all look / density settings are serialized fields below.
/// </summary>
public class GrassField : MonoBehaviour
{
    private const string ShaderResourcePath = "Shaders/Grass";
    private const string ShaderName = "LongPigs/Grass";
    private const int VertsPerBlade = 7;   // 3 segments: 2 + 2 + 2 + tip
    private const int TrisPerBlade = 5;

    [Header("Density (rebuild on change)")]
    [Tooltip("Blades per grid cell.")]
    [SerializeField, Range(1, 64)] private int bladesPerCell = 56;
    [Tooltip("Chunk edge in cells (one mesh / draw per chunk, culled per chunk).")]
    [SerializeField, Range(4, 32)] private int chunkCells = 10;
    [Tooltip("Blades keep this far (in cells) from cell borders, so the grid lines stay faintly readable.")]
    [SerializeField, Range(0f, 0.25f)] private float cellEdgeInset = 0.04f;
    [SerializeField] private int seed = 1337;

    [Header("Blade shape")]
    [SerializeField] private float bladeHeight = 0.28f;
    [SerializeField, Range(0f, 1f)] private float bladeHeightRandom = 0f;   // uniform length (team 2026-12-17)
    [SerializeField] private float bladeWidth = 0.09f;
    [SerializeField, Range(0f, 1f)] private float bladeWidthRandom = 0.3f;
    [Tooltip("Forward lean per unit height (random sign/amount per blade).")]
    [SerializeField] private float bendAmount = 0.35f;
    [SerializeField, Range(1f, 4f)] private float curvature = 2f;

    [Header("Colour / light")]
    [SerializeField] private Color topColor = new Color(0.56f, 0.78f, 0.30f);
    [SerializeField] private Color bottomColor = new Color(0.10f, 0.28f, 0.08f);
    [SerializeField, Range(0f, 1f)] private float colorVariation = 0.25f;
    [SerializeField, Range(0f, 1f)] private float translucency = 0.25f;
    [SerializeField, Range(0f, 2f)] private float ambientStrength = 1f;
    [SerializeField, Range(0f, 1f)] private float shadowStrength = 0.8f;
    [Tooltip("Blades cast shadows (doubles the vertex work; off by default).")]
    [SerializeField] private bool castShadows;

    [Header("Wind")]
    [SerializeField] private Vector2 windDirection = new Vector2(1f, 0.4f);
    [SerializeField] private float windStrength = 0.45f;
    [Tooltip("How fast the distortion texture scrolls.")]
    [SerializeField] private float windFrequency = 0.06f;
    [Tooltip("World -> wind texture scale (smaller = larger gusts).")]
    [SerializeField] private float windTiling = 0.06f;
    [Tooltip("Constant lean along the wind direction (on top of the noise).")]
    [SerializeField] private float windBias = 0.6f;

    [Header("Placement readability")]
    [Tooltip("Height multiplier while a building / conveyor is being placed, so the grid lines show.")]
    [SerializeField, Range(0f, 1f)] private float placementHeightScale = 1f; // no shrinking while placing (team 2026-12-17)
    [SerializeField] private float heightScaleSharpness = 10f;
    [Tooltip("Seconds between safety re-checks of the grid (catches buildings destroyed without RemoveBuilding).")]
    [SerializeField] private float recheckInterval = 0.5f;

    private BuildingGrid grid;
    private Func<bool> isPlacing;
    private Material material;
    private Texture2D occupancy;
    private Texture2D windTex;
    private byte[] occupancyBytes;
    private byte[] scratchBytes;
    private readonly List<GameObject> chunks = new List<GameObject>();
    private readonly List<Mesh> meshes = new List<Mesh>();
    private bool maskDirty = true;
    private float recheckTimer;
    private float heightScale = 1f;
    private int builtDensity, builtChunk, builtSeed;
    private float builtInset;

    /// <summary>Total blades baked (debug / profiling).</summary>
    public int BladeCount { get; private set; }

    private void Awake()
    {
        if (grid == null) grid = FindAnyObjectByType<BuildingGrid>();
        var buildings = FindAnyObjectByType<BuildingSystem>();
        if (isPlacing == null && buildings != null) isPlacing = () => buildings.isPlacing || buildings.IsPlacingBelts;
    }

    private void Start()
    {
        if (grid == null)
        {
            Debug.LogWarning("GrassField: no BuildingGrid, grass disabled.", this);
            enabled = false;
            return;
        }

        Shader shader = Resources.Load<Shader>(ShaderResourcePath);
        if (shader == null) shader = Shader.Find(ShaderName);
        if (shader == null || !shader.isSupported)
        {
            Debug.LogWarning("GrassField: shader '" + ShaderName + "' missing or unsupported, grass disabled.", this);
            enabled = false;
            return;
        }

        material = new Material(shader) { name = "LP_Grass (runtime)" };
        windTex = BuildWindTexture(64);
        occupancy = new Texture2D(grid.Width, grid.Height, TextureFormat.R8, false, true)
        {
            name = "LP_GrassOccupancy",
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Clamp,
            hideFlags = HideFlags.DontSave
        };
        occupancyBytes = new byte[grid.Width * grid.Height];
        scratchBytes = new byte[occupancyBytes.Length];
        material.SetTexture("_GrassOccupancy", occupancy);
        material.SetTexture("_WindTex", windTex);

        grid.OccupancyChanged += OnOccupancyChanged;
        RebuildMeshes();
        RefreshMask(true);
        PushMaterial();
    }

    private void OnDestroy()
    {
        if (grid != null) grid.OccupancyChanged -= OnOccupancyChanged;
        DestroyMeshes();
        if (material != null) Destroy(material);
        if (occupancy != null) Destroy(occupancy);
        if (windTex != null) Destroy(windTex);
    }

    private void OnOccupancyChanged(BuildingGrid g) => maskDirty = true;

    private void LateUpdate()
    {
        if (material == null) return;

        if (builtDensity != bladesPerCell || builtChunk != chunkCells || builtSeed != seed
            || !Mathf.Approximately(builtInset, cellEdgeInset))
            RebuildMeshes();

        recheckTimer -= Time.unscaledDeltaTime;
        if (maskDirty || recheckTimer <= 0f)
        {
            RefreshMask(maskDirty);
            maskDirty = false;
            recheckTimer = recheckInterval;
        }

        bool placing = false;
        if (isPlacing != null)
        {
            try { placing = isPlacing(); }
            catch (Exception) { placing = false; }
        }
        float target = placing ? placementHeightScale : 1f;
        heightScale = Mathf.Lerp(heightScale, target, 1f - Mathf.Exp(-heightScaleSharpness * Time.unscaledDeltaTime));

        PushMaterial();
    }

    // ------------------------------------------------------------------ occupancy mask

    /// <summary>Rewrites the mask from the grid; uploads only when something changed (or when forced).</summary>
    private void RefreshMask(bool force)
    {
        int w = grid.Width, h = grid.Height;
        if (occupancy == null || occupancy.width != w || occupancy.height != h) return;
        bool changed = force;
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                int i = y * w + x;
                byte v = grid.IsCellFree(x, y) ? (byte)0 : (byte)255;
                scratchBytes[i] = v;
                if (occupancyBytes[i] != v) changed = true;
            }
        }
        if (!changed) return;
        Buffer.BlockCopy(scratchBytes, 0, occupancyBytes, 0, occupancyBytes.Length);
        occupancy.SetPixelData(occupancyBytes, 0);
        occupancy.Apply(false, false);
    }

    // ------------------------------------------------------------------ material

    private void PushMaterial()
    {
        Vector3 origin = grid.transform.position;
        material.SetVector("_GridParams", new Vector4(origin.x, origin.z, grid.Width, grid.Height));
        material.SetFloat("_CellSize", BuildingSystem.CellSize);

        material.SetColor("_TopColor", topColor);
        material.SetColor("_BottomColor", bottomColor);
        material.SetFloat("_ColorVariation", colorVariation);
        material.SetFloat("_Translucency", translucency);
        material.SetFloat("_AmbientStrength", ambientStrength);
        material.SetFloat("_ShadowStrength", shadowStrength);

        material.SetFloat("_BladeHeight", bladeHeight);
        material.SetFloat("_BladeHeightRandom", bladeHeightRandom);
        material.SetFloat("_BladeWidth", bladeWidth);
        material.SetFloat("_BladeWidthRandom", bladeWidthRandom);
        material.SetFloat("_BendAmount", bendAmount);
        material.SetFloat("_Curvature", curvature);
        material.SetFloat("_HeightScale", heightScale);

        Vector2 dir = windDirection.sqrMagnitude > 1e-6f ? windDirection.normalized : Vector2.right;
        material.SetVector("_WindDirection", new Vector4(dir.x, dir.y, 0f, 0f));
        material.SetFloat("_WindStrength", windStrength);
        material.SetFloat("_WindFrequency", windFrequency);
        material.SetFloat("_WindTiling", windTiling);
        material.SetFloat("_WindGust", windBias);

        ShadowCastingMode mode = castShadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
        foreach (GameObject c in chunks)
        {
            if (c == null) continue;
            var r = c.GetComponent<MeshRenderer>();
            if (r != null && r.shadowCastingMode != mode) r.shadowCastingMode = mode;
        }
    }

    // ------------------------------------------------------------------ meshes

    private void DestroyMeshes()
    {
        foreach (GameObject c in chunks) if (c != null) Destroy(c);
        foreach (Mesh m in meshes) if (m != null) Destroy(m);
        chunks.Clear();
        meshes.Clear();
    }

    private void RebuildMeshes()
    {
        DestroyMeshes();
        builtDensity = bladesPerCell;
        builtChunk = chunkCells;
        builtSeed = seed;
        builtInset = cellEdgeInset;
        BladeCount = 0;

        int gw = grid.Width, gh = grid.Height;
        int cs = Mathf.Max(1, chunkCells);
        float cell = BuildingSystem.CellSize;
        Vector3 origin = grid.transform.position + new Vector3(0f, 0.002f, 0f);
        var rng = new System.Random(seed);

        // Generous bounds: the tallest blade plus the maximum lean (bend + wind) in any direction.
        float maxH = bladeHeight * (1f + bladeHeightRandom);
        float maxLean = maxH * (Mathf.Abs(bendAmount) + Mathf.Abs(windStrength) * (1.5f + Mathf.Abs(windBias)));

        for (int cz = 0; cz < gh; cz += cs)
        {
            for (int cx = 0; cx < gw; cx += cs)
            {
                int ex = Mathf.Min(cx + cs, gw), ez = Mathf.Min(cz + cs, gh);
                int blades = (ex - cx) * (ez - cz) * bladesPerCell;
                Mesh mesh = BuildChunk(rng, origin, cell, cx, cz, ex, ez, blades);
                Vector3 min = origin + new Vector3(cx * cell, 0f, cz * cell);
                Vector3 max = origin + new Vector3(ex * cell, 0f, ez * cell);
                var b = new Bounds((min + max) * 0.5f, max - min);
                b.Expand(new Vector3(maxLean * 2f + 0.1f, 0f, maxLean * 2f + 0.1f));
                b.Encapsulate(b.center + new Vector3(0f, maxH + 0.05f, 0f));
                mesh.bounds = b;
                mesh.UploadMeshData(true);

                var go = new GameObject($"GrassChunk {cx},{cz}");
                go.transform.SetParent(transform, false);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var r = go.AddComponent<MeshRenderer>();
                r.sharedMaterial = material;
                r.shadowCastingMode = castShadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
                r.receiveShadows = true;
                r.lightProbeUsage = LightProbeUsage.Off;
                r.reflectionProbeUsage = ReflectionProbeUsage.Off;
                r.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
                r.allowOcclusionWhenDynamic = false;
                chunks.Add(go);
                meshes.Add(mesh);
                BladeCount += blades;
            }
        }
    }

    private Mesh BuildChunk(System.Random rng, Vector3 origin, float cell, int cx, int cz, int ex, int ez, int blades)
    {
        int vCount = blades * VertsPerBlade;
        var pos = new Vector3[vCount];
        var uv0 = new Vector2[vCount];
        var uv1 = new Vector4[vCount];
        var idx = new int[blades * TrisPerBlade * 3];
        float inset = Mathf.Clamp(cellEdgeInset, 0f, 0.45f);

        int v = 0, t = 0;
        for (int z = cz; z < ez; z++)
        {
            for (int x = cx; x < ex; x++)
            {
                for (int n = 0; n < bladesPerCell; n++)
                {
                    float fx = inset + (float)rng.NextDouble() * (1f - 2f * inset);
                    float fz = inset + (float)rng.NextDouble() * (1f - 2f * inset);
                    Vector3 root = origin + new Vector3((x + fx) * cell, 0f, (z + fz) * cell);
                    var data = new Vector4(
                        (float)rng.NextDouble() * Mathf.PI * 2f,   // facing
                        (float)rng.NextDouble(),                   // height random
                        (float)rng.NextDouble(),                   // width / tint random
                        (float)rng.NextDouble() * 2f - 1f);        // bend random

                    int b0 = v;
                    for (int s = 0; s < 3; s++)
                    {
                        float h = s / 3f;
                        pos[v] = root; uv0[v] = new Vector2(-0.5f, h); uv1[v] = data; v++;
                        pos[v] = root; uv0[v] = new Vector2(0.5f, h); uv1[v] = data; v++;
                    }
                    pos[v] = root; uv0[v] = new Vector2(0f, 1f); uv1[v] = data; v++;

                    // Rows (0,1) (2,3) (4,5), tip 6.
                    for (int s = 0; s < 2; s++)
                    {
                        int a = b0 + s * 2;
                        idx[t++] = a; idx[t++] = a + 2; idx[t++] = a + 1;
                        idx[t++] = a + 1; idx[t++] = a + 2; idx[t++] = a + 3;
                    }
                    idx[t++] = b0 + 4; idx[t++] = b0 + 6; idx[t++] = b0 + 5;
                }
            }
        }

        var mesh = new Mesh { name = "LP_GrassChunk", hideFlags = HideFlags.DontSave };
        mesh.indexFormat = vCount > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16;
        mesh.vertices = pos;
        mesh.uv = uv0;
        mesh.SetUVs(1, uv1);
        mesh.SetTriangles(idx, 0, false);
        return mesh;
    }

    // ------------------------------------------------------------------ wind texture

    /// <summary>Tileable two-channel Perlin distortion map (RG), like the article's wind distortion texture.</summary>
    private static Texture2D BuildWindTexture(int size)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, true, true)
        {
            name = "LP_GrassWind",
            wrapMode = TextureWrapMode.Repeat,
            filterMode = FilterMode.Bilinear,
            hideFlags = HideFlags.DontSave
        };
        var r = new float[size * size];
        var g = new float[size * size];
        const float freq = 4f; // noise cells across the tile
        float rMin = float.MaxValue, rMax = float.MinValue, gMin = float.MaxValue, gMax = float.MinValue;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float u = (float)x / size, w = (float)y / size;
                int i = y * size + x;
                r[i] = TileablePerlin(u, w, freq, 13.7f, 71.3f);
                g[i] = TileablePerlin(u, w, freq, 151.1f, 9.9f);
                rMin = Mathf.Min(rMin, r[i]); rMax = Mathf.Max(rMax, r[i]);
                gMin = Mathf.Min(gMin, g[i]); gMax = Mathf.Max(gMax, g[i]);
            }
        }
        var px = new Color32[size * size];
        for (int i = 0; i < px.Length; i++)
        {
            byte rb = (byte)Mathf.RoundToInt(Mathf.InverseLerp(rMin, rMax, r[i]) * 255f);
            byte gb = (byte)Mathf.RoundToInt(Mathf.InverseLerp(gMin, gMax, g[i]) * 255f);
            px[i] = new Color32(rb, gb, 128, 255);
        }
        tex.SetPixels32(px);
        tex.Apply(true, true);
        return tex;
    }

    /// <summary>Perlin noise made tileable over [0,1)^2 by blending four shifted samples.</summary>
    private static float TileablePerlin(float u, float v, float freq, float ox, float oy)
    {
        float x = u * freq, y = v * freq;
        float a = Mathf.PerlinNoise(ox + x, oy + y);
        float b = Mathf.PerlinNoise(ox + x - freq, oy + y);
        float c = Mathf.PerlinNoise(ox + x, oy + y - freq);
        float d = Mathf.PerlinNoise(ox + x - freq, oy + y - freq);
        return a * (1f - u) * (1f - v) + b * u * (1f - v) + c * (1f - u) * v + d * u * v;
    }
}
