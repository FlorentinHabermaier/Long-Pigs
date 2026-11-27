using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// ONE inspector for whatever is selected (ui-spec 7.8, audit D5-1, A4-1, A4-2): bottom-right, 460 wide, never above
/// y 584 at 1080p (so it never overlaps the order column), built from the UITheme kit on the UIRoot "Panels" layer.
///
/// Shell: header (icon, title, act subtitle, state chip from <see cref="BuildingStatus"/> - the same state the world
/// badge shows -, demolish with confirm + refund, close), scrolling body, footer with the 1-3 primary actions at fixed
/// positions per building type. Views live in UI/Inspectors (Pen, Butcher, Plant, Feed Store, Conveyor, Dock).
///
/// Rules: opens on selection, replaces content on a new selection, closes with Esc / right-click / x (closing
/// deselects - they are one thing). Refresh is dirty-flag + 4 Hz, never per-frame strings. It never pauses the game
/// and never blocks input outside its own rect. The selected building gets a focus outline in the world.
/// </summary>
[DefaultExecutionOrder(120)]
public class InspectorUI : MonoBehaviour
{
    public const float Width = 460f;
    public const float MinHeight = 220f;
    public const float MaxHeight = 480f;
    /// <summary>Bottom edge of the orders column (from the top of the canvas) the inspector must stay below.</summary>
    private const float OrdersColumnBottom = 556f;
    public const float FooterHeight = 64f;

    private static InspectorUI instance;
    public static InspectorUI Instance => instance;

    /// <summary>The demolish / confirm popover is up (it owns Enter).</summary>
    public bool ConfirmOpen => popover != null && popover.gameObject.activeSelf;

    private static int confirmKeyFrame = -10;
    /// <summary>True in the frame a key (Enter / Delete) answered the popover: nobody else may use that key press.</summary>
    public static bool ConfirmKeyUsedThisFrame => confirmKeyFrame == Time.frameCount;

    /// <summary>Action feedback (message, isBad) - success lines and failures. The alert feed / log can hook this.</summary>
    public static event Action<string, bool> ActionLogged;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        instance = null;
        ActionLogged = null;
    }

    /// <summary>Finds or creates the inspector (scene-local). Safe to call from any Awake.</summary>
    public static InspectorUI Ensure()
    {
        if (instance != null) return instance;
        instance = FindAnyObjectByType<InspectorUI>();
        if (instance != null) return instance;
        var go = new GameObject("InspectorUI");
        instance = go.AddComponent<InspectorUI>();
        return instance;
    }

    public static void Log(string message, bool bad)
    {
        if (string.IsNullOrEmpty(message)) return;
        try { ActionLogged?.Invoke(message, bad); }
        catch (Exception e) { Debug.LogException(e); }
    }

    // ------------------------------------------------------------------------------------------------ state

    public BuildingSelection Selection { get; private set; }
    public BuildingSystem BuildingSystem { get; private set; }
    public bool IsOpen => panel != null && panel.gameObject.activeSelf && current != null;
    public Building Current => current != null ? current.Building : null;
    public RectTransform PanelRect => panel;

    private RectTransform panel;
    private UIHeader header;
    private UIChip stateChip;
    private UIButton demolishButton;
    private RectTransform bodyArea, bodyContent, footer;
    private ScrollRect scroll;
    private readonly List<InspectorView> views = new List<InspectorView>();
    private InspectorView view;
    private BuildingRef current;
    private float nextRefresh, nextDirtyRefresh;
    private bool dirty;
    private int lastAct = -1;
    private float lastHeight = -1f;
    private Pen boundPen;
    private ProcessingPlant boundPlant;
    private ShippingDock boundDock;
    private IResources boundResources;

    // confirm popover
    private RectTransform popover;
    private TextMeshProUGUI popoverText;
    private UIButton popoverYes, popoverNo;
    private Action popoverAction;

    // world focus outline (screen-space, WorldMarkers layer)
    private RectTransform outlineLayer;
    private readonly List<Image> outlines = new List<Image>();
    private readonly List<Bounds> outlineBounds = new List<Bounds>();

    private Vector2 rightDownPos;
    private bool rightDown;

    // hover marker: a ring around one world object (roster row hover -> that unit in the pen)
    private Image hoverRing;
    private Transform hoverTarget;

    // ------------------------------------------------------------------------------------------------ lifecycle

    private void Awake()
    {
        if (instance != null && instance != this) { Destroy(this); return; }
        instance = this;
        Build();
        panel.gameObject.SetActive(false);
    }

    private void Start() => Resolve();

    private void OnDestroy()
    {
        if (instance == this) instance = null;
        if (Selection != null) Selection.SelectionChanged -= OnSelectionChanged;
        foreach (var v in views) { try { v.Dispose(); } catch (Exception e) { Debug.LogException(e); } }
        UnhookModel();
        if (panel != null) UIRoot.Unreserve(panel);
        UIBack.Remove(this);
        if (popover != null) UIBack.Remove(popover);
    }

    private void Resolve()
    {
        if (Selection == null)
        {
            Selection = FindAnyObjectByType<BuildingSelection>();
            if (Selection != null)
            {
                Selection.SelectionChanged -= OnSelectionChanged;
                Selection.SelectionChanged += OnSelectionChanged;
                if (Selection.SelectedBuilding != null) Show(Selection.SelectedBuilding);
            }
        }
        if (BuildingSystem == null) BuildingSystem = FindAnyObjectByType<BuildingSystem>();
    }

    private void Build()
    {
        RectTransform layer = UIRoot.Layer(UILayer.Panels);
        var bg = UITheme.Panel(layer, "Inspector", UIPanelStyle.Dark);
        panel = bg.rectTransform;
        UITheme.Place(panel, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-UITheme.SafeMargin, UITheme.SafeMargin),
            new Vector2(Width, MinHeight));
        UIRoot.Reserve(panel);

        header = UITheme.Header(panel, "", " ", UIIcon.Pen, Close); // two-line layout (title + act subtitle)
        header.Title.enableAutoSizing = true;   // long titles ("Processing Plant 1") shrink to 18, never below
        header.Title.fontSizeMin = 18f;
        header.Title.fontSizeMax = UITheme.SizeH1;
        stateChip = UITheme.Chip(header.ChipSlot, UIStatus.Idle);
        UITheme.Tooltip(stateChip.gameObject, "State", () => current != null ? BuildingStatus.Evaluate(current).Line : "");
        demolishButton = UITheme.IconButton(header.Actions, UIIcon.Trash, OnDemolishClicked, "Demolish", "Del");

        bodyArea = UITheme.Rect(panel, "Body");
        UITheme.Stretch(bodyArea, UITheme.Padding, UITheme.HeaderHeight + 4f, UITheme.Padding, FooterHeight);
        scroll = UITheme.ScrollArea(bodyArea, out bodyContent, UITheme.SectionGap);
        UITheme.Stretch((RectTransform)scroll.transform);

        footer = UITheme.Rect(panel, "Footer");
        footer.anchorMin = new Vector2(0f, 0f);
        footer.anchorMax = new Vector2(1f, 0f);
        footer.pivot = new Vector2(0.5f, 0f);
        footer.offsetMin = new Vector2(0f, 0f);
        footer.offsetMax = new Vector2(0f, FooterHeight);
        var div = UITheme.Divider(footer);
        UITheme.Place(div.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), Vector2.zero, new Vector2(Width - 24f, 1f));

        views.Add(new PenInspector());
        views.Add(new ButcherInspector());
        views.Add(new PlantInspector());
        views.Add(new FeedStoreInspector());
        views.Add(new BeltInspector());
        views.Add(new DockInspector());
        foreach (var v in views) v.Create(this, bodyContent, footer);

        BuildPopover();
        outlineLayer = UIRoot.Layer(UILayer.WorldMarkers);
        BuildingBadges.Ensure(this);
    }

    // ------------------------------------------------------------------------------------------------ open / close

    private void OnSelectionChanged(Building b)
    {
        if (b == null) Hide();
        else Show(b);
    }

    /// <summary>Shows a building (replaces the content). Null hides.</summary>
    public void Show(Building b)
    {
        if (b == null) { Hide(); return; }
        BuildingRef r = BuildingRef.Of(b);
        InspectorView next = null;
        foreach (var v in views) if (v.Kind == r.Kind) { next = v; break; }
        if (next == null) { Hide(); return; }

        ClosePopover();
        SetHoverMarker(null); // a unit ring from the previous building must not survive the switch
        if (view != null && view != next) view.SetVisible(false);
        if (view != null) view.Unbind();
        UnhookModel();
        current = r;
        view = next;
        view.Bind(r);
        view.SetVisible(true);
        HookModel(r);

        header.SetIcon(InspectorNames.Icon(r.Kind));
        panel.gameObject.SetActive(true);
        scroll.verticalNormalizedPosition = 1f;
        lastAct = GameState.Act;
        RefreshNow(true);
        UIBack.Push(this, BackFromStack);
    }

    private void Hide()
    {
        ClosePopover();
        if (view != null) { view.Unbind(); view.SetVisible(false); }
        view = null;
        current = null;
        UnhookModel();
        if (panel != null) panel.gameObject.SetActive(false);
        UIBack.Remove(this);
        SetOutlineCount(0);
        SelectionOutline.Clear();
        SetHoverMarker(null);
    }

    /// <summary>Close button / Esc: closes the inspector AND clears the selection (one thing, audit D14-1).</summary>
    public void Close()
    {
        if (Selection != null && Selection.SelectedBuilding != null) Selection.ClearSelection(); // raises -> Hide
        Hide();
    }

    /// <summary>One step back: the confirm popover first, then the inspector. Returns true if something closed.</summary>
    public bool Back()
    {
        if (popover != null && popover.gameObject.activeSelf) { ClosePopover(); return true; }
        if (IsOpen) { Close(); return true; }
        return false;
    }

    private bool BackFromStack()
    {
        bool r = Back();
        if (IsOpen) UIBack.Push(this, BackFromStack); // the popover closed: the inspector stays on the stack
        return r;
    }

    // ------------------------------------------------------------------------------------------------ model hooks

    private void HookModel(BuildingRef r)
    {
        if (r.Pen != null) { boundPen = r.Pen; boundPen.Changed += MarkDirty; }
        if (r.Plant != null) { boundPlant = r.Plant; boundPlant.Changed += MarkDirty; }
        if (r.Dock != null) { boundDock = r.Dock; boundDock.Changed += MarkDirty; }
        boundResources = Services.Resources;
        if (boundResources != null) boundResources.Changed += MarkDirty;
    }

    private void UnhookModel()
    {
        if (boundPen != null) boundPen.Changed -= MarkDirty;
        if (boundPlant != null) boundPlant.Changed -= MarkDirty;
        if (boundDock != null) boundDock.Changed -= MarkDirty;
        if (boundResources != null) boundResources.Changed -= MarkDirty;
        boundPen = null; boundPlant = null; boundDock = null; boundResources = null;
    }

    public void MarkDirty() => dirty = true;

    // ------------------------------------------------------------------------------------------------ update

    private float nextResolve;

    private void Update()
    {
        if ((Selection == null || BuildingSystem == null) && Time.unscaledTime >= nextResolve)
        {
            nextResolve = Time.unscaledTime + 1f;
            Resolve();
        }

        if (current != null && current.Building == null) { Close(); return; } // demolished elsewhere

        HandleBackInput();
        if (!IsOpen) return;

        float now = Time.unscaledTime;
        if (GameState.Act != lastAct) { lastAct = GameState.Act; dirty = true; }
        if (now >= nextRefresh || (dirty && now >= nextDirtyRefresh)) RefreshNow(false);

        HandleHotkeys();
    }

    /// <summary>Rings a world object while a list row is hovered (null clears).</summary>
    public void SetHoverMarker(Transform target)
    {
        hoverTarget = target;
        if (hoverRing == null)
        {
            hoverRing = UITheme.Box(outlineLayer, "Hover ring", UITheme.Focus, 16, false, false);
            hoverRing.sprite = UITheme.RoundedSprite(16, 3);
            hoverRing.type = Image.Type.Sliced;
            hoverRing.rectTransform.anchorMin = hoverRing.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            hoverRing.rectTransform.sizeDelta = new Vector2(44f, 44f);
        }
        hoverRing.gameObject.SetActive(target != null);
    }

    private void UpdateHoverMarker()
    {
        if (hoverRing == null || !hoverRing.gameObject.activeSelf) return;
        Camera cam = Camera.main;
        if (hoverTarget == null || cam == null || !IsOpen) { hoverRing.gameObject.SetActive(false); return; }
        Vector3 s = cam.WorldToScreenPoint(hoverTarget.position + Vector3.up * 0.4f);
        if (s.z <= 0f) { hoverRing.enabled = false; return; }
        hoverRing.enabled = true;
        RectTransformUtility.ScreenPointToLocalPointInRectangle(outlineLayer, s, null, out Vector2 local);
        hoverRing.rectTransform.anchoredPosition = local;
    }

    private void LateUpdate()
    {
        UpdateOutline();
        UpdateHoverMarker();
        if (popover != null && popover.gameObject.activeSelf && popoverAnchor == null) ClosePopover();
    }

    private void RefreshNow(bool structural)
    {
        if (view == null || current == null) return;
        float now = Time.unscaledTime;
        nextRefresh = now + 0.25f;
        nextDirtyRefresh = now + 0.1f;
        dirty = false;

        try { view.Refresh(); }
        catch (Exception e) { Debug.LogException(e, this); }

        header.SetTitle(view.Title, view.Subtitle);
        BuildingState st = BuildingStatus.Evaluate(current);
        stateChip.Set(UITheme.StatusIcon(st.Status), BuildingStatus.Word(st.Status, current.Kind), UITheme.StatusColor(st.Status));

        string blocker = Selection != null ? Selection.GetDemolishBlocker(current.Building) : "No selection system.";
        int refund = Selection != null ? Selection.GetRefund(current.Building) : 0;
        demolishButton.SetInteractable(blocker == null, blocker);
        demolishButton.Tip.Title = refund > 0 ? "Demolish (+" + UITheme.Money(refund) + " refund)" : "Demolish (no refund)";

        footer.gameObject.SetActive(view.HasFooter);
        FitTitle();
        if (structural) LayoutRebuilder.ForceRebuildLayoutImmediate(bodyContent);
        FitHeight();
        // The belt network changed (tiles added / removed / reversed): the run outline must follow it.
        if (structural || outlineNetVersion != ConveyorNetwork.Version) { outlineNetVersion = ConveyorNetwork.Version; BuildOutlineTargets(); }
    }

    private int outlineNetVersion = -1;

    /// <summary>Title never runs under the state chip / demolish button (no overlapping elements).</summary>
    private void FitTitle()
    {
        var right = header.ChipSlot.parent as RectTransform;
        if (right == null) return;
        LayoutRebuilder.ForceRebuildLayoutImmediate(right);
        float rightW = right.rect.width;
        float closeW = header.Close != null ? UITheme.IconButtonSize + UITheme.Gap : 0f;
        float inset = -(closeW + UITheme.Gap + rightW + UITheme.Gap);
        var tr = header.Title.rectTransform;
        if (!Mathf.Approximately(tr.offsetMax.x, inset)) tr.offsetMax = new Vector2(inset, tr.offsetMax.y);
        var sr = header.Subtitle.rectTransform;
        if (!Mathf.Approximately(sr.offsetMax.x, inset)) sr.offsetMax = new Vector2(inset, sr.offsetMax.y);
    }

    private void FitHeight()
    {
        float body = LayoutUtility.GetPreferredHeight(bodyContent);
        float foot = view != null && view.HasFooter ? FooterHeight : UITheme.Padding;
        // Never reach up into the orders column (bottom at y 556 of the reference canvas): on wide / short screens
        // (21:9, layer height ~935) the full 480 px would overlap it.
        float layerH = panel.parent is RectTransform pr ? pr.rect.height : UIRoot.ReferenceResolution.y;
        float maxH = Mathf.Max(MinHeight, Mathf.Min(MaxHeight, layerH - OrdersColumnBottom - 28f));
        float h = Mathf.Clamp(UITheme.HeaderHeight + 4f + body + 8f + foot, MinHeight, maxH);
        if (Mathf.Abs(h - lastHeight) > 0.5f)
        {
            lastHeight = h;
            panel.sizeDelta = new Vector2(Width, h);
        }
        Vector2 om = new Vector2(UITheme.Padding, foot);
        if (bodyArea.offsetMin != om) bodyArea.offsetMin = om;
    }

    // ------------------------------------------------------------------------------------------------ input

    private static bool Modified(Keyboard kb) =>
        kb.ctrlKey.isPressed || kb.altKey.isPressed || kb.leftMetaKey.isPressed || kb.rightMetaKey.isPressed;

    private bool InputAllowed =>
        !InputGate.HotkeysBlocked && (BuildingSystem == null || !BuildingSystem.isPlacing);

    /// <summary>Esc and right-click tap are routed centrally (UIRoot.HandleBackInput -> UIBack: one press = one layer).
    /// This fallback only runs when no central router is on (tests / scenes without the bootstrap).</summary>
    private void HandleBackInput()
    {
        if (UIRoot.HandleBackInput || InputGate.BlockingModalOpen || UIBack.ConsumedThisFrame) { rightDown = false; return; }
        Keyboard kb = Keyboard.current;
        if (kb != null && kb.escapeKey.wasPressedThisFrame && (BuildingSystem == null || !BuildingSystem.isPlacing)) Back();

        Mouse mouse = Mouse.current;
        if (mouse == null) return;
        if (mouse.rightButton.wasPressedThisFrame) { rightDown = true; rightDownPos = mouse.position.ReadValue(); }
        if (mouse.rightButton.wasReleasedThisFrame && rightDown)
        {
            rightDown = false;
            bool placing = BuildingSystem != null && (BuildingSystem.isPlacing || BuildingSystem.IsPlacingBelts);
            if (!placing && (mouse.position.ReadValue() - rightDownPos).sqrMagnitude <= 36f) Back();
        }
    }

    private void HandleHotkeys()
    {
        Keyboard kb = Keyboard.current;
        if (kb == null || !InputAllowed || Modified(kb)) return;
        bool shift = kb.shiftKey.isPressed;

        if (popover != null && popover.gameObject.activeSelf)
        {
            if (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame || kb.deleteKey.wasPressedThisFrame)
            {
                confirmKeyFrame = Time.frameCount;
                popoverYes.Press();
            }
            return; // the popover owns the keys while it is up
        }

        if (kb.deleteKey.wasPressedThisFrame || kb.backspaceKey.wasPressedThisFrame) { demolishButton.Press(); return; }
        if (kb[GameKeys.Frame].wasPressedThisFrame) { Frame(); return; }
        if (view != null && view.HandleKey(kb, shift)) MarkDirty();
    }

    /// <summary>Centres the camera on the selected building (F, double-click).</summary>
    public void Frame()
    {
        if (current == null || CameraRig.Instance == null) return;
        CameraRig.Instance.FocusOn(current.Anchor);
    }

    // ------------------------------------------------------------------------------------------------ demolish

    private void OnDemolishClicked()
    {
        if (current == null || Selection == null) return;
        Building b = current.Building;
        int refund = Selection.GetRefund(b);
        string name = view != null ? view.Title : InspectorNames.Of(current);
        string text = "Demolish " + name + "?\n" + (refund > 0 ? "+" + UITheme.Money(refund) + " refund (" +
                      Mathf.RoundToInt(Selection.DemolishRefundShare * 100f) + "% of the price)." : "No refund (it was free).");
        if (current.Kind == BuildingKind.Belt) text += "\nItems on it go to the Butcher queue / farm stock.";
        ShowConfirm(demolishButton.Rect, text, "Demolish", () =>
        {
            if (b == null) return;
            if (Selection.SelectedBuilding != b) Selection.Select(b);
            Selection.DemolishSelectedBuilding();
        });
    }

    // ------------------------------------------------------------------------------------------------ confirm popover

    private RectTransform popoverAnchor;

    private void BuildPopover()
    {
        RectTransform modal = UIRoot.Layer(UILayer.Modal);
        var bg = UITheme.Panel(modal, "Confirm popover", UIPanelStyle.Dark);
        popover = bg.rectTransform;
        popover.sizeDelta = new Vector2(300f, 150f);
        popover.anchorMin = popover.anchorMax = new Vector2(0.5f, 0.5f);
        popover.pivot = new Vector2(1f, 0f);
        UITheme.VStack(popover, UITheme.Gap, new RectOffset(12, 12, 12, 12));
        UITheme.FitContent(popover, false, true);
        popoverText = UITheme.Label(popover, "", UITheme.SizeBody, UITheme.Text, false, TextAlignmentOptions.TopLeft, "Text", true);
        UITheme.Layout(popoverText, -1f, -1f, 1f);
        var row = UITheme.Rect(popover, "Buttons");
        UITheme.HStack(row, UITheme.Gap, null, TextAnchor.MiddleRight);
        UITheme.Layout(row, -1f, UITheme.SecondaryHeight, 1f, -1f, UITheme.SecondaryHeight);
        popoverNo = UITheme.Button(row, "Cancel", ClosePopover, UIIcon.None, "Esc", UIButtonStyle.Secondary);
        popoverYes = UITheme.Button(row, "Confirm", ConfirmPopover, UIIcon.Trash, "Enter", UIButtonStyle.Danger);
        popover.gameObject.SetActive(false);
    }

    /// <summary>Small confirm next to <paramref name="anchor"/> (ui-spec 8.4). Esc / right-click cancels, Enter confirms.</summary>
    public void ShowConfirm(RectTransform anchor, string text, string confirmLabel, Action onConfirm)
    {
        popoverAction = onConfirm;
        popoverAnchor = anchor;
        popoverText.text = text;
        popoverYes.SetText(confirmLabel);
        popover.gameObject.SetActive(true);
        LayoutRebuilder.ForceRebuildLayoutImmediate(popover);

        // place above-left of the anchor, clamped inside the screen
        RectTransform modal = UIRoot.Layer(UILayer.Modal);
        var corners = new Vector3[4];
        anchor.GetWorldCorners(corners); // overlay: world == screen
        Vector2 screen = new Vector2(corners[2].x, corners[2].y + 8f);
        RectTransformUtility.ScreenPointToLocalPointInRectangle(modal, screen, null, out Vector2 local);
        Rect area = modal.rect;
        Vector2 size = popover.rect.size;
        local.x = Mathf.Clamp(local.x, area.xMin + size.x + 8f, area.xMax - 8f);
        local.y = Mathf.Clamp(local.y, area.yMin + 8f, area.yMax - size.y - 8f);
        popover.anchoredPosition = local;
        UIBack.Push(popover, () => { ClosePopover(); return true; });
    }

    private void ConfirmPopover()
    {
        Action a = popoverAction;
        ClosePopover();
        try { a?.Invoke(); }
        catch (Exception e) { Debug.LogException(e, this); }
        MarkDirty();
    }

    private void ClosePopover()
    {
        popoverAction = null;
        popoverAnchor = null;
        if (popover == null) return;
        UIBack.Remove(popover);
        if (popover.gameObject.activeSelf) popover.gameObject.SetActive(false);
    }

    // ------------------------------------------------------------------------------------------------ focus outline

    private void BuildOutlineTargets()
    {
        // The selection is shown as a silhouette outline on the building itself (SelectionOutline), not a screen frame.
        outlineBounds.Clear();
        SetOutlineCount(0);
        if (current == null || current.Building == null) { SelectionOutline.Clear(); return; }
        var roots = new List<GameObject>();
        if (current.Kind == BuildingKind.Belt && view is BeltInspector bv && bv.Run != null)
        {
            foreach (var t in bv.Run.Tiles)
                if (t != null && t.Building != null && roots.Count < 120) roots.Add(t.Building.gameObject);
        }
        else roots.Add(current.Building.gameObject);
        SelectionOutline.Show(roots);
    }

    private void SetOutlineCount(int n)
    {
        while (outlines.Count < n)
        {
            var img = UITheme.Box(outlineLayer, "Selection outline", UITheme.Focus, UITheme.RadiusMedium, false, false);
            img.sprite = UITheme.RoundedSprite(UITheme.RadiusMedium, 3);
            img.type = Image.Type.Sliced;
            img.rectTransform.anchorMin = img.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            img.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            img.rectTransform.SetAsFirstSibling(); // under the badges
            outlines.Add(img);
        }
        for (int i = 0; i < outlines.Count; i++)
            if (outlines[i].gameObject.activeSelf != (i < n)) outlines[i].gameObject.SetActive(i < n);
        if (n == 0) outlineBounds.Clear();
    }

    private static readonly Vector3[] corners8 = new Vector3[8];

    private void UpdateOutline()
    {
        SelectionOutline.Tick();
        if (!IsOpen || outlineBounds.Count == 0) { if (outlines.Count > 0 && outlines[0].gameObject.activeSelf) SetOutlineCount(0); return; }
        Camera cam = Camera.main;
        if (cam == null) return;
        for (int i = 0; i < outlineBounds.Count && i < outlines.Count; i++)
        {
            Bounds b = outlineBounds[i];
            Vector3 mn = b.min, mx = b.max;
            corners8[0] = new Vector3(mn.x, mn.y, mn.z); corners8[1] = new Vector3(mx.x, mn.y, mn.z);
            corners8[2] = new Vector3(mn.x, mn.y, mx.z); corners8[3] = new Vector3(mx.x, mn.y, mx.z);
            corners8[4] = new Vector3(mn.x, mx.y, mn.z); corners8[5] = new Vector3(mx.x, mx.y, mn.z);
            corners8[6] = new Vector3(mn.x, mx.y, mx.z); corners8[7] = new Vector3(mx.x, mx.y, mx.z);
            float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
            bool behind = false;
            for (int k = 0; k < 8; k++)
            {
                Vector3 s = cam.WorldToScreenPoint(corners8[k]);
                if (s.z <= 0f) { behind = true; break; }
                x0 = Mathf.Min(x0, s.x); y0 = Mathf.Min(y0, s.y); x1 = Mathf.Max(x1, s.x); y1 = Mathf.Max(y1, s.y);
            }
            var img = outlines[i];
            if (behind) { img.enabled = false; continue; }
            img.enabled = true;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(outlineLayer, new Vector2(x0, y0), null, out Vector2 a);
            RectTransformUtility.ScreenPointToLocalPointInRectangle(outlineLayer, new Vector2(x1, y1), null, out Vector2 c);
            var rt = img.rectTransform;
            rt.anchoredPosition = (a + c) * 0.5f;
            rt.sizeDelta = new Vector2(Mathf.Abs(c.x - a.x) + 10f, Mathf.Abs(c.y - a.y) + 10f);
        }
    }
}

/// <summary>
/// Base of one inspector view (ui-spec 7.8). A view builds its body section(s) and footer once, binds to a building,
/// and refreshes at 4 Hz / on change. Helpers keep every view on the same kit and the same grammar.
/// </summary>
public abstract class InspectorView
{
    protected InspectorUI Shell;
    public RectTransform Root;
    public RectTransform Footer;
    public BuildingRef Ref { get; private set; }
    public Building Building => Ref != null ? Ref.Building : null;

    public abstract BuildingKind Kind { get; }
    public virtual bool HasFooter => true;
    public virtual string Title => InspectorNames.Of(Ref);
    public virtual string Subtitle => InspectorNames.Subtitle(Ref);

    public void Create(InspectorUI shell, RectTransform body, RectTransform footer)
    {
        Shell = shell;
        Root = UITheme.Rect(body, GetType().Name);
        UITheme.VStack(Root, UITheme.SectionGap);
        Footer = UITheme.Rect(footer, GetType().Name + " footer");
        UITheme.Stretch(Footer, UITheme.Padding, 10f, UITheme.Padding, 8f);
        UITheme.HStack(Footer, UITheme.Gap, null, TextAnchor.MiddleRight);
        Build();
        SetVisible(false);
    }

    public void SetVisible(bool on)
    {
        if (Root.gameObject.activeSelf != on) Root.gameObject.SetActive(on);
        if (Footer.gameObject.activeSelf != on) Footer.gameObject.SetActive(on);
    }

    protected abstract void Build();
    public virtual void Bind(BuildingRef r) => Ref = r;
    public virtual void Unbind() => Ref = null;
    public abstract void Refresh();
    /// <summary>Unsubscribes static events (inspector destroyed).</summary>
    public virtual void Dispose() { }
    /// <summary>Selection hotkeys (B, G, T, ...). Return true when a key was used.</summary>
    public virtual bool HandleKey(Keyboard kb, bool shift) => false;

    protected static IResources Res => Services.Resources;
    protected static int Money => Res != null ? Res.Get(ResourceType.Money) : 0;

    // ------------------------------------------------------------------ helpers

    /// <summary>Section block: h2 heading + vertical content (Gestalt grouping).</summary>
    protected RectTransform Section(string heading, out TextMeshProUGUI headingLabel, Transform parent = null)
    {
        var s = UITheme.Rect(parent ?? Root, "Section " + heading);
        UITheme.VStack(s, 6f);
        headingLabel = UITheme.SectionHeading(s, heading);
        return s;
    }

    protected RectTransform Section(string heading) => Section(heading, out _);

    protected static RectTransform HRow(Transform parent, float height, float spacing = UITheme.Gap, TextAnchor align = TextAnchor.MiddleLeft)
    {
        var r = UITheme.Rect(parent, "Row");
        UITheme.HStack(r, spacing, null, align);
        UITheme.Layout(r, -1f, height, 1f, -1f, height);
        return r;
    }

    protected static TextMeshProUGUI Text(Transform parent, string s, float size = UITheme.SizeBody, Color? color = null,
        bool bold = false, bool wrap = false, float prefW = -1f, float flexW = -1f, TextAlignmentOptions align = TextAlignmentOptions.MidlineLeft)
    {
        var t = UITheme.Label(parent, s, size, color, bold, align, "Text", wrap);
        UITheme.Layout(t, prefW, -1f, flexW);
        return t;
    }

    protected static void Set(TMP_Text t, string s)
    {
        if (t == null) return;
        s ??= "";
        if (t.text != s) t.text = s;
    }

    protected static void SetColor(Graphic g, Color c) { if (g != null && g.color != c) g.color = c; }

    protected static void SetActive(Component c, bool on)
    {
        if (c != null && c.gameObject.activeSelf != on) c.gameObject.SetActive(on);
    }

    protected static void Flex(UIButton b, float flex = 1f)
    {
        var le = b.GetComponent<LayoutElement>();
        if (le != null) { le.flexibleWidth = flex; le.minWidth = UITheme.MinHitTarget; }
    }

    /// <summary>Success feedback: short world-independent line for the log (no toast).</summary>
    protected static void Ok(string msg) => InspectorUI.Log(msg, false);

    /// <summary>Failure feedback at the control (shake + inline error) and in the log.</summary>
    protected static void Fail(UIButton at, string msg)
    {
        if (at != null) at.Fail(msg);
        else InspectorUI.Log(msg, true);
    }

    /// <summary>Selects another building (route chips: "click = jump").</summary>
    protected void Jump(Building b)
    {
        if (b == null || Shell == null || Shell.Selection == null) return;
        Shell.Selection.Select(b);
        if (CameraRig.Instance != null) CameraRig.Instance.FocusOn(BuildingRef.Of(b).Anchor);
    }

    /// <summary>A chip that can be clicked to jump to a building (route chips).</summary>
    protected UIChip RouteChip(Transform parent, Func<Building> target)
    {
        var chip = UITheme.Chip(parent, UIIcon.Belt, "", UITheme.Info);
        chip.Background.raycastTarget = true;
        var relay = chip.gameObject.AddComponent<UIPointerRelay>();
        relay.Click = () => Jump(target());
        return chip;
    }

    protected static string Plural(int n, string one, string many) => InspectorNames.Count(n, one, many);
}
