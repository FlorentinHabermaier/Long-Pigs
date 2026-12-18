using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

/// <summary>UI 1.0 layers, bottom to top. Each is a full-screen child canvas of the one LPUIRoot canvas.</summary>
public enum LPLayer { World, HudBack, Hud, Panels, Butch, Banner, Menu, Modal, Top }

/// <summary>
/// UI 1.0 root canvas and input services:
///  - the one screen-space overlay canvas "LP UI" (CanvasScaler ScaleWithScreenSize 1920x1080, Expand) with one
///    override-sorted child canvas per <see cref="LPLayer"/>, part of Game.unity (edit it in the Unity editor; the
///    module prefabs of <see cref="LPUIModules"/> sit under its layers). Used as it is: its canvas settings are never
///    rewritten (only the CanvasScaler's reference resolution follows the player's UI scale).
///  - back stack (Esc / right-tap = one step back; nothing left + Esc = pause menu),
///  - outside-click close ("closes when clicked elsewhere"),
///  - coordinate helpers (world / screen -> top-left canvas units).
/// Scene-local: a scene reload brings a fresh one.
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(200)] // after BuildingSystem (placement cancel consumes Esc first) and every panel
public class LPUIRoot : MonoBehaviour
{
    public const string RootName = "LP UI";
    public const string PrefUIScale = "LP.UIScale";
    private static readonly int LayerCount = Enum.GetValues(typeof(LPLayer)).Length;

    private static LPUIRoot instance;


    [Tooltip("Poll Esc and right-tap and walk the back stack (panel, build list, menu; nothing open -> pause menu).")]
    [SerializeField] private bool handleBackInput = true;

    /// <summary>Layer rects, index = (int)LPLayer (assigned in the scene).</summary>
    [SerializeField] private RectTransform[] layers = new RectTransform[0];

    private Canvas canvas;
    private CanvasScaler scaler;
    private Vector2 restResolution; // the scaler's baked reference resolution (UI scale 100 %)
    private bool initialised;

    private bool rightDown;
    private Vector2 rightDownPos;
    private int rightDownFrame;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        instance = null;
        backStack.Clear();
        blockers.Clear();
        outside.Clear();
        consumedFrame = -10;
        rightClaimFrame = -10;
        uiScale = -1f;
    }

    // ================================================================================================ access

    /// <summary>The scene's "LP UI" root (initialised on first use). Null, with an error, when the scene has none.</summary>
    public static LPUIRoot Ensure()
    {
        if (instance != null) return instance;
        if (!Application.isPlaying)
            throw new InvalidOperationException("LPUIRoot.Ensure / Layer are runtime only.");
        var root = FindAnyObjectByType<LPUIRoot>();
        if (root == null)
        {
            Debug.LogError("[LPUIRoot] The scene has no \"" + RootName + "\" canvas (LPUIRoot) - the UI lives in Game.unity.");
            return null;
        }
        root.Init();
        return instance;
    }

    /// <summary>Parent for everything of a layer (runtime). Children are placed with LPKit in 1920x1080 design px.</summary>
    public static RectTransform Layer(LPLayer layer)
    {
        LPUIRoot root = Ensure();
        return root != null ? root.GetLayer(layer) : null;
    }

    /// <summary>This root's layer rect.</summary>
    public RectTransform GetLayer(LPLayer layer) => layers[(int)layer];

    /// <summary>The scene's EventSystem; creates one with the Input System UI module if the scene has none.</summary>
    public static EventSystem EnsureEventSystem()
    {
        var es = FindAnyObjectByType<EventSystem>();
        if (es != null) return es;
        var go = new GameObject("EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));
        return go.GetComponent<EventSystem>();
    }

    // ================================================================================================ life cycle

    private void Awake()
    {
        if (instance != null && instance != this) { Destroy(gameObject); return; }
        Init();
    }

    private void OnDestroy()
    {
        if (instance == this) instance = null;
    }

    private void OnEnable()
    {
        // overrideSorting can reset when a nested canvas is re-enabled: reassert it (the sort order stays as baked).
        if (layers == null) return;
        foreach (RectTransform l in layers)
        {
            var c = l != null ? l.GetComponent<Canvas>() : null;
            if (c != null) c.overrideSorting = true;
        }
    }

    /// <summary>Runtime binding (idempotent): takes over the scene's canvas and applies the UI scale.</summary>
    private void Init()
    {
        if (initialised) return;
        initialised = true;
        instance = this;
        if (!HasLayout())
            Debug.LogError("[LPUIRoot] Canvas, CanvasScaler or layer references missing on \"" + name + "\" - fix it in Game.unity.", this);
        canvas = GetComponent<Canvas>();
        scaler = GetComponent<CanvasScaler>();
        restResolution = scaler != null ? scaler.referenceResolution : new Vector2(LPKit.DesignWidth, LPKit.DesignHeight);
        ApplyScale();
        EnsureEventSystem();
    }

    private bool HasLayout()
    {
        if (GetComponent<Canvas>() == null || GetComponent<CanvasScaler>() == null) return false;
        if (layers == null || layers.Length != LayerCount) return false;
        foreach (RectTransform l in layers) if (l == null) return false;
        return true;
    }

    // ================================================================================================ UI scale

    private static float uiScale = -1f;

    /// <summary>Player UI scale 0.8 .. 1.0 (pref LP.UIScale). Smaller = smaller UI. Above 1.0 the design frame would no
    /// longer fit on screen, so it is capped at 1.0.</summary>
    public static float UIScale
    {
        get
        {
            if (uiScale <= 0f) uiScale = Mathf.Clamp(PlayerPrefs.GetFloat(PrefUIScale, 1f), 0.8f, 1f);
            return uiScale;
        }
        set
        {
            uiScale = Mathf.Clamp(value, 0.8f, 1f);
            PlayerPrefs.SetFloat(PrefUIScale, uiScale);
            if (instance != null) instance.ApplyScale();
        }
    }

    /// <summary>The player's UI scale applied on top of the baked reference resolution.</summary>
    private void ApplyScale()
    {
        if (scaler != null) scaler.referenceResolution = restResolution / UIScale;
    }

    // ================================================================================================ coordinates

    /// <summary>Screen pixels per canvas unit.</summary>
    public static float ScaleFactor
    {
        get
        {
            LPUIRoot root = Ensure();
            Canvas c = root != null ? root.canvas : null;
            return c != null && c.scaleFactor > 0f ? c.scaleFactor : 1f;
        }
    }

    /// <summary>Canvas size in canvas units (1920x1080 at 16:9 and UI scale 100 %).</summary>
    public static Vector2 CanvasSize
    {
        get
        {
            LPUIRoot root = Ensure();
            return root != null ? ((RectTransform)root.transform).rect.size : new Vector2(LPKit.DesignWidth, LPKit.DesignHeight);
        }
    }

    /// <summary>Screen pixel (origin bottom-left) -> canvas units, origin TOP-LEFT, y down.</summary>
    public static Vector2 ScreenToRef(Vector2 screen)
    {
        float k = ScaleFactor;
        return new Vector2(screen.x / k, (Screen.height - screen.y) / k);
    }

    /// <summary>Canvas units (top-left origin) -> screen pixel (bottom-left origin).</summary>
    public static Vector2 RefToScreen(Vector2 refPos)
    {
        float k = ScaleFactor;
        return new Vector2(refPos.x * k, Screen.height - refPos.y * k);
    }

    /// <summary>
    /// World point -> canvas units, origin top-left (place on a TopLeft-anchored rect of any layer).
    /// False when the point is behind the camera or there is no main camera.
    /// </summary>
    public static bool WorldToRef(Vector3 world, out Vector2 refPos)
    {
        refPos = Vector2.zero;
        var cam = Camera.main;
        if (cam == null) return false;
        Vector3 s = cam.WorldToScreenPoint(world);
        if (s.z <= 0f) return false;
        refPos = ScreenToRef(new Vector2(s.x, s.y));
        return true;
    }

    /// <summary>Screen pixel -> local position inside a layer (canvas units, origin at the layer centre).</summary>
    public static Vector2 ScreenToLayer(LPLayer l, Vector2 screen)
    {
        RectTransformUtility.ScreenPointToLocalPointInRectangle(Layer(l), screen, null, out Vector2 local);
        return local;
    }

    /// <summary>Current pointer position in screen pixels (mouse or primary touch).</summary>
    public static Vector2 PointerScreen
    {
        get
        {
            var p = Pointer.current;
            return p != null ? p.position.ReadValue() : Vector2.zero;
        }
    }

    /// <summary>True when the pointer is over any raycast-receiving UI element (any canvas).</summary>
    public static bool PointerOverUI => EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();

    private static readonly List<RaycastResult> hits = new List<RaycastResult>();

    /// <summary>Topmost LP layer that has a raycast target under the screen point. False when nothing of LPUIRoot is hit.</summary>
    public static bool TryGetLayerAt(Vector2 screen, out LPLayer layer)
    {
        layer = LPLayer.World;
        var es = EventSystem.current;
        if (es == null || instance == null) return false;
        hits.Clear();
        es.RaycastAll(new PointerEventData(es) { position = screen }, hits);
        for (int h = 0; h < hits.Count; h++)
        {
            var go = hits[h].gameObject;
            if (go == null) continue;
            for (Transform t = go.transform; t != null; t = t.parent)
            {
                for (int i = 0; i < instance.layers.Length; i++)
                {
                    if (instance.layers[i] != t) continue;
                    layer = (LPLayer)i;
                    return true;
                }
            }
            return false; // topmost hit is not ours (legacy canvas)
        }
        return false;
    }

    /// <summary>Rect of a RectTransform contains the screen point (overlay canvas).</summary>
    public static bool Contains(RectTransform rt, Vector2 screen) =>
        rt != null && rt.gameObject.activeInHierarchy && RectTransformUtility.RectangleContainsScreenPoint(rt, screen, null);

    // ================================================================================================ back stack

    private struct BackEntry { public object Owner; public Func<bool> Close; }
    private static readonly List<BackEntry> backStack = new List<BackEntry>();
    private struct Blocker { public object Owner; public Func<bool> IsBlocking; }
    private static readonly List<Blocker> blockers = new List<Blocker>();
    private static int consumedFrame = -10;
    private static int rightClaimFrame = -10;

    /// <summary>
    /// Registers (or moves to the top) a closable layer. <paramref name="close"/> returns true if it consumed the press.
    /// The entry is removed BEFORE close runs; an owner that wants to stay open must push itself again.
    /// </summary>
    public static void PushBack(object owner, Func<bool> close)
    {
        if (owner == null || close == null) return;
        RemoveBack(owner);
        backStack.Add(new BackEntry { Owner = owner, Close = close });
    }

    /// <summary>Convenience: close always consumes.</summary>
    public static void PushBack(object owner, Action close)
    {
        if (close != null) PushBack(owner, () => { close(); return true; });
    }

    public static void RemoveBack(object owner)
    {
        for (int i = backStack.Count - 1; i >= 0; i--) if (ReferenceEquals(backStack[i].Owner, owner)) backStack.RemoveAt(i);
    }

    public static bool BackContains(object owner)
    {
        for (int i = 0; i < backStack.Count; i++) if (ReferenceEquals(backStack[i].Owner, owner)) return true;
        return false;
    }

    /// <summary>Closes exactly one layer (the top). Returns true if something consumed the step.</summary>
    public static bool Back()
    {
        PruneBack();
        while (backStack.Count > 0)
        {
            var e = backStack[backStack.Count - 1];
            backStack.RemoveAt(backStack.Count - 1);
            bool consumed;
            try { consumed = e.Close(); }
            catch (Exception ex) { Debug.LogException(ex); consumed = true; }
            if (consumed) return true;
        }
        return false;
    }

    /// <summary>A world tool (placement cancel, belt drag cancel) used this frame's Esc / right-tap: the stack must not also pop.</summary>
    public static void ConsumeBackThisFrame() => consumedFrame = Time.frameCount;

    public static bool BackConsumedThisFrame => consumedFrame == Time.frameCount;

    /// <summary>A UI element with its own right-click meaning claims the current right press (call on pointer-down).</summary>
    public static void ClaimRightTap() => rightClaimFrame = Time.frameCount;

    /// <summary>
    /// While <paramref name="isBlocking"/> returns true, Esc / right-tap do nothing here (main menu, end screen, a crisis
    /// prompt that wants its own answer). One blocker per owner.
    /// </summary>
    public static void AddBackBlocker(object owner, Func<bool> isBlocking)
    {
        if (owner == null || isBlocking == null) return;
        RemoveBackBlocker(owner);
        blockers.Add(new Blocker { Owner = owner, IsBlocking = isBlocking });
    }

    public static void RemoveBackBlocker(object owner)
    {
        for (int i = blockers.Count - 1; i >= 0; i--) if (ReferenceEquals(blockers[i].Owner, owner)) blockers.RemoveAt(i);
    }

    private static bool BackBlocked()
    {
        if (BackConsumedThisFrame || LPCrisis.IsOpen || LPUI.EndScreenShowing) return true;
        for (int i = blockers.Count - 1; i >= 0; i--)
        {
            object o = blockers[i].Owner;
            if (o == null || (o is UnityEngine.Object uo && uo == null)) { blockers.RemoveAt(i); continue; }
            bool b;
            try { b = blockers[i].IsBlocking(); }
            catch (Exception ex) { Debug.LogException(ex); b = false; }
            if (b) return true;
        }
        return false;
    }

    private static void PruneBack()
    {
        for (int i = backStack.Count - 1; i >= 0; i--)
        {
            object o = backStack[i].Owner;
            if (o == null || (o is UnityEngine.Object uo && uo == null)) backStack.RemoveAt(i);
        }
    }

    // ================================================================================================ outside click

    private class OutsideEntry { public object Owner; public Func<RectTransform[]> Rects; public Action OnClose; public int Frame; }
    private static readonly List<OutsideEntry> outside = new List<OutsideEntry>();

    /// <summary>
    /// On the next left press (mouse or touch) outside every rect returned by <paramref name="rects"/>, the entry is removed
    /// and <paramref name="onClose"/> runs once. Presses on UI of the Butch layer or above (Butch box, menus, confirm),
    /// presses while a crisis prompt is open, and presses in the frame of registration are ignored.
    /// Registering again with the same owner replaces the entry.
    /// </summary>
    public static void RegisterOutsideClose(object owner, Func<RectTransform[]> rects, Action onClose)
    {
        if (owner == null || onClose == null) return;
        UnregisterOutsideClose(owner);
        outside.Add(new OutsideEntry { Owner = owner, Rects = rects, OnClose = onClose, Frame = Time.frameCount });
    }

    public static void UnregisterOutsideClose(object owner)
    {
        for (int i = outside.Count - 1; i >= 0; i--) if (ReferenceEquals(outside[i].Owner, owner)) outside.RemoveAt(i);
    }

    private static bool LeftPressedThisFrame(out Vector2 pos)
    {
        pos = Vector2.zero;
        var mouse = Mouse.current;
        if (mouse != null && mouse.leftButton.wasPressedThisFrame) { pos = mouse.position.ReadValue(); return true; }
        var touch = Touchscreen.current;
        if (touch != null && touch.primaryTouch.press.wasPressedThisFrame) { pos = touch.primaryTouch.position.ReadValue(); return true; }
        return false;
    }

    private void ProcessOutsideClicks()
    {
        if (outside.Count == 0) return;
        if (!LeftPressedThisFrame(out Vector2 pos)) return;
        if (LPCrisis.IsOpen) return;
        if (TryGetLayerAt(pos, out LPLayer hit) && hit >= LPLayer.Butch) return;

        var snapshot = outside.ToArray();
        for (int i = 0; i < snapshot.Length; i++)
        {
            var e = snapshot[i];
            object o = e.Owner;
            if (o == null || (o is UnityEngine.Object uo && uo == null)) { outside.Remove(e); continue; }
            if (e.Frame == Time.frameCount) continue;
            bool inside = false;
            RectTransform[] rects = null;
            try { rects = e.Rects != null ? e.Rects() : null; }
            catch (Exception ex) { Debug.LogException(ex); }
            if (rects != null)
                for (int r = 0; r < rects.Length && !inside; r++) inside = Contains(rects[r], pos);
            if (inside) continue;
            if (!outside.Remove(e)) continue; // closed by an earlier callback
            try { e.OnClose(); }
            catch (Exception ex) { Debug.LogException(ex); }
        }
    }

    // ================================================================================================ update

    private void Update()
    {
        ProcessOutsideClicks();
        if (!handleBackInput) return;

        var mouse = Mouse.current;
        if (mouse != null && mouse.rightButton.wasPressedThisFrame)
        {
            rightDown = true;
            rightDownPos = mouse.position.ReadValue();
            rightDownFrame = Time.frameCount;
        }
        bool blocked = BackBlocked();
        var kb = Keyboard.current;
        if (kb != null && kb.escapeKey.wasPressedThisFrame && !blocked && !Back()) LPUI.OpenPauseMenu();
        if (mouse != null && mouse.rightButton.wasReleasedThisFrame)
        {
            bool claimed = rightClaimFrame >= rightDownFrame;
            if (rightDown && !claimed && !blocked && (mouse.position.ReadValue() - rightDownPos).sqrMagnitude <= 36f) Back();
            rightDown = false;
        }
    }
}
