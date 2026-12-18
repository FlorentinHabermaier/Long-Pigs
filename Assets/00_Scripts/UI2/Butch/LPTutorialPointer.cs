using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Tutorial pointer (plan 1.10): a pulsing ring (generated sprite <c>UI/Generated/Ring</c>, 1.25 x the target size, alpha 0.4..1 of the
/// baked colour at 1.5 Hz) plus a small <c>boxes/Interaction_Arrow</c> bobbing at the target's upper left (mirrored to
/// the upper right when the target sits at the left screen edge, e.g. the hammer).
/// Targets: a UI id registered with <see cref="LPUI.RegisterTarget"/> (<see cref="LPTargets"/>) or a world
/// <see cref="Building"/> (projected every frame, ring 140 px).
/// Module "TutorialPointer" (layer Top, no raycaster, never takes clicks; prefab
/// <c>Assets/03_Prefabs/UI/TutorialPointer.prefab</c>). Prefab layout: CanvasGroup on the root (alpha 0), "Ring" (top-left
/// anchor, centre pivot, inactive) and "Arrow" (100x95, top-left anchor, pivot at the arrow tip, inactive). At runtime
/// the ring follows the target's position and size, the arrow only moves and mirrors (its baked size and art stay).
/// Hidden while a menu, the end screen, a crisis prompt or a confirm is open, while the target is missing / inactive /
/// faded out, or while a world target is behind the camera. Used by <see cref="TutorialDirector"/>.
/// </summary>
[DefaultExecutionOrder(900)]
[DisallowMultipleComponent]
public class LPTutorialPointer : MonoBehaviour
{
    public static LPTutorialPointer Instance { get; private set; }

    // ------------------------------------------------------------------ pointer behaviour (design px)
    private const float RingScale = 1.25f;
    private const float RingMin = 64f;
    private const float WorldRing = 140f;
    private const float PulseHz = 1.5f;
    private const float BobHz = 1.6f, BobPx = 10f;
    private const float FadeInSeconds = 0.2f;
    private const float ScreenMargin = 24f;

    // ------------------------------------------------------------------ baked views
    [SerializeField] private CanvasGroup group;
    [SerializeField] private Image ring;
    [SerializeField] private RectTransform arrow;

    // ------------------------------------------------------------------ state
    private string targetId;
    private Building worldTarget;
    private bool hasTarget;
    private float shownFor;
    private Color ringColor;                     // baked colour, the pulse scales its alpha
    private Vector3 arrowScale;                  // baked scale, mirrored on x near the left edge
    private readonly Vector3[] corners = new Vector3[4];

    /// <summary>True when a target is set (it may still be hidden, e.g. while a menu is open).</summary>
    public bool HasTarget => hasTarget;
    /// <summary>True when the pointer is drawn this frame.</summary>
    public bool IsVisible => gameObject.activeSelf && group.alpha > 0.01f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => Instance = null;

    // ------------------------------------------------------------------ static API

    /// <summary>The scene's pointer module (null, with an error, when the scene has none).</summary>
    public static LPTutorialPointer Ensure() => Instance != null ? Instance : LPUIModules.Ensure<LPTutorialPointer>();

    /// <summary>Points at a registered UI element (null / empty = hide).</summary>
    public static void PointAt(string id)
    {
        if (string.IsNullOrEmpty(id)) { Hide(); return; }
        var p = Ensure();
        if (p != null) p.SetTarget(id, null);
    }

    /// <summary>Points at a building in the world (null = hide).</summary>
    public static void PointAt(Building building)
    {
        if (building == null) { Hide(); return; }
        var p = Ensure();
        if (p != null) p.SetTarget(null, building);
    }

    /// <summary>Removes the target (no-op when the pointer was never created).</summary>
    public static void Hide()
    {
        if (Instance != null) Instance.SetTarget(null, null);
    }

    // ------------------------------------------------------------------ lifecycle

    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
        Wire();
    }

    /// <summary>Captures the baked ring colour and arrow scale; starts hidden.</summary>
    private void Wire()
    {
        ringColor = ring.color;
        arrowScale = arrow.localScale;
        ApplyVisible(false);
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    private void SetTarget(string id, Building building)
    {
        bool changed = id != targetId || !ReferenceEquals(building, worldTarget);
        targetId = id;
        worldTarget = building;
        hasTarget = !string.IsNullOrEmpty(id) || building != null;
        if (changed) shownFor = 0f;
        if (!hasTarget) ApplyVisible(false);
    }

    // ------------------------------------------------------------------ per frame

    private void LateUpdate()
    {
        if (!hasTarget || Suppressed() || !TryGetTargetRect(out Rect r))
        {
            ApplyVisible(false);
            shownFor = 0f;
            return;
        }

        ApplyVisible(true);
        shownFor += Time.unscaledDeltaTime;
        float t = Time.unscaledTime;

        // ring: 1.25 x target, centred on it (top-left anchor: anchored = (x, -y)), pulsing alpha 0.4 .. 1
        float rw = Mathf.Max(RingMin, r.width * RingScale);
        float rh = Mathf.Max(RingMin, r.height * RingScale);
        float cx = r.center.x, cy = r.center.y;
        RectTransform ringRt = ring.rectTransform;
        ringRt.sizeDelta = new Vector2(rw, rh);
        ringRt.anchoredPosition = new Vector2(cx, -cy);
        float pulse = 0.5f + 0.5f * Mathf.Sin(t * PulseHz * 2f * Mathf.PI);
        Color c = ringColor;
        c.a = ringColor.a * Mathf.Lerp(0.4f, 1f, pulse);
        ring.color = c;

        // arrow: tip at the ring's upper left (mirrored to the upper right near the left screen edge)
        float left = cx - rw * 0.5f, right = cx + rw * 0.5f, top = cy - rh * 0.5f;
        float tipY = top + rh * 0.3f;
        bool mirror = left - arrow.rect.width < ScreenMargin;
        float tipX = mirror ? right - 6f : left + 6f;
        float bob = Mathf.Abs(Mathf.Sin(t * BobHz * Mathf.PI)) * BobPx;
        float dirX = mirror ? 1f : -1f;
        arrow.anchoredPosition = new Vector2(tipX + dirX * bob, -(tipY - bob * 0.6f));
        float sx = Mathf.Abs(arrowScale.x);
        arrow.localScale = new Vector3(mirror ? -sx : sx, arrowScale.y, arrowScale.z);

        group.alpha = Mathf.Clamp01(shownFor / FadeInSeconds);
    }

    private static bool Suppressed()
    {
        if (InputGate.MenuOpen) return true;
        if (LPUI.EndScreenShowing) return true;
        if (LPCrisis.IsOpen) return true;
        if (LPConfirm.IsOpen) return true;
        return false;
    }

    /// <summary>Target rect in canvas units, origin top-left, y down.</summary>
    private bool TryGetTargetRect(out Rect r)
    {
        r = default;
        if (!string.IsNullOrEmpty(targetId))
        {
            RectTransform rt = LPUI.FindTarget(targetId);
            if (rt == null || FadedOut(rt)) return false;
            rt.GetWorldCorners(corners);
            Canvas canvas = rt.GetComponentInParent<Canvas>();
            Camera cam = null;
            if (canvas != null)
            {
                Canvas rc = canvas.rootCanvas;
                if (rc != null && rc.renderMode != RenderMode.ScreenSpaceOverlay) cam = rc.worldCamera;
            }
            Vector2 a = LPUIRoot.ScreenToRef(RectTransformUtility.WorldToScreenPoint(cam, corners[0]));
            Vector2 b = LPUIRoot.ScreenToRef(RectTransformUtility.WorldToScreenPoint(cam, corners[2]));
            float xMin = Mathf.Min(a.x, b.x), xMax = Mathf.Max(a.x, b.x);
            float yMin = Mathf.Min(a.y, b.y), yMax = Mathf.Max(a.y, b.y);
            if (xMax - xMin < 1f || yMax - yMin < 1f) return false;
            r = Rect.MinMaxRect(xMin, yMin, xMax, yMax);
            return true;
        }

        if (worldTarget != null)
        {
            Vector3 top = worldTarget.GetUIAnchorPosition();
            Vector3 mid = Vector3.Lerp(worldTarget.transform.position, top, 0.5f);
            if (!LPUIRoot.WorldToRef(mid, out Vector2 p)) return false;
            Vector2 size = LPUIRoot.CanvasSize;
            float m = WorldRing * 0.5f + ScreenMargin;
            p.x = Mathf.Clamp(p.x, m, Mathf.Max(m, size.x - m));
            p.y = Mathf.Clamp(p.y, m, Mathf.Max(m, size.y - m));
            r = new Rect(p.x - WorldRing * 0.5f / RingScale, p.y - WorldRing * 0.5f / RingScale,
                WorldRing / RingScale, WorldRing / RingScale);
            return true;
        }
        return false;
    }

    /// <summary>True when a parent CanvasGroup hides the target (e.g. the build list fading out).</summary>
    private static bool FadedOut(Transform t)
    {
        for (Transform p = t; p != null; p = p.parent)
        {
            var g = p.GetComponent<CanvasGroup>();
            if (g != null && g.alpha < 0.05f) return true;
            if (g != null && g.ignoreParentGroups) break;
        }
        return false;
    }

    private void ApplyVisible(bool on)
    {
        if (ring.gameObject.activeSelf != on) ring.gameObject.SetActive(on);
        if (arrow.gameObject.activeSelf != on) arrow.gameObject.SetActive(on);
        if (!on) group.alpha = 0f;
    }
}
