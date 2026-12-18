using UnityEngine;

/// <summary>
/// The stylised 3D long pig (Resources/Models/LongPig.fbx) used instead of the billboard sprite when it is there.
/// Built as child "Model" of a body root, normalised to 1 unit tall with the feet at 0 and the face towards local -z,
/// so the owner scales the body root exactly like the sprite (height in world units) and turns it to the camera.
///
/// Conditions without gore: Obese / Starved = blend shapes on the body, Sick = green spots + pale green skin,
/// Injured = bandage, Dead = X eyes + greyed (the owner lays it on its side). Colours go through material property
/// blocks per slot, so the imported materials stay shared.
/// </summary>
public sealed class LongPigModel
{
    /// <summary>Obese blend shape weight (0..100). Below 100: the owner already widens heavy pigs by weight.</summary>
    public const float ObeseWeight = 70f;
    public const float StarvedWeight = 100f;

    private static readonly Color SickSkin = new Color(0.81f, 0.79f, 0.60f, 1f);     // #CFC99A
    private static readonly Color StarvedSkin = new Color(0.92f, 0.90f, 0.95f, 1f);  // multiplier: a little pale
    private static readonly Color DeadTint = new Color(0.74f, 0.76f, 0.82f, 1f);     // multiplier: cold grey
    private static readonly Color FlashColor = new Color(1f, 0.55f, 0.5f, 1f);

    public Transform Root { get; private set; }

    private SkinnedMeshRenderer body;
    private int obeseIndex = -1, starvedIndex = -1;
    private GameObject eyes, eyesDead, sickSpots, bandage;
    private Renderer[] renderers;
    private Color[][] baseColors;
    private bool[][] skinSlots;
    private PigCondition condition = PigCondition.Normal;
    private float flash = -1f;

    /// <summary>Creates the model under <paramref name="parent"/> (1 unit tall), or null when the model is missing.</summary>
    public static LongPigModel TryCreate(Transform parent)
    {
        GameObject src = ModelLibrary.Load("LongPig");
        if (src == null || parent == null) return null;
        GameObject go = ModelLibrary.Spawn(src, parent, "LongPig");
        ModelLibrary.FitHeight(go.transform, parent, 1f, ModelLibrary.TuneFor("LongPig").scale);

        var m = new LongPigModel { Root = go.transform };
        m.body = go.GetComponentInChildren<SkinnedMeshRenderer>(true);
        if (m.body != null && m.body.sharedMesh != null)
        {
            m.obeseIndex = m.body.sharedMesh.GetBlendShapeIndex("Obese");
            m.starvedIndex = m.body.sharedMesh.GetBlendShapeIndex("Starved");
        }
        m.eyes = Find(go.transform, "Eyes");
        m.eyesDead = Find(go.transform, "EyesDead");
        m.sickSpots = Find(go.transform, "SickSpots");
        m.bandage = Find(go.transform, "Bandage");

        m.renderers = go.GetComponentsInChildren<Renderer>(true);
        m.baseColors = new Color[m.renderers.Length][];
        m.skinSlots = new bool[m.renderers.Length][];
        for (int r = 0; r < m.renderers.Length; r++)
        {
            Material[] mats = m.renderers[r].sharedMaterials;
            m.baseColors[r] = new Color[mats.Length];
            m.skinSlots[r] = new bool[mats.Length];
            for (int i = 0; i < mats.Length; i++)
            {
                m.baseColors[r][i] = ModelLibrary.BaseColorOf(mats[i]);
                m.skinSlots[r][i] = mats[i] != null && mats[i].name.IndexOf("Skin", System.StringComparison.OrdinalIgnoreCase) >= 0;
            }
        }
        m.SetCondition(PigCondition.Normal, true);
        return m;
    }

    private static GameObject Find(Transform root, string name)
    {
        Transform t = ModelLibrary.FindDeep(root, name);
        return t != null ? t.gameObject : null;
    }

    /// <summary>Shows the look of a condition (blend shapes, spots, bandage, eyes, skin colour).</summary>
    public void SetCondition(PigCondition c, bool force = false)
    {
        if (!force && c == condition) return;
        condition = c;
        if (body != null)
        {
            if (obeseIndex >= 0) body.SetBlendShapeWeight(obeseIndex, c == PigCondition.Obese ? ObeseWeight : 0f);
            if (starvedIndex >= 0) body.SetBlendShapeWeight(starvedIndex, c == PigCondition.Starved ? StarvedWeight : 0f);
        }
        bool dead = c == PigCondition.Dead;
        if (eyes != null) eyes.SetActive(!dead || eyesDead == null);
        if (eyesDead != null) eyesDead.SetActive(dead);
        if (sickSpots != null) sickSpots.SetActive(c == PigCondition.Sick);
        if (bandage != null) bandage.SetActive(c == PigCondition.Injured);
        ApplyColors(Mathf.Max(0f, flash));
    }

    /// <summary>Fight flash 0..1 (reddish tint over the whole figure).</summary>
    public void SetFlash(float amount)
    {
        amount = Mathf.Clamp01(amount);
        if (Mathf.Abs(amount - flash) < 0.02f && !(amount == 0f && flash > 0f)) return;
        ApplyColors(amount);
    }

    private void ApplyColors(float amount)
    {
        flash = amount;
        for (int r = 0; r < renderers.Length; r++)
        {
            Renderer rend = renderers[r];
            if (rend == null) continue;
            for (int i = 0; i < baseColors[r].Length; i++)
            {
                Color c = baseColors[r][i];
                if (skinSlots[r][i])
                {
                    if (condition == PigCondition.Sick) c = SickSkin;
                    else if (condition == PigCondition.Starved) c *= StarvedSkin;
                }
                if (condition == PigCondition.Dead) c *= DeadTint;
                c = Color.Lerp(c, FlashColor, amount);
                c.a = 1f;
                ModelLibrary.SetSlotColor(rend, i, c);
            }
        }
    }
}
