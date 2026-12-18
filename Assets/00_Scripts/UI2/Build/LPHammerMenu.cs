using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Hammer button + build list (plan 1.5, "UI - Interaction.png" left side), child module "HammerMenu" of the BuildUI
/// prefab (layer Hud). Team change 2026-12-17: hammer in the bottom-left corner (fully on screen), the list unfolds
/// UPWARDS from it (entry 0 = Pen right above the hammer).
/// Prefab layout: "Menu" (1920x1080, BottomLeft anchor and pivot, so it sticks to and shrinks towards the bottom-left
/// corner) holding "HammerHolder" (x 4, y 910, 160x160; the baked spot is the closed position, it slides 18 px right
/// while out) with the button "Hammer", and the inactive "EntryTemplate" (<see cref="LPBuildEntry"/>, slot 0 at
/// x 2, y 804). Runtime entries are clones of the template, <see cref="entrySpacing"/> apart upwards in catalog order
/// (= hotkeys 1..6); they slide in from 132 px left of their slot with a 0.03 s stagger.
///  - Click an entry = BuildingSystem.BeginPlacement, the list closes, the hammer stays out while placing.
///  - "Build menu closes when clicked elsewhere" (outside press), Esc / right-tap, Q toggles.
/// Writes <see cref="LPUI.BuildMenuOpen"/>; registers the tutorial targets "build.hammer" and "build.entry.&lt;Kind&gt;".
/// </summary>
[DefaultExecutionOrder(110)]
[DisallowMultipleComponent]
public class LPHammerMenu : MonoBehaviour
{
    // runtime motion, relative to the baked poses
    private const float HammerOutShift = 18f;         // hammer out = 18 px right of its baked (closed) spot
    private const float EntryHiddenShift = -132f;     // a closed entry waits 132 px left of its slot
    private const float SlideSeconds = 0.18f, Stagger = 0.03f;
    private const int MaxEntries = 6;
    /// <summary>Space kept free above the top entry when the menu shrinks to fit a low canvas.</summary>
    private const float FitMargin = 10f;

    public static LPHammerMenu Instance { get; private set; }

    [SerializeField] private RectTransform menu;
    [SerializeField] private RectTransform hammerHolder;   // slides; the button inside animates its own scale
    [SerializeField] private LPButton hammer;
    [SerializeField] private LPBuildEntry entryTemplate;
    [Tooltip("Vertical distance between two build entries (canvas px, upwards).")]
    [SerializeField] private float entrySpacing = 106f;

    private readonly List<LPBuildEntry> entries = new List<LPBuildEntry>();
    private LPRestPose menuRest, hammerRest, entryRest;
    private float listHeight;
    private BuildingSystem buildingSystem;
    private float nextResolve, nextRefresh;
    private bool open;
    private bool hammerOut;
    private static Key ToggleKey => GameKeys.BuildMenu;

    /// <summary>True while the build list is shown.</summary>
    public bool IsOpen => open;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => Instance = null;

    // ------------------------------------------------------------------------------------------------ life cycle

    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
        Wire();
    }

    private void Wire()
    {
        menuRest = LPRestPose.Of(menu);
        hammerRest = LPRestPose.Of(hammerHolder);
        entryRest = LPRestPose.Of(entryTemplate.Holder);
        // height a full list uses above the menu's bottom edge: top of the highest slot + margin (menu-local, unscaled)
        RectTransform t = entryTemplate.Holder;
        listHeight = t.localPosition.y + t.rect.yMax - menu.rect.yMin + entrySpacing * (MaxEntries - 1) + FitMargin;

        hammer.OnClick = Toggle;
        LPTooltip.Attach(hammer.gameObject, () => "Build (" + GameKeys.Name(ToggleKey) + ")");
        LPUI.RegisterTarget(LPTargets.Hammer, hammer.Rect);
    }

    private void OnDestroy()
    {
        if (Instance != this) return;
        Instance = null;
        LPUIRoot.RemoveBack(this);
        LPUIRoot.UnregisterOutsideClose(this);
        LPUI.UnregisterTarget(LPTargets.Hammer);
        foreach (var e in entries) if (e != null) LPUI.UnregisterTarget(LPTargets.BuildEntry(e.Kind));
        if (open) LPUI.BuildMenuOpen = false;
    }

    private void Resolve()
    {
        if (buildingSystem != null) return;
        buildingSystem = FindAnyObjectByType<BuildingSystem>();
        if (buildingSystem == null) return;
        Rebuild();
    }

    // ------------------------------------------------------------------------------------------------ entries

    private void Rebuild()
    {
        foreach (var e in entries)
            if (e != null)
            {
                LPUI.UnregisterTarget(LPTargets.BuildEntry(e.Kind));
                LPAnim.Stop(e.Holder);
                Destroy(e.gameObject);
            }
        entries.Clear();
        if (buildingSystem == null) return;

        IReadOnlyList<BuildingData> catalog = buildingSystem.Catalog;
        int slot = 0;
        for (int i = 0; i < catalog.Count && slot < MaxEntries; i++)
        {
            BuildingData d = catalog[i];
            BuildingKind kind = LPBuildEntry.KindOf(d);
            if (d == null || kind == BuildingKind.Unknown) continue;

            int hk = buildingSystem.GetHotkey(d);
            string tip = LPBuildEntry.Description(kind);
            if (hk > 0) tip = (tip != null ? tip + " " : "") + "(" + hk + ")";

            var e = LPKit.CloneTemplate(entryTemplate, "Entry " + LPNames.BuildingKey(kind));
            e.transform.SetAsLastSibling();   // later entries draw on top (the gold outline overlaps the next tile)
            e.Bind(d, kind, tip);
            e.Button.OnClick = () => OnEntryClicked(e);
            LPUI.RegisterTarget(LPTargets.BuildEntry(kind), e.Button.Rect);
            e.Holder.anchoredPosition = SlotPosition(slot) + (open ? Vector2.zero : HiddenOffset);
            if (!open) e.gameObject.SetActive(false);
            entries.Add(e);
            slot++;
        }
        RefreshEntries();
    }

    /// <summary>Rest position of list slot <paramref name="slot"/> (0 = right above the hammer), from the baked template.</summary>
    private Vector2 SlotPosition(int slot) => entryRest.Position + new Vector2(0f, entrySpacing * slot);

    private static Vector2 HiddenOffset => new Vector2(EntryHiddenShift, 0f);

    private void OnEntryClicked(LPBuildEntry e)
    {
        if (e == null || buildingSystem == null) return;
        bool wasPlacingThis = buildingSystem.ActivePlacement == e.Data;
        Close();
        // BeginPlacement with the running entry toggles it off; clicking the running entry keeps it running instead.
        if (!wasPlacingThis) buildingSystem.BeginPlacement(e.Data);
        UpdateHammer();
    }

    private void RefreshEntries()
    {
        nextRefresh = Time.unscaledTime + 0.2f;
        if (buildingSystem == null) return;
        BuildingData placing = buildingSystem.ActivePlacement;
        foreach (var e in entries)
            if (e != null) e.Refresh(buildingSystem.CanAffordData(e.Data), placing != null && placing == e.Data);
    }

    // ------------------------------------------------------------------------------------------------ open / close

    public void Toggle()
    {
        if (open) Close();
        else Open();
    }

    public void Open()
    {
        if (open) return;
        if (buildingSystem == null) Resolve();
        open = true;
        LPUI.BuildMenuOpen = true;
        for (int i = 0; i < entries.Count; i++)
        {
            var e = entries[i];
            if (e == null) continue;
            e.gameObject.SetActive(true);
            RectTransform h = e.Holder;
            LPAnim.Stop(h);
            Vector2 to = SlotPosition(i);
            h.anchoredPosition = to + HiddenOffset;
            LPAnim.Delay(h, Stagger * i, () => { if (h != null) LPAnim.Slide(h, to, SlideSeconds, LPEase.OutBack); });
        }
        RefreshEntries();
        UpdateHammer();
        LPUIRoot.PushBack(this, (System.Action)Close);
        LPUIRoot.RegisterOutsideClose(this, OutsideRects, Close);
    }

    public void Close()
    {
        if (!open) return;
        open = false;
        LPUI.BuildMenuOpen = false;
        LPUIRoot.RemoveBack(this);
        LPUIRoot.UnregisterOutsideClose(this);
        for (int i = 0; i < entries.Count; i++)
        {
            var e = entries[i];
            if (e == null) continue;
            RectTransform h = e.Holder;
            GameObject go = e.gameObject;
            LPAnim.Stop(h);
            Vector2 to = SlotPosition(i) + HiddenOffset;
            LPAnim.Slide(h, to, 0.12f, LPEase.InQuad, () => { if (go != null && !open) go.SetActive(false); });
        }
        UpdateHammer();
    }

    private RectTransform[] outsideRects;

    private RectTransform[] OutsideRects()
    {
        int n = entries.Count + 1;
        if (outsideRects == null || outsideRects.Length != n) outsideRects = new RectTransform[n];
        outsideRects[0] = hammer != null ? hammer.Rect : null;
        for (int i = 0; i < entries.Count; i++) outsideRects[i + 1] = entries[i] != null ? entries[i].Button.Rect : null;
        return outsideRects;
    }

    /// <summary>Hammer is out while the list is open or a placement runs.</summary>
    private void UpdateHammer()
    {
        bool placing = buildingSystem != null && (buildingSystem.isPlacing || buildingSystem.IsPlacingBelts);
        bool want = open || placing;
        if (want == hammerOut) return;
        hammerOut = want;
        Vector2 to = hammerRest.Position + new Vector2(want ? HammerOutShift : 0f, 0f);
        LPAnim.Slide(hammerHolder, to, SlideSeconds, LPEase.OutQuad);
    }

    // ------------------------------------------------------------------------------------------------ fit

    /// <summary>
    /// A full list needs <see cref="listHeight"/> (816 px at the default layout) above the bottom edge. On canvases lower
    /// than that (UI scale above ~130 % at 16:9) the top entry would leave the screen: shrink the whole hammer + list
    /// towards the bottom-left corner (the menu's pivot), relative to its baked scale.
    /// </summary>
    private void FitHeight()
    {
        float h = LPUIRoot.CanvasSize.y;
        float k = h > 1f && listHeight > 1f ? Mathf.Clamp(Mathf.Min(1f, (h - FitMargin) / listHeight), 0.5f, 1f) : 1f;
        Vector3 want = menuRest.Scale * k;
        if (menu.localScale != want) menu.localScale = want;
    }

    // ------------------------------------------------------------------------------------------------ update

    private void Update()
    {
        if (buildingSystem == null && Time.unscaledTime >= nextResolve)
        {
            nextResolve = Time.unscaledTime + 1f;
            Resolve();
        }

        UpdateHammer();
        FitHeight();
        if (Time.unscaledTime >= nextRefresh) RefreshEntries();

        var kb = Keyboard.current;
        if (kb == null || InputGate.HotkeysBlocked || LPConfirm.IsOpen || LPCrisis.IsOpen) return;
        if (kb.ctrlKey.isPressed || kb.altKey.isPressed || kb.leftMetaKey.isPressed || kb.rightMetaKey.isPressed) return;
        if (kb[ToggleKey].wasPressedThisFrame) Toggle();
    }
}
