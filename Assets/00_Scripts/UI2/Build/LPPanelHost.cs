using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// UI 1.0 building panel host (plan 1.6), module "BuildingPanel" (layer Panels): follows
/// <see cref="BuildingSelection.SelectionChanged"/> and shows the panel of the selected building's kind in the one wooden
/// Interaction_Box at a fixed screen position, with the Interaction_Arrow pointing at the building, which the camera moves
/// to the arrow tip ("auto moves clicked building to appropriate on-screen position"). Also: selection outline, demolish
/// tab + Delete key (LPConfirm), F = re-focus, close rules (outside press, Esc / right-tap, selection cleared, building
/// destroyed, camera panned away) and <see cref="LPUI.SetOpenPanel"/>.
///
/// Prefab layout (design px of a centred 1920x1080 "Frame", inactive while closed, pivot at the box centre for the pop-in):
/// "Arrow" (488, 580, 217, 206) under the box with its tip at (705, 718), "DemolishTab" (900, 650, 170, 50) peeking out
/// under the box, "Box" image (349, 185, 798, 491), "Wood" (403, 212, 690, 444: the only part of the box that takes
/// clicks), "CameraFocus" (830, 770: where the selected building's ground centre is put on screen) and one inactive child
/// per kind (<see cref="LPBuildingPanel"/>: Pen, Harvestry, Butchery, FeedStore, Conveyor, Dispatchery).
/// </summary>
[DefaultExecutionOrder(120)]
[DisallowMultipleComponent]
public class LPPanelHost : MonoBehaviour
{
    public static LPPanelHost Instance { get; private set; }

    // ------------------------------------------------------------------------------------------------ runtime tuning

    /// <summary>Panel closes when the building drifts this far (canvas px) from the focus point (player panned away).</summary>
    private const float DriftClosePx = 160f;
    private const float JumpSeconds = 0.35f;
    private const float DriftGraceSeconds = 0.6f;

    // ------------------------------------------------------------------------------------------------ baked references

    [SerializeField] private RectTransform frame;          // centred 1920x1080 design frame, pivot at the box centre
    [SerializeField] private CanvasGroup frameGroup;
    [SerializeField] private CanvasGroup arrowGroup;      // own group: fades in a moment after the box
    [SerializeField] private RectTransform woodRt;
    [SerializeField] private RectTransform focusPoint;
    [SerializeField] private LPButton tab;
    [SerializeField] private LPBuildingPanel[] panels;

    // ------------------------------------------------------------------------------------------------ state

    private readonly Dictionary<BuildingKind, LPBuildingPanel> panelByKind = new Dictionary<BuildingKind, LPBuildingPanel>();
    private LPRestPose frameRest;
    private string tabTooltip;

    private BuildingSelection selection;
    private BuildingSystem buildingSystem;
    private float nextResolve;

    private LPBuildingPanel current;
    private Building bound;
    private float openedAt;
    private int outlineVersion = -1;

    private Building pendingDemolish;
    private LPBuildingPanel pendingPanel;
    private float pendingUntil;

    /// <summary>The building whose panel is shown (null = closed).</summary>
    public Building Current => bound != null ? bound : null;

    public bool IsOpen => Current != null;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => Instance = null;

    // ------------------------------------------------------------------------------------------------ setup

    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
        Wire();
    }

    private void Wire()
    {
        frameRest = LPRestPose.Of(frame);
        tab.OnClick = OnDemolishClicked;
        tabTooltip = tab.Tooltip;
        LPUI.RegisterTarget(LPTargets.DemolishTab, tab.Rect);

        // the panels are inactive (their Awake has not run): wire them here, so their tutorial targets exist from the start
        foreach (var panel in panels)
        {
            if (panel == null) continue;
            try { panel.Init(this); }
            catch (System.Exception e) { Debug.LogException(e, panel); }
            panelByKind[panel.Kind] = panel;
        }
    }

    private void OnDestroy()
    {
        if (Instance != this) return;
        Instance = null;
        Unhook();
        LPUIRoot.RemoveBack(this);
        LPUIRoot.UnregisterOutsideClose(this);
        if (LPUI.OpenPanelBuilding != null && LPUI.OpenPanelBuilding == bound) LPUI.SetOpenPanel(null);
        LPUI.UnregisterTarget(LPTargets.DemolishTab);
    }

    /// <summary>The panel for a kind (null when none).</summary>
    private LPBuildingPanel PanelFor(BuildingKind kind) => panelByKind.TryGetValue(kind, out var p) ? p : null;

    // ------------------------------------------------------------------------------------------------ references

    private void Resolve()
    {
        if (selection == null)
        {
            selection = FindAnyObjectByType<BuildingSelection>();
            if (selection != null) selection.SelectionChanged += OnSelectionChanged;
        }
        if (buildingSystem == null) buildingSystem = FindAnyObjectByType<BuildingSystem>();
    }

    private void Unhook()
    {
        if (selection != null) selection.SelectionChanged -= OnSelectionChanged;
        selection = null;
    }

    private void OnSelectionChanged(Building b)
    {
        if (b == null) Hide();
        else Show(b);
    }

    // ------------------------------------------------------------------------------------------------ open / close

    /// <summary>Shows the panel of <paramref name="b"/> (switches when another one is open). Null closes.</summary>
    public void Show(Building b)
    {
        if (b == null) { Hide(); return; }
        if (b == bound) return;
        BuildingRef r = BuildingRef.Of(b);
        LPBuildingPanel next = r != null ? PanelFor(r.Kind) : null;

        DetachCurrent();
        bound = b;
        current = next;
        openedAt = Time.unscaledTime;

        if (current != null)
        {
            foreach (var panel in panelByKind.Values) panel.gameObject.SetActive(panel == current);
            try { current.Attach(b); }
            catch (System.Exception e) { Debug.LogException(e, this); }
            frame.gameObject.SetActive(true);
            frame.SetAsLastSibling();
            PlayOpen();
        }
        else frame.gameObject.SetActive(false);

        RebuildOutline();
        JumpCamera();
        LPUI.SetOpenPanel(b);
        LPUIRoot.PushBack(this, (System.Action)Close);
        LPUIRoot.RegisterOutsideClose(this, OutsideRects, Close);
    }

    private void PlayOpen()
    {
        LPAnim.Stop(frame);
        frameGroup.alpha = 0f;
        LPAnim.PopIn(frame, frameRest, 0.92f, 0.12f, LPEase.OutQuad);
        LPAnim.Fade(frameGroup, 1f, 0.12f);
        arrowGroup.alpha = 0f;
        CanvasGroup ag = arrowGroup;
        LPAnim.Delay(this, 0.08f, () => { if (ag != null) LPAnim.Fade(ag, 1f, 0.12f); });
    }

    private RectTransform[] outsideRects;

    private RectTransform[] OutsideRects()
    {
        if (outsideRects == null) outsideRects = new RectTransform[2];
        outsideRects[0] = current != null ? woodRt : null;
        outsideRects[1] = current != null ? tab.Rect : null;
        return outsideRects;
    }

    /// <summary>Closes the panel and clears the selection (outside press, Esc, demolish, drift).</summary>
    public void Close()
    {
        if (selection != null && selection.SelectedBuilding != null) selection.ClearSelection(); // raises -> Hide
        Hide();
    }

    private void Hide()
    {
        bool wasOpen = !ReferenceEquals(bound, null) || current != null;
        DetachCurrent();
        bound = null;
        current = null;
        if (frame != null) frame.gameObject.SetActive(false);
        LPUIRoot.RemoveBack(this);
        LPUIRoot.UnregisterOutsideClose(this);
        if (wasOpen) SelectionOutline.Clear();
        LPUI.SetOpenPanel(null);
    }

    private void DetachCurrent()
    {
        if (current == null) return;
        try { current.Detach(); }
        catch (System.Exception e) { Debug.LogException(e, this); }
    }

    // ------------------------------------------------------------------------------------------------ camera

    /// <summary>
    /// Screen pixel (bottom-left origin) of the baked camera focus marker at the frame's REST scale (the pop-in scales the
    /// frame around its pivot; undo that so a jump during the animation aims at the final spot). Overlay canvas: world = screen.
    /// </summary>
    private Vector2 FocusScreen()
    {
        Vector3 pivot = frame.position;
        float k = frame.localScale.x > 0f ? frameRest.Scale.x / frame.localScale.x : 1f;
        return pivot + (focusPoint.position - pivot) * k;
    }

    private Vector3 GroundCentre(Building b)
    {
        BuildingRef r = BuildingRef.Of(b);
        Vector3 c = r != null ? r.WorldBounds.center : b.transform.position;
        c.y = b.transform.position.y;
        return c;
    }

    /// <summary>Moves the camera so the building's ground centre sits at the arrow tip (keeps the zoom).</summary>
    private void JumpCamera()
    {
        if (bound == null || current == null || CameraRig.Instance == null) return;
        // JumpToScreen expects 1920x1080 reference px of the SCREEN (top-left origin)
        Vector2 screen = FocusScreen();
        float w = Mathf.Max(1, Screen.width), h = Mathf.Max(1, Screen.height);
        var reference = new Vector2(screen.x / w * 1920f, (1f - screen.y / h) * 1080f);
        CameraRig.Instance.JumpToScreen(GroundCentre(bound), reference, JumpSeconds);
        openedAt = Time.unscaledTime;
    }

    private bool settled;
    private Vector2 settledPos;

    /// <summary>
    /// True when the player moved the camera so far that the arrow no longer points at the building. Measured from where
    /// the building settled after the jump (the camera bounds may stop it short of the focus point).
    /// </summary>
    private bool DriftedAway()
    {
        if (current == null || bound == null) return false;
        var rig = CameraRig.Instance;
        if (rig == null || rig.IsJumping || Time.unscaledTime - openedAt < DriftGraceSeconds) { settled = false; return false; }
        if (!LPUIRoot.WorldToRef(GroundCentre(bound), out Vector2 p)) return true;
        if (!settled)
        {
            settled = true;
            Vector2 focus = LPUIRoot.ScreenToRef(FocusScreen());
            // normally the focus point; if the camera could not get there, wherever it stopped
            settledPos = (p - focus).sqrMagnitude <= DriftClosePx * DriftClosePx ? focus : p;
            return false;
        }
        return (p - settledPos).sqrMagnitude > DriftClosePx * DriftClosePx;
    }

    // ------------------------------------------------------------------------------------------------ outline

    private void RebuildOutline()
    {
        outlineVersion = ConveyorNetwork.Version;
        if (bound == null) { SelectionOutline.Clear(); return; }
        IList<GameObject> roots = null;
        if (current != null)
        {
            try { roots = current.OutlineRoots(); }
            catch (System.Exception e) { Debug.LogException(e, this); }
        }
        if (roots == null) roots = new List<GameObject> { bound.gameObject };
        SelectionOutline.Show(roots);
    }

    // ------------------------------------------------------------------------------------------------ demolish

    private void OnDemolishClicked()
    {
        if (current == null || bound == null) return;
        if (selection == null) Resolve();
        string blocker = null;
        try { blocker = current.DemolishBlocker(selection); }
        catch (System.Exception e) { Debug.LogException(e, this); }
        if (blocker != null)
        {
            LPUI.Banner(ShortBlocker(bound), LPBannerKind.Bad);
            tab.Pulse();
            return;
        }
        int refund = current.DemolishRefund(selection);
        string name = current.DisplayName;
        string text = "Demolish " + name + "?\n" + (refund > 0 ? LPNames.Money(refund) + " back." : "No refund.");
        Building b = bound;
        LPBuildingPanel p = current;
        LPConfirm.Show(text, () =>
        {
            // run once input is free again (a modal answer blocks world actions for a frame)
            pendingDemolish = b;
            pendingPanel = p;
            pendingUntil = Time.unscaledTime + 1f;
        }, null, "Demolish", "Keep");
    }

    private static string ShortBlocker(Building b)
    {
        BuildingRef r = BuildingRef.Of(b);
        if (r != null && r.Kind == BuildingKind.Pen) return "EMPTY THE PEN FIRST";
        return "CAN'T DEMOLISH THAT NOW";
    }

    private void RunPendingDemolish()
    {
        if (pendingDemolish == null && pendingPanel == null) return;
        if (pendingDemolish == null || Time.unscaledTime > pendingUntil) { pendingDemolish = null; pendingPanel = null; return; }
        if (InputGate.HotkeysBlocked || LPConfirm.IsOpen) return;
        Building b = pendingDemolish;
        LPBuildingPanel p = pendingPanel;
        pendingDemolish = null;
        pendingPanel = null;
        if (selection == null) Resolve();
        if (selection == null) return;
        bool wasBound = b == bound && p == current;
        try
        {
            if (wasBound) p.Demolish(selection);
            else selection.TryDemolish(b, out _, false);
        }
        catch (System.Exception e) { Debug.LogException(e, this); }
        if (bound == null || bound == b) Hide();
    }

    // ------------------------------------------------------------------------------------------------ update

    private static bool Modified(Keyboard kb) =>
        kb.ctrlKey.isPressed || kb.altKey.isPressed || kb.leftMetaKey.isPressed || kb.rightMetaKey.isPressed;

    private bool HotkeysAllowed(Keyboard kb) =>
        kb != null && !Modified(kb) && !InputGate.HotkeysBlocked && !LPConfirm.IsOpen && !LPCrisis.IsOpen
        && (buildingSystem == null || (!buildingSystem.isPlacing && !buildingSystem.IsPlacingBelts));

    private void Update()
    {
        if ((selection == null || buildingSystem == null) && Time.unscaledTime >= nextResolve)
        {
            nextResolve = Time.unscaledTime + 1f;
            Resolve();
        }

        RunPendingDemolish();

        if (ReferenceEquals(bound, null)) return;
        if (bound == null) { Close(); return; } // destroyed elsewhere

        SelectionOutline.Tick();
        if (outlineVersion != ConveyorNetwork.Version) RebuildOutline();

        if (current != null)
        {
            try { current.Tick(); }
            catch (System.Exception e) { Debug.LogException(e, this); }
            if (bound == null) return;
            string blocker = null;
            try { blocker = current.DemolishBlocker(selection); }
            catch (System.Exception e) { Debug.LogException(e, this); }
            tab.Tint = blocker == null ? Color.white : LPStyle.DisabledTint;
            tab.Tooltip = blocker == null ? tabTooltip : blocker;
        }

        if (DriftedAway()) { Close(); return; }

        Keyboard kb = Keyboard.current;
        if (!HotkeysAllowed(kb)) return;
        if (kb.deleteKey.wasPressedThisFrame || kb.backspaceKey.wasPressedThisFrame)
        {
            if (current != null) OnDemolishClicked();
            return;
        }
        if (kb[GameKeys.Frame].wasPressedThisFrame) { JumpCamera(); return; }
        if (current != null)
        {
            try { current.HandleKeys(kb); }
            catch (System.Exception e) { Debug.LogException(e, this); }
        }
    }
}
