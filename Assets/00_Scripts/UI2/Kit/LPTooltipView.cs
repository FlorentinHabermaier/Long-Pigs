using TMPro;
using UnityEngine;

/// <summary>
/// Draws the hover tooltip (module "Tooltip", layer Top). Prefab layout: an inactive "Box" (Standard_dark frame, centre
/// anchor, pivot top-left) with a stretched "Text" child; the text's offsets are the padding. At runtime the box follows
/// the pointer and is sized to the text (both are the tooltip's job, not layout), up to <see cref="LPTooltip.MaxWidth"/>.
/// </summary>
[DisallowMultipleComponent]
public class LPTooltipView : MonoBehaviour
{
    [SerializeField] private RectTransform box;
    [SerializeField] private TextMeshProUGUI text;

    private static LPTooltipView current;

    private LPTooltipSource hovered;
    private float hoverStart;
    private bool shown;
    private float nextRefresh;
    private string lastText;
    private Vector2 padding; // total horizontal / vertical padding around the text, from the baked text offsets

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => current = null;

    // ------------------------------------------------------------------------------------------------ life cycle

    private void Awake()
    {
        if (current != null && current != this) { Destroy(gameObject); return; }
        current = this;
        var trt = text.rectTransform;
        padding = new Vector2(trt.offsetMin.x - trt.offsetMax.x, trt.offsetMin.y - trt.offsetMax.y);
        box.gameObject.SetActive(false);
    }

    private void OnDestroy()
    {
        if (current == this) current = null;
    }

    internal static void Hover(LPTooltipSource src)
    {
        if (current == null || src == null) return;
        current.hovered = src;
        current.hoverStart = Time.unscaledTime;
        current.Hide();
    }

    internal static void Unhover(LPTooltipSource src)
    {
        if (current == null || current.hovered != src) return;
        current.hovered = null;
        current.Hide();
    }

    internal static void HideCurrent()
    {
        if (current == null) return;
        current.hovered = null;
        current.Hide();
    }

    private void Hide()
    {
        shown = false;
        lastText = null;
        box.gameObject.SetActive(false);
    }

    private void LateUpdate()
    {
        if (hovered == null) { if (shown) Hide(); return; }
        if (!hovered.isActiveAndEnabled) { hovered = null; Hide(); return; }
        if (!shown && Time.unscaledTime - hoverStart < LPTooltip.Delay) return;

        if (!shown || Time.unscaledTime >= nextRefresh)
        {
            nextRefresh = Time.unscaledTime + 0.25f;
            string s = hovered.Current;
            if (string.IsNullOrEmpty(s)) { if (shown) Hide(); return; }
            if (s != lastText)
            {
                lastText = s;
                text.text = s;
                Vector2 pref = text.GetPreferredValues(s, LPTooltip.MaxWidth - padding.x, 0f);
                float w = Mathf.Min(LPTooltip.MaxWidth, Mathf.Ceil(pref.x) + padding.x + 2f);
                pref = text.GetPreferredValues(s, w - padding.x, 0f);
                box.sizeDelta = new Vector2(w, Mathf.Ceil(pref.y) + padding.y);
            }
            if (!shown)
            {
                shown = true;
                box.gameObject.SetActive(true);
            }
        }
        Follow();
    }

    /// <summary>Puts the box next to the pointer, flipped / clamped so it stays on screen.</summary>
    private void Follow()
    {
        var parent = (RectTransform)box.parent;
        RectTransformUtility.ScreenPointToLocalPointInRectangle(parent, LPUIRoot.PointerScreen, null, out Vector2 local);
        Vector2 size = box.sizeDelta;
        Vector2 half = parent.rect.size * 0.5f;
        Vector2 pos = local + new Vector2(18f, -26f);
        if (pos.x + size.x > half.x - 8f) pos.x = local.x - 12f - size.x;
        if (pos.y - size.y < -half.y + 8f) pos.y = local.y + 12f + size.y;
        pos.x = Mathf.Clamp(pos.x, -half.x + 8f, Mathf.Max(-half.x + 8f, half.x - 8f - size.x));
        pos.y = Mathf.Clamp(pos.y, Mathf.Min(half.y - 8f, -half.y + 8f + size.y), half.y - 8f);
        box.anchoredPosition = pos;
    }
}
