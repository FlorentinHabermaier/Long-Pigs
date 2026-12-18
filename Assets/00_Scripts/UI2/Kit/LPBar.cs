using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Rounded progress bar (back + left-anchored fill). Value 0..1, set every frame if you like (cheap). Back and fill are
/// serialized references into the prefab; at runtime only the fill's horizontal anchor and its visibility follow
/// <see cref="Value"/>.
/// </summary>
[DisallowMultipleComponent]
public class LPBar : MonoBehaviour
{
    [SerializeField] private Image back;
    [SerializeField] private Image fill;

    public Image Back => back;
    public Image Fill => fill;
    public RectTransform Rect => (RectTransform)transform;

    private float value = -1f;

    public float Value
    {
        get => Mathf.Max(0f, value);
        set
        {
            float v = Mathf.Clamp01(value);
            if (Mathf.Approximately(v, this.value)) return;
            this.value = v;
            if (fill == null) return;
            var rt = fill.rectTransform;
            rt.anchorMax = new Vector2(v, rt.anchorMax.y);
            fill.enabled = v > 0.001f;
        }
    }
}
