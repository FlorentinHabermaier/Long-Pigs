using TMPro;
using UnityEngine;

/// <summary>
/// Wooden name plaque above a placed building (prefab 03_Prefabs/World/NameLabel). The board is the Props.fbx
/// "NameLabel" part: PlaqueMid (stretched to the text) and the end caps PlaqueCapL / PlaqueCapR (pivots at the inner
/// edge). Added after placement, so the placement ghost never shows it.
/// </summary>
public class NameLabel : MonoBehaviour
{
    [SerializeField] private TextMeshPro text;
    [SerializeField] private Transform plaque;
    [SerializeField] private Transform mid;
    [SerializeField] private Transform capL;
    [SerializeField] private Transform capR;
    [SerializeField, Tooltip("Plaque width = text width + this, clamped to the range below.")] private float padding = 0.3f;
    [SerializeField] private Vector2 widthRange = new Vector2(0.8f, 3.2f);

    /// <summary>Puts a label on the front edge of the building's top, tilted towards the camera.</summary>
    public static NameLabel Attach(NameLabel prefab, Building building)
    {
        if (prefab == null || building == null || string.IsNullOrEmpty(building.Description)) return null;
        if (building.GetComponentInChildren<NameLabel>() != null) return null;
        Renderer[] renderers = building.GetComponentsInChildren<Renderer>();
        if (renderers.Length == 0) return null;
        Bounds bounds = renderers[0].bounds;
        foreach (Renderer r in renderers) bounds.Encapsulate(r.bounds);

        NameLabel label = Instantiate(prefab, building.transform);
        label.name = "NameLabel";
        label.transform.position = new Vector3(bounds.center.x, bounds.max.y + 0.06f, bounds.min.z + 0.28f);
        label.SetText(building.Description.ToUpperInvariant());
        return label;
    }

    public void SetText(string value)
    {
        text.text = value;
        Vector2 pref = text.GetPreferredValues(value, 10f, 1f);
        float width = Mathf.Clamp(pref.x + padding, widthRange.x, widthRange.y);
        text.rectTransform.sizeDelta = new Vector2(width, text.rectTransform.sizeDelta.y);
        FitBoard(width);
    }

    /// <summary>Stretches the middle piece to the width (minus the caps) and moves the caps to its ends.</summary>
    private void FitBoard(float width)
    {
        Mesh midMesh = MeshOf(mid);
        if (midMesh == null || midMesh.bounds.size.x < 1e-4f) return;
        float s = Mathf.Abs(plaque.localScale.x);
        float capW = Mathf.Max(CapWidth(capL), CapWidth(capR));
        float midW = Mathf.Max(0.05f, width / s - 2f * capW);

        Vector3 ms = mid.localScale;
        ms.x = Mathf.Sign(ms.x == 0f ? 1f : ms.x) * midW / midMesh.bounds.size.x;
        mid.localScale = ms;
        Vector3 mp = mid.localPosition;
        mp.x = -midMesh.bounds.center.x * ms.x;
        mid.localPosition = mp;

        foreach (Transform cap in new[] { capL, capR })
        {
            Mesh m = MeshOf(cap);
            if (m == null) continue;
            // Each cap extends outwards from its pivot: its mesh centre tells which end it belongs to.
            float side = Mathf.Sign(m.bounds.center.x * cap.localScale.x);
            if (side == 0f) side = cap == capL ? -1f : 1f;
            Vector3 cp = cap.localPosition;
            cp.x = side * midW * 0.5f;
            cap.localPosition = cp;
        }
    }

    private static float CapWidth(Transform cap)
    {
        Mesh m = MeshOf(cap);
        return m != null ? m.bounds.size.x * Mathf.Abs(cap.localScale.x) : 0f;
    }

    private static Mesh MeshOf(Transform t)
    {
        MeshFilter f = t != null ? t.GetComponent<MeshFilter>() : null;
        return f != null ? f.sharedMesh : null;
    }
}
