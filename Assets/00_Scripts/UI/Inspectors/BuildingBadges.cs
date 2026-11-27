using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// World-space status badges above every building (ui-spec 10, audit A8-4, C3-1, D10-1, D11-1).
///
/// One badge per building = its highest-priority state from <see cref="BuildingStatus"/> (the same evaluation the
/// inspector header chip uses, so world and panel always agree). Plate 40x40 with a 32 px status icon in the status
/// colour (icon + colour, never colour alone), a counter ("3"), an optional progress ring, and a small conveyor-chevron
/// corner when the building is automated. Constant screen size (drawn on the UIRoot WorldMarkers layer).
///
/// Click = select (same as clicking the building, bigger target). Hover = tooltip with the exact numbers.
/// Badges hide under HUD panels (UIRoot.Reserved), fade to 50 % when zoomed far out; warn/bad states never fade.
/// Feed Store and conveyor tiles get no badge (shop / belts flash on their own).
/// </summary>
[DisallowMultipleComponent]
public class BuildingBadges : MonoBehaviour
{
    private const float PlateSize = 40f;
    private const float RingSize = 46f;
    private const float WorldLift = 1.2f;
    private const float FadeDistance = 30f;

    private class Badge
    {
        public BuildingRef Ref;
        public RectTransform Root;
        public CanvasGroup Group;
        public Image Ring, Plate, Icon, Corner;
        public RectTransform CountPlate;
        public TextMeshProUGUI Count;
        public UITooltip Tip;
        public BuildingState State;
        public bool Urgent;
        public bool Seen;
    }

    private InspectorUI shell;
    private RectTransform layer;
    private readonly Dictionary<Building, Badge> badges = new Dictionary<Building, Badge>();
    private readonly List<Building> remove = new List<Building>();
    private readonly Stack<Badge> pool = new Stack<Badge>();
    private float nextScan, nextState;

    public static BuildingBadges Ensure(InspectorUI shell)
    {
        var b = shell.GetComponent<BuildingBadges>();
        if (b == null) b = shell.gameObject.AddComponent<BuildingBadges>();
        b.shell = shell;
        return b;
    }

    private void Awake() => layer = UIRoot.Layer(UILayer.WorldMarkers);

    private void Update()
    {
        float now = Time.unscaledTime;
        if (now >= nextScan) { nextScan = now + 1f; Scan(); }
        if (now >= nextState) { nextState = now + 0.25f; RefreshStates(); }
    }

    private void LateUpdate() => Position();

    // ------------------------------------------------------------------ registry

    private void Scan()
    {
        foreach (var kv in badges) kv.Value.Seen = false;
        var all = FindObjectsByType<Building>(FindObjectsSortMode.None);
        foreach (var b in all)
        {
            if (b == null || !b.gameObject.activeInHierarchy) continue;
            if (b.GetComponentInParent<BuildingPreview>(true) != null) continue;
            BuildingRef r = BuildingRef.Of(b);
            if (r == null || r.Kind == BuildingKind.Unknown || r.Kind == BuildingKind.FeedStore || r.Kind == BuildingKind.Belt) continue;
            if (r.Pen != null && r.Pen.IsPreview) continue;
            if (!badges.TryGetValue(b, out Badge badge))
            {
                badge = pool.Count > 0 ? pool.Pop() : Create();
                badge.Ref = r;
                badge.Root.gameObject.SetActive(true);
                badges[b] = badge;
            }
            badge.Seen = true;
        }
        remove.Clear();
        foreach (var kv in badges) if (kv.Key == null || !kv.Value.Seen) remove.Add(kv.Key);
        foreach (var k in remove)
        {
            Badge badge = badges[k];
            badges.Remove(k);
            badge.Ref = null;
            badge.Root.gameObject.SetActive(false);
            pool.Push(badge);
        }
        BuildingRef.Prune();
    }

    private Badge Create()
    {
        var b = new Badge();
        b.Root = UITheme.Rect(layer, "Badge");
        b.Root.anchorMin = b.Root.anchorMax = new Vector2(0.5f, 0.5f);
        b.Root.pivot = new Vector2(0.5f, 0f);
        b.Root.sizeDelta = new Vector2(RingSize, RingSize);
        b.Group = b.Root.gameObject.AddComponent<CanvasGroup>();

        var ringRt = UITheme.Rect(b.Root, "Ring");
        UITheme.Place(ringRt, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(RingSize, RingSize));
        b.Ring = ringRt.gameObject.AddComponent<Image>();
        b.Ring.sprite = UITheme.CircleSprite();
        b.Ring.type = Image.Type.Filled;
        b.Ring.fillMethod = Image.FillMethod.Radial360;
        b.Ring.fillOrigin = (int)Image.Origin360.Top;
        b.Ring.fillClockwise = true;
        b.Ring.raycastTarget = false;

        b.Plate = UITheme.Box(b.Root, "Plate", UITheme.BgPanel, UITheme.RadiusMedium + 2, true, true);
        UITheme.Place(b.Plate.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(PlateSize, PlateSize));
        var relay = b.Plate.gameObject.AddComponent<UIPointerRelay>();
        Badge captured = b;
        relay.Click = () => OnBadgeClicked(captured);
        b.Tip = UITheme.Tooltip(b.Plate.gameObject, "", () => captured.State.Line);

        b.Icon = UITheme.Icon(b.Plate.transform, UIIcon.Check, UITheme.IconBadge);
        UITheme.Place(b.Icon.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(UITheme.IconBadge, UITheme.IconBadge));

        b.Corner = UITheme.Icon(b.Root, UIIcon.Automated, 16f, UITheme.Info, "Automated");
        UITheme.Place(b.Corner.rectTransform, new Vector2(0f, 1f), new Vector2(0.5f, 0.5f), new Vector2(2f, -2f), new Vector2(16f, 16f));

        var countBg = UITheme.Box(b.Root, "Count", UITheme.BgRaised, UITheme.RadiusSmall, false, false);
        b.CountPlate = countBg.rectTransform;
        UITheme.Place(b.CountPlate, new Vector2(1f, 0.5f), new Vector2(0f, 0.5f), new Vector2(2f, 0f), new Vector2(28f, 22f));
        b.Count = UITheme.Label(countBg.transform, "", UITheme.SizeBadge, UITheme.Text, true, TextAlignmentOptions.Center, "N");
        UITheme.Stretch(b.Count.rectTransform, 3f, 0f, 3f, 0f);
        return b;
    }

    private void OnBadgeClicked(Badge b)
    {
        if (b == null || b.Ref == null || b.Ref.Building == null) return;
        if (InputGate.BlockingModalOpen) return;
        var sel = shell != null ? shell.Selection : FindAnyObjectByType<BuildingSelection>();
        if (sel != null) sel.Select(b.Ref.Building);
    }

    // ------------------------------------------------------------------ state (4 Hz)

    private void RefreshStates()
    {
        foreach (var kv in badges)
        {
            Badge b = kv.Value;
            if (b.Ref == null || b.Ref.Building == null) continue;
            BuildingState s;
            try { s = BuildingStatus.Evaluate(b.Ref); }
            catch (System.Exception) { continue; }
            b.State = s;
            Color c = UITheme.StatusColor(s.Status);
            b.Urgent = s.Status == UIStatus.Starving || s.Status == UIStatus.Sick || s.Status == UIStatus.Blocked || s.Status == UIStatus.OverCapacity;

            b.Icon.sprite = UITheme.IconSprite(UITheme.StatusIcon(s.Status));
            if (b.Icon.color != c) b.Icon.color = c;
            bool ring = s.Progress >= 0f;
            if (b.Ring.enabled != ring) b.Ring.enabled = ring;
            if (ring) { b.Ring.fillAmount = Mathf.Clamp01(s.Progress); b.Ring.color = c; }
            if (b.Corner.enabled != s.Automated) b.Corner.enabled = s.Automated;

            bool showCount = s.Count > 0;
            if (b.CountPlate.gameObject.activeSelf != showCount) b.CountPlate.gameObject.SetActive(showCount);
            if (showCount)
            {
                string n = s.Count > 99 ? "99+" : s.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
                if (b.Count.text != n)
                {
                    b.Count.text = n;
                    b.CountPlate.sizeDelta = new Vector2(Mathf.Max(24f, b.Count.GetPreferredValues(n).x + 10f), 22f);
                }
            }
            b.Tip.Title = InspectorNames.Of(b.Ref) + " - " + BuildingStatus.Word(s.Status, b.Ref.Kind);
        }
    }

    // ------------------------------------------------------------------ position (every frame, no strings)

    private void Position()
    {
        Camera cam = Camera.main;
        if (cam == null || layer == null) return;
        float dist = CameraRig.Instance != null ? CameraRig.Instance.Distance : 0f;
        bool far = dist > FadeDistance;
        Building selected = shell != null ? shell.Current : null;
        bool modal = InputGate.BlockingModalOpen;
        var bs = shell != null ? shell.BuildingSystem : null;
        bool placing = bs != null && (bs.isPlacing || bs.IsPlacingBelts); // badges never eat placement clicks

        foreach (var kv in badges)
        {
            Badge b = kv.Value;
            if (b.Ref == null || b.Ref.Building == null) continue;
            bool visible = b.State.Show && !modal;
            Vector3 s = Vector3.zero;
            if (visible)
            {
                s = cam.WorldToScreenPoint(b.Ref.Anchor + Vector3.up * WorldLift);
                visible = s.z > 0f && s.x >= -40f && s.y >= -40f && s.x <= Screen.width + 40f && s.y <= Screen.height + 40f
                          && !UIRoot.IsReserved(new Vector2(s.x, s.y + 20f * UIRoot.Scale));
            }
            if (b.Root.gameObject.activeSelf != visible) b.Root.gameObject.SetActive(visible);
            if (!visible) continue;

            RectTransformUtility.ScreenPointToLocalPointInRectangle(layer, s, null, out Vector2 local);
            b.Root.anchoredPosition = local;
            float scale = kv.Key == selected ? 1.2f : 1f;
            if (!Mathf.Approximately(b.Root.localScale.x, scale)) b.Root.localScale = new Vector3(scale, scale, 1f);
            float alpha = far && !b.Urgent ? 0.5f : 1f;
            if (placing) alpha = Mathf.Min(alpha, 0.6f);
            if (!Mathf.Approximately(b.Group.alpha, alpha)) b.Group.alpha = alpha;
            if (b.Group.blocksRaycasts == placing) b.Group.blocksRaycasts = !placing;
        }
    }
}
