using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// UI 1.0 sprite button. Feel: hover 1.06, press 0.94, release punch 1.1 -> 1 in 0.12 s (unscaled; works while paused),
/// all relative to the button's baked rest scale. The button animates its OWN localScale (pivot = centre): do not run
/// LPAnim.Scale / Punch on the same transform, animate a parent instead, or use <see cref="BaseScale"/> / <see cref="Pulse"/>.
/// Image, label and slice border are serialized (set up in the prefab); the click callbacks are C# delegates assigned in
/// the module's Wire step at runtime.
/// The baked image / label colours are the rest colours: <see cref="Tint"/> and the disabled look multiply them.
/// Disabled (<see cref="Interactable"/> false): tinted <see cref="LPStyle.DisabledTint"/>, clicks go to
/// <see cref="OnDisabledClick"/>. Right-click goes to <see cref="OnRightClick"/> (and claims the right-tap so the back
/// stack does not also step back).
/// </summary>
[DisallowMultipleComponent]
public class LPButton : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerDownHandler, IPointerUpHandler, IPointerClickHandler
{
    [SerializeField] private Image image;
    [SerializeField] private TextMeshProUGUI label;
    [SerializeField] private float sliceBorderPx; // on-screen 9-slice border in design px (0 = simple sprite), used by SetSprite

    public Image Image => image;
    public TextMeshProUGUI Label => label;
    public RectTransform Rect => (RectTransform)transform;

    public Action OnClick;
    public Action OnRightClick;
    public Action OnDisabledClick;

    private bool interactable = true;
    private bool hovered, pressed;
    private float punchT = -1f;
    private const float PunchSeconds = 0.12f;
    private float baseScale = 1f;
    private Color tint = Color.white;

    // rest pose, captured lazily from the baked values (a module may set state before this button's Awake ran)
    private bool restCaptured;
    private Vector3 restScale = Vector3.one;
    private Color restColor = Color.white;
    private float restLabelAlpha = 1f;

    private void Awake()
    {
        if (image == null) image = GetComponent<Image>();
        CaptureRest();
    }

    private void CaptureRest()
    {
        if (restCaptured || !Application.isPlaying) return;
        restCaptured = true;
        restScale = transform.localScale;
        if (image != null) restColor = image.color;
        if (label != null) restLabelAlpha = label.alpha;
    }

    // ------------------------------------------------------------------------------------------------ state

    public bool Interactable
    {
        get => interactable;
        set
        {
            if (interactable == value) return;
            interactable = value;
            if (!value) pressed = false;
            ApplyTint();
        }
    }

    /// <summary>Tint multiplied with the baked colour (and the disabled tint). Use for "pressed look" / selection states.</summary>
    public Color Tint
    {
        get => tint;
        set { tint = value; ApplyTint(); }
    }

    /// <summary>Resting scale factor on top of the baked scale (e.g. 0.94 for a toggled-down pause button).</summary>
    public float BaseScale
    {
        get => baseScale;
        set => baseScale = Mathf.Max(0.01f, value);
    }

    /// <summary>Static hover tooltip text (serialized on the button's <see cref="LPTooltipSource"/>; null / empty = none).</summary>
    public string Tooltip
    {
        get
        {
            var src = GetComponent<LPTooltipSource>();
            return src != null ? src.StaticText : null;
        }
        set
        {
            if (string.IsNullOrEmpty(value) && GetComponent<LPTooltipSource>() == null) return;
            LPTooltip.Attach(gameObject, value);
        }
    }

    /// <summary>True while Shift is held (Shift + click = x5 conventions).</summary>
    public static bool ShiftHeld
    {
        get
        {
            var kb = Keyboard.current;
            return kb != null && kb.shiftKey.isPressed;
        }
    }

    /// <summary>
    /// Sets the sprite (9-sliced with the serialized border, or with <paramref name="newSliceBorderPx"/> when given).
    /// At runtime only for state-dependent art (pause / play ...); the rect is never touched.
    /// </summary>
    public void SetSprite(string path, float newSliceBorderPx = -1f)
    {
        if (image == null) image = GetComponent<Image>();
        if (newSliceBorderPx >= 0f) sliceBorderPx = newSliceBorderPx;
        if (sliceBorderPx > 0f) LPKit.ApplyFrame(image, path, sliceBorderPx);
        else
        {
            image.sprite = LPKit.Sprite(path);
            image.type = Image.Type.Simple;
            image.preserveAspect = false;
        }
    }

    /// <summary>Attention bump (same feel as a click release).</summary>
    public void Pulse() => punchT = 0f;

    private void ApplyTint()
    {
        CaptureRest();
        if (!restCaptured) return; // edit mode: the baked colours are the truth
        Color c = restColor * tint;
        if (!interactable) c *= LPStyle.DisabledTint;
        c.a = restColor.a * tint.a;
        if (image != null) image.color = c;
        // labels keep their style colour; only dim them when disabled
        if (label != null) label.alpha = restLabelAlpha * (interactable ? 1f : 0.7f);
    }

    // ------------------------------------------------------------------------------------------------ pointer

    public void OnPointerEnter(PointerEventData e) => hovered = true;

    public void OnPointerExit(PointerEventData e) { hovered = false; pressed = false; }

    public void OnPointerDown(PointerEventData e)
    {
        if (e.button == PointerEventData.InputButton.Right)
        {
            if (OnRightClick != null) LPUIRoot.ClaimRightTap();
            return;
        }
        if (e.button != PointerEventData.InputButton.Left) return;
        if (interactable) pressed = true;
    }

    public void OnPointerUp(PointerEventData e)
    {
        if (e.button == PointerEventData.InputButton.Left) pressed = false;
    }

    public void OnPointerClick(PointerEventData e)
    {
        if (e.button == PointerEventData.InputButton.Right)
        {
            if (OnRightClick != null && interactable) Invoke(OnRightClick);
            return;
        }
        if (e.button != PointerEventData.InputButton.Left) return;
        if (!interactable) { Invoke(OnDisabledClick); return; }
        punchT = 0f;
        Invoke(OnClick);
    }

    private static void Invoke(Action a)
    {
        if (a == null) return;
        try { a(); }
        catch (Exception ex) { Debug.LogException(ex); }
    }

    private void OnDisable()
    {
        hovered = pressed = false;
        punchT = -1f;
        shownFactor = baseScale;
        if (restCaptured) transform.localScale = restScale * baseScale;
    }

    private float shownFactor = 1f; // current feel factor on top of the rest scale

    private void Update()
    {
        CaptureRest();
        float target = baseScale * (pressed ? 0.94f : (hovered && interactable ? 1.06f : 1f));
        float k = 1f;
        if (punchT >= 0f)
        {
            punchT += Time.unscaledDeltaTime;
            float p = Mathf.Clamp01(punchT / PunchSeconds);
            k = Mathf.Lerp(1.1f, 1f, p);
            if (p >= 1f) punchT = -1f;
        }
        float next = Mathf.Lerp(shownFactor, target, 1f - Mathf.Exp(-25f * Time.unscaledDeltaTime));
        if (Mathf.Abs(next - target) < 0.001f) next = target;
        // the punch is applied on top of the eased base so it never accumulates
        float shown = punchT >= 0f ? target * k : next;
        if (Mathf.Approximately(shownFactor, shown)) return;
        shownFactor = shown;
        transform.localScale = restScale * shown;
    }
}
