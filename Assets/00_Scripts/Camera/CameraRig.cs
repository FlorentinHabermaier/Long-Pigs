using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

/// <summary>
/// Top-down management camera for the Long Pigs farm. Lives on Main Camera (keep the same Camera object, other
/// systems hold references to it). Fixed yaw (no rotation, like the building grid), pitch ~56 degrees.
///
/// Controls: WASD / arrow keys pan (Shift = faster), left drag (drag and drop the map, &gt; 8 px), middle mouse drag or
/// right drag (&gt; 6 px) pans 1:1 (the ground
/// point stays under the cursor), scroll wheel zooms toward the cursor (ignored over UI), Home recentres on the
/// starter farm. <see cref="JumpTo(Vector3,float,float)"/> / <see cref="JumpToScreen"/> ease the camera to a point
/// (alert click-to-jump, crisis framing).
/// All motion uses unscaled time, so the camera still works while timeScale is 0 (crisis / end screen), but input
/// is ignored while InputGate.ModalOpen (looked up by reflection so this file compiles without it) or while a
/// text field has focus.
/// The focus point is clamped to the BuildingGrid bounds (50x50 at y = -3, centred on world origin by default).
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(100)]
public class CameraRig : MonoBehaviour
{
    public static CameraRig Instance { get; private set; }

    [Header("Pose")]
    [SerializeField, Range(30f, 89f)] private float pitch = 56f;
    [SerializeField] private float yaw = 0f;
    [Tooltip("Starting focus point on the ground (starter farm around grid centre).")]
    [SerializeField] private Vector3 startFocus = new Vector3(0.5f, -3f, 0.5f);
    [Tooltip("Starting distance from the focus point (~14 units of height at 56 degrees).")]
    [SerializeField] private float startDistance = 17f;

    [Header("Zoom")]
    [SerializeField] private float minDistance = 7f;
    [SerializeField] private float maxDistance = 42f;
    [Tooltip("Fraction of the current distance per scroll notch.")]
    [SerializeField] private float zoomStep = 0.12f;
    [SerializeField] private bool zoomTowardCursor = true;

    [Header("Pan")]
    [Tooltip("Keyboard pan speed in world units per second at distance 10 (scales with zoom).")]
    [SerializeField] private float panSpeed = 9f;
    [SerializeField] private float fastMultiplier = 2.2f;
    [SerializeField] private bool middleMouseDrag = true;
    [Tooltip("Right-drag (more than 6 px) pans too: trackpad-friendly. A short right click stays 'back / cancel'.")]
    [SerializeField] private bool rightMouseDrag = true;
    [Tooltip("Left-drag (more than 8 px) grabs the map and pans it. A short left click still selects.")]
    [SerializeField] private bool leftMouseDrag = true;
    [Tooltip("How far the map moves per pixel of mouse drag (1 = the grabbed point stays under the cursor).")]
    [SerializeField, Range(0.1f, 1f)] private float dragSensitivity = 1f;

    [Header("Smoothing")]
    [Tooltip("Higher = snappier. Exponential smoothing rate per second.")]
    [SerializeField] private float panSharpness = 12f;
    [SerializeField] private float zoomSharpness = 10f;

    [Header("Bounds")]
    [Tooltip("Ground height of the grid. Overwritten from the BuildingGrid when found.")]
    [SerializeField] private float groundY = -3f;
    [Tooltip("Fallback bounds (x, z min / max) when no BuildingGrid is found.")]
    [SerializeField] private Rect fallbackBounds = new Rect(-25f, -25f, 50f, 50f);
    [Tooltip("How far (world units) the focus may go past the grid edge.")]
    [SerializeField] private float edgeMargin = 2f;

    private Vector3 focus, targetFocus;
    private float distance, targetDistance;
    private Rect bounds;
    private bool dragging;
    private Vector3 dragAnchor;
    private Camera cam;

    // right-drag pan (starts only after the cursor moved > 6 px, so a right click is still "back")
    private bool rightArmed;
    private Vector2 rightDownPos;

    // left-drag pan (drag and drop the map; starts after > 8 px, so a left click still selects)
    private bool leftArmed, leftWasDrag;
    private bool middleDragging; // only the middle-drag block may end a middle drag (it used to end every drag)
    private Vector2 leftDownPos;
    private BuildingSystem buildSystem;

    // eased jump (alert click, crisis framing, frame selection)
    private bool jumping;
    private float jumpT, jumpDuration;
    private Vector3 jumpFromFocus, jumpToFocus;
    private float jumpFromDist, jumpToDist;


    public Vector3 Focus => focus;
    public float Distance => distance;
    public Rect Bounds => bounds;

    private void Awake()
    {
        Instance = this;
        cam = GetComponent<Camera>();
        if (cam == null) cam = Camera.main;
        RefreshBounds();
        // Home is the middle of the building grid (the farm starts empty); without a grid the serialized start focus.
        if (FindFirstObjectByType<BuildingGrid>() != null) startFocus = new Vector3(bounds.center.x, groundY, bounds.center.y);
        SetPose(startFocus, startDistance, true);
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    // ----------------------------------------------------------------- public API

    /// <summary>Re-reads the BuildingGrid bounds (call after the grid is created or moved).</summary>
    public void RefreshBounds()
    {
        var grid = FindFirstObjectByType<BuildingGrid>();
        if (grid != null)
        {
            int w = grid.Width > 0 ? grid.Width : 50, h = grid.Height > 0 ? grid.Height : 50;
            float cs = BuildingSystem.CellSize;
            Vector3 o = grid.transform.position;
            bounds = new Rect(o.x, o.z, w * cs, h * cs);
            groundY = o.y;
        }
        else bounds = fallbackBounds;
    }

    /// <summary>Moves the camera to look at a ground point. instant = no smoothing.</summary>
    public void FocusOn(Vector3 worldPoint, bool instant = false)
    {
        targetFocus = ClampFocus(new Vector3(worldPoint.x, groundY, worldPoint.z));
        if (instant) { focus = targetFocus; Apply(); }
    }

    /// <summary>Sets focus and zoom distance together.</summary>
    public void SetPose(Vector3 worldPoint, float dist, bool instant = false)
    {
        targetDistance = Mathf.Clamp(dist, minDistance, MaxDist);
        if (instant) distance = targetDistance;
        FocusOn(worldPoint, instant);
        if (instant) Apply();
    }

    /// <summary>Changes where Home recentres to.</summary>
    public void SetHome(Vector3 worldPoint, float dist = -1f)
    {
        startFocus = worldPoint;
        if (dist > 0f) startDistance = dist;
    }

    public void ResetView(bool instant = false) => SetPose(startFocus, startDistance, instant);

    /// <summary>True while an eased <see cref="JumpTo(Vector3,float,float)"/> is running.</summary>
    public bool IsJumping => jumping;

    /// <summary>
    /// Eased camera jump (unscaled time, works while paused): the ground point under <paramref name="worldPoint"/> ends
    /// up at the screen centre. <paramref name="dist"/> &lt;= 0 keeps the current zoom. Used by the alert feed
    /// (click-to-jump), the tutorial and the crisis memo.
    /// </summary>
    public void JumpTo(Vector3 worldPoint, float duration = 0.35f, float dist = -1f)
    {
        StartJump(new Vector3(worldPoint.x, groundY, worldPoint.z), dist, duration);
    }

    /// <summary>Jumps so the building's centre sits at the screen centre.</summary>
    public void JumpTo(Building building, float duration = 0.35f, float dist = -1f)
    {
        if (building == null) return;
        JumpTo(building.transform.position, duration, dist);
    }

    /// <summary>
    /// Eased jump that puts <paramref name="worldPoint"/> at a given point of the 1920x1080 reference screen
    /// (x from the left, y from the top), e.g. (778, 540) = centre of the free world area while the inspector is open,
    /// (560, 540) = left of the crisis memo. <paramref name="dist"/> &lt;= 0 keeps the current zoom.
    /// </summary>
    public void JumpToScreen(Vector3 worldPoint, Vector2 referenceScreenPos, float duration = 0.35f, float dist = -1f)
    {
        if (cam == null) cam = GetComponent<Camera>();
        float d = dist > 0f ? Mathf.Clamp(dist, minDistance, MaxDist) : targetDistance;
        Vector3 ground = new Vector3(worldPoint.x, groundY, worldPoint.z);
        Vector3 offset = Vector3.zero;
        if (cam != null && Screen.width > 0 && Screen.height > 0)
        {
            // Where would the reference point land if the camera looked straight at the ground point from distance d?
            Vector2 screen = new Vector2(referenceScreenPos.x / 1920f * Screen.width, (1f - referenceScreenPos.y / 1080f) * Screen.height);
            Quaternion rot = Quaternion.Euler(pitch, yaw, 0f);
            Vector3 camPos = ground - rot * Vector3.forward * d;
            Ray ray = RayFrom(camPos, rot, screen);
            var plane = new Plane(Vector3.up, new Vector3(0f, groundY, 0f));
            if (plane.Raycast(ray, out float enter))
            {
                Vector3 hit = ray.GetPoint(enter);
                offset = ground - hit; // shift the focus so the point moves to the requested pixel
                offset.y = 0f;
            }
        }
        StartJump(ground + offset, d, duration);
    }

    /// <summary>Cancels a running jump (player input takes over).</summary>
    public void CancelJump() => jumping = false;

    private void StartJump(Vector3 to, float dist, float duration)
    {
        jumpFromFocus = targetFocus;
        jumpFromDist = targetDistance;
        jumpToFocus = ClampFocus(to);
        jumpToDist = dist > 0f ? Mathf.Clamp(dist, minDistance, MaxDist) : targetDistance;
        jumpDuration = Mathf.Max(0.01f, duration);
        jumpT = 0f;
        jumping = true;
        dragging = false;
        middleDragging = false;
    }

    /// <summary>Ray through a screen pixel for a hypothetical camera pose (same projection as the real camera).</summary>
    private Ray RayFrom(Vector3 camPos, Quaternion rot, Vector2 screen)
    {
        float fov = cam != null ? cam.fieldOfView : 60f;
        float aspect = cam != null && cam.aspect > 0f ? cam.aspect : 16f / 9f;
        float nx = (screen.x / Mathf.Max(1, Screen.width)) * 2f - 1f;
        float ny = (screen.y / Mathf.Max(1, Screen.height)) * 2f - 1f;
        float tan = Mathf.Tan(fov * 0.5f * Mathf.Deg2Rad);
        Vector3 dirLocal = new Vector3(nx * tan * aspect, ny * tan, 1f);
        return new Ray(camPos, rot * dirLocal.normalized);
    }

    // ----------------------------------------------------------------- update

    private void LateUpdate()
    {
        if (cam == null) cam = GetComponent<Camera>();
        float dt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);

        if (InputAllowed()) HandleInput(dt);
        else { dragging = false; rightArmed = false; leftArmed = false; middleDragging = false; }

        if (jumping)
        {
            jumpT += dt;
            float k = Mathf.Clamp01(jumpT / jumpDuration);
            float e = 1f - (1f - k) * (1f - k) * (1f - k); // ease out cubic
            targetFocus = Vector3.Lerp(jumpFromFocus, jumpToFocus, e);
            targetDistance = Mathf.Lerp(jumpFromDist, jumpToDist, e);
            focus = targetFocus;
            distance = targetDistance;
            if (k >= 1f) jumping = false;
            Apply();
            return;
        }

        // Window resizes / zoom changes alter the visible footprint: keep the view on the ground every frame.
        float maxNow = MaxDist;
        if (targetDistance > maxNow) targetDistance = maxNow;
        if (!dragging) targetFocus = ClampFocus(targetFocus);

        float kp = 1f - Mathf.Exp(-panSharpness * dt);
        float kz = 1f - Mathf.Exp(-zoomSharpness * dt);
        focus = dragging ? targetFocus : Vector3.Lerp(focus, targetFocus, kp);
        distance = Mathf.Lerp(distance, targetDistance, kz);
        Apply();
    }

    private void HandleInput(float dt)
    {
        var kb = Keyboard.current;
        var mouse = Mouse.current;

        // Keyboard pan (skipped while Ctrl/Alt held: those are debug / shortcut combos).
        if (kb != null && !kb.ctrlKey.isPressed && !kb.altKey.isPressed && !TextFieldFocused())
        {
            Vector2 dir = Vector2.zero;
            if (kb.wKey.isPressed || kb.upArrowKey.isPressed) dir.y += 1f;
            if (kb.sKey.isPressed || kb.downArrowKey.isPressed) dir.y -= 1f;
            if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) dir.x += 1f;
            if (kb.aKey.isPressed || kb.leftArrowKey.isPressed) dir.x -= 1f;
            if (dir != Vector2.zero)
            {
                jumping = false;
                dir.Normalize();
                float speed = panSpeed * Mathf.Max(0.6f, targetDistance / 10f) * (kb.shiftKey.isPressed ? fastMultiplier : 1f);
                Quaternion yawRot = Quaternion.Euler(0f, yaw, 0f);
                Vector3 move = yawRot * new Vector3(dir.x, 0f, dir.y) * speed * dt;
                targetFocus = ClampFocus(targetFocus + move);
            }
            if (kb.homeKey.wasPressedThisFrame) { jumping = false; ResetView(); }
        }

        if (mouse == null || cam == null) return;
        Vector2 mp = mouse.position.ReadValue();

        // Middle mouse drag: keep the grabbed ground point under the cursor.
        if (middleMouseDrag)
        {
            if (mouse.middleButton.wasPressedThisFrame && !dragging && !PointerOverUI() && GroundPoint(mp, out dragAnchor))
            {
                dragging = true;
                middleDragging = true;
                jumping = false;
                rightArmed = false;
                focus = targetFocus; // stop residual smoothing so the drag is 1:1
                Apply();
                GroundPoint(mp, out dragAnchor);
            }
            if (dragging && middleDragging)
            {
                if (!mouse.middleButton.isPressed) { dragging = false; middleDragging = false; }
                else if (GroundPoint(mp, out Vector3 now))
                {
                    Vector3 delta = (dragAnchor - now) * dragSensitivity;
                    delta.y = 0f;
                    targetFocus = ClampFocus(targetFocus + delta);
                    focus = targetFocus;
                    Apply();
                    // anchor stays the same world point; recompute so clamping does not cause drift
                    if (!GroundPoint(mp, out dragAnchor)) { dragging = false; middleDragging = false; }
                }
            }
        }

        // Right drag (> 6 px): pan like the middle button. A short right click is left to "back / cancel".
        if (rightMouseDrag)
        {
            if (mouse.rightButton.wasPressedThisFrame && !PointerOverUI())
            {
                rightArmed = true;
                rightDownPos = mp;
            }
            if (rightArmed && !dragging && mouse.rightButton.isPressed && (mp - rightDownPos).sqrMagnitude > 36f
                && GroundPoint(rightDownPos, out dragAnchor))
            {
                dragging = true;
                jumping = false;
                focus = targetFocus;
                Apply();
                GroundPoint(rightDownPos, out dragAnchor);
            }
            if (rightArmed && dragging && !MiddleHeld(mouse))
            {
                if (!mouse.rightButton.isPressed) { dragging = false; rightArmed = false; }
                else if (GroundPoint(mp, out Vector3 now))
                {
                    Vector3 delta = (dragAnchor - now) * dragSensitivity;
                    delta.y = 0f;
                    targetFocus = ClampFocus(targetFocus + delta);
                    focus = targetFocus;
                    Apply();
                    if (!GroundPoint(mp, out dragAnchor)) { dragging = false; rightArmed = false; }
                }
            }
            if (!mouse.rightButton.isPressed && !dragging) rightArmed = false;
        }

        // Left drag (> 8 px): grab the map and move it (drag and drop). Off while placing buildings or laying belts.
        if (leftMouseDrag)
        {
            if (mouse.leftButton.wasPressedThisFrame)
            {
                leftArmed = !PointerOverUI() && !BuildToolActive() && !dragging;
                leftDownPos = mp;
                leftWasDrag = false;
            }
            if (leftArmed && !dragging && mouse.leftButton.isPressed && (mp - leftDownPos).sqrMagnitude > 64f
                && GroundPoint(leftDownPos, out dragAnchor))
            {
                dragging = true;
                leftWasDrag = true;
                jumping = false;
                focus = targetFocus;
                Apply();
                GroundPoint(leftDownPos, out dragAnchor);
            }
            if (leftArmed && dragging && leftWasDrag)
            {
                if (!mouse.leftButton.isPressed) { dragging = false; leftArmed = false; }
                else if (GroundPoint(mp, out Vector3 now))
                {
                    Vector3 delta = (dragAnchor - now) * dragSensitivity;
                    delta.y = 0f;
                    targetFocus = ClampFocus(targetFocus + delta);
                    focus = targetFocus;
                    Apply();
                    if (!GroundPoint(mp, out dragAnchor)) { dragging = false; leftArmed = false; }
                }
            }
            if (!mouse.leftButton.isPressed && !dragging) leftArmed = false;
        }

        // Scroll zoom (ignored over UI).
        float scroll = mouse.scroll.ReadValue().y;
        if (Mathf.Abs(scroll) > 0.01f && !PointerOverUI())
        {
            float notches = Mathf.Clamp(scroll / 120f, -3f, 3f);
            if (Mathf.Abs(notches) < 0.05f) notches = Mathf.Sign(scroll) * Mathf.Min(1f, Mathf.Abs(scroll)); // trackpads / non-120 deltas
            jumping = false;
            float old = targetDistance;
            targetDistance = Mathf.Clamp(targetDistance * Mathf.Pow(1f - zoomStep, notches), minDistance, MaxDist);
            if (zoomTowardCursor && !dragging && GroundPoint(mp, out Vector3 hit) && old > 0.001f)
            {
                float t = 1f - targetDistance / old; // positive when zooming in
                targetFocus = ClampFocus(targetFocus + new Vector3(hit.x - targetFocus.x, 0f, hit.z - targetFocus.z) * t);
            }
        }
    }

    private static bool MiddleHeld(Mouse mouse) => mouse.middleButton.isPressed;

    private bool BuildToolActive()
    {
        if (buildSystem == null) buildSystem = FindAnyObjectByType<BuildingSystem>();
        return buildSystem != null && (buildSystem.isPlacing || buildSystem.IsPlacingBelts);
    }

    /// <summary>True while the left button is dragging the map.</summary>
    public bool IsLeftDragging => leftWasDrag && dragging;

    /// <summary>
    /// A left click on the world: the left button was released this frame and that press did not become a map drag.
    /// World click handlers (selection, Butcher collect, Feed Store) use this instead of "pressed", so grabbing the map
    /// never selects or opens anything.
    /// </summary>
    public static bool WorldClickReleased(Mouse mouse) =>
        mouse != null && mouse.leftButton.wasReleasedThisFrame && (Instance == null || !Instance.leftWasDrag);

    /// <summary>True while the right button is dragging the camera (other systems can ignore that right release).</summary>
    public bool IsRightDragging => rightArmed && dragging;

    private void Apply()
    {
        Quaternion rot = Quaternion.Euler(pitch, yaw, 0f);
        transform.SetPositionAndRotation(focus - rot * Vector3.forward * distance, rot);
    }

    /// <summary>
    /// Keeps the whole view on the ground plane (team 2026-12-17: never see the edge of the floor). The four screen
    /// corners are projected onto the ground for the target zoom; the focus is clamped so that this footprint stays inside
    /// the grid bounds. If the footprint is wider than the grid, the focus centres on that axis (zoom is capped too, see
    /// <see cref="MaxDistanceForBounds"/>).
    /// </summary>
    private Vector3 ClampFocus(Vector3 p)
    {
        p.y = groundY;
        if (!VisibleExtents(targetDistance, out Vector2 lo, out Vector2 hi))
        {
            p.x = Mathf.Clamp(p.x, bounds.xMin, bounds.xMax);
            p.z = Mathf.Clamp(p.z, bounds.yMin, bounds.yMax);
            return p;
        }
        p.x = ClampAxis(p.x, bounds.xMin - lo.x, bounds.xMax - hi.x, bounds.center.x);
        p.z = ClampAxis(p.z, bounds.yMin - lo.y, bounds.yMax - hi.y, bounds.center.y);
        return p;
    }

    private static float ClampAxis(float v, float min, float max, float centre) => min > max ? centre : Mathf.Clamp(v, min, max);

    /// <summary>Ground footprint of the screen corners relative to the focus point (x/z offsets) at a given distance.</summary>
    private bool VisibleExtents(float dist, out Vector2 lo, out Vector2 hi)
    {
        lo = new Vector2(float.MaxValue, float.MaxValue);
        hi = new Vector2(float.MinValue, float.MinValue);
        Quaternion rot = Quaternion.Euler(pitch, yaw, 0f);
        Vector3 f = new Vector3(0f, groundY, 0f);
        Vector3 camPos = f - rot * Vector3.forward * dist;
        float w = Mathf.Max(1, Screen.width), h = Mathf.Max(1, Screen.height);
        for (int i = 0; i < 4; i++)
        {
            var corner = new Vector2((i & 1) == 0 ? 0f : w, (i & 2) == 0 ? 0f : h);
            Ray r = RayFrom(camPos, rot, corner);
            if (r.direction.y >= -0.01f) return false; // corner above the horizon: cannot bound it
            float t = (groundY - r.origin.y) / r.direction.y;
            Vector3 hit = r.origin + r.direction * t;
            lo = Vector2.Min(lo, new Vector2(hit.x, hit.z));
            hi = Vector2.Max(hi, new Vector2(hit.x, hit.z));
        }
        return true;
    }

    /// <summary>Largest zoom distance at which the view still fits inside the grid (the footprint grows linearly).</summary>
    private float MaxDistanceForBounds()
    {
        if (!VisibleExtents(1f, out Vector2 lo, out Vector2 hi)) return maxDistance;
        Vector2 span = hi - lo;
        if (span.x <= 0f || span.y <= 0f) return maxDistance;
        float k = Mathf.Min(bounds.width / span.x, bounds.height / span.y);
        return Mathf.Max(minDistance, Mathf.Min(maxDistance, k * 0.98f));
    }

    private float MaxDist => MaxDistanceForBounds();

    private bool GroundPoint(Vector2 screen, out Vector3 point)
    {
        point = default;
        if (cam == null) return false;
        Ray ray = cam.ScreenPointToRay(new Vector3(screen.x, screen.y, 0f));
        var plane = new Plane(Vector3.up, new Vector3(0f, groundY, 0f));
        if (!plane.Raycast(ray, out float enter) || enter > 1000f) return false;
        point = ray.GetPoint(enter);
        return true;
    }

    // ----------------------------------------------------------------- gating

    private static bool InputAllowed()
    {
        if (!Application.isFocused) return false;
        return !ModalOpen();
    }

    /// <summary>Camera input pauses while a blocking modal (end screen, pushed panel) is open; during Butch's crisis prompt the
    /// keyboard pan stays on. The feed store is docked and non-blocking, so the farm can still be panned while shopping.</summary>
    private static bool ModalOpen()
    {
        if (!InputGate.BlockingModalOpen) return false;
        // The crisis prompt keeps the camera usable (ui-spec 7.9): the decision is made looking at the pen.
        // The prompt's click blocker still keeps mouse drag / zoom on the card from reaching the world.
        return LPUI.EndScreenShowing || !LPCrisis.IsOpen;
    }

    private static bool PointerOverUI()
    {
        var es = EventSystem.current;
        return es != null && es.IsPointerOverGameObject();
    }

    private static bool TextFieldFocused()
    {
        var es = EventSystem.current;
        var go = es != null ? es.currentSelectedGameObject : null;
        if (go == null) return false;
        var tmp = go.GetComponent<TMP_InputField>();
        if (tmp != null && tmp.isFocused) return true;
        var legacy = go.GetComponent<UnityEngine.UI.InputField>();
        return legacy != null && legacy.isFocused;
    }

#if UNITY_EDITOR
    private void OnValidate()
    {
        minDistance = Mathf.Max(1f, minDistance);
        maxDistance = Mathf.Max(minDistance, maxDistance);
        startDistance = Mathf.Clamp(startDistance, minDistance, maxDistance);
    }
#endif
}
