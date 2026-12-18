using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Shows every long pig of an IPen as a wandering billboard sprite inside the pen's bounds.
/// Lives on the pen building's MODEL prefab next to (or below) the IPen component.
///
/// Reads only the shared contract: IPen.Pigs, LongPigData, GameState.Act, GameEvents.ActChanged / PigDied.
/// It never changes simulation state (except via the editor/dev debug keys, see notes file).
/// </summary>
[DisallowMultipleComponent]
public class PenVisuals : MonoBehaviour
{
    [Serializable]
    public class ConditionSprites
    {
        [Tooltip("Leave empty to use the built-in placeholder pixel sprites.")]
        public Sprite normal;
        public Sprite starved, obese, sick, injured, dead;
    }

    [Header("Source")]
    [Tooltip("Component implementing IPen. Empty = search this object, its parents, then its children.")]
    [SerializeField] private MonoBehaviour penSource;
    [Tooltip("Camera the sprites face. Empty = Camera.main.")]
    [SerializeField] private Camera viewCamera;

    [Header("Area")]
    [Tooltip("Optional collider that defines the walkable pen area. Empty = bounds of this model's colliders/renderers.")]
    [SerializeField] private Collider areaOverride;
    [Tooltip("Inset from the area edge (world units) so pigs stay inside the fence.")]
    [SerializeField] private float edgePadding = 0.25f;
    [Tooltip("Height of the pen floor above the model pivot.")]
    [SerializeField] private float groundOffset = 0.02f;
    [Tooltip("If a child renderer / collider whose name contains this text exists (e.g. 'Floor'), pigs stand on its top surface.")]
    [SerializeField] private string floorNameHint = "floor";
    [Tooltip("Used when no collider/renderer is found.")]
    [SerializeField] private Vector2 fallbackSize = new Vector2(3f, 3f);

    [Header("Look")]
    [SerializeField] private ConditionSprites sprites = new ConditionSprites();
    [Tooltip("Optional sprite material (e.g. URP Sprite-Lit-Default). Empty = default sprite material.")]
    [SerializeField] private Material spriteMaterial;
    [Tooltip("Optional TMP font for labels. Empty = TMP default font.")]
    [SerializeField] private TMP_FontAsset labelFont;
    [SerializeField] private LongPigVisualSettings settings = new LongPigVisualSettings();

    [Header("Debug / isolation testing")]
    [Tooltip("If no IPen is found, use an internal stub pen so this component can be tested alone (editor / dev builds only).")]
    [SerializeField] private bool stubPenWhenMissing = false;
    [SerializeField] private int stubCapacity = 8;
    [Tooltip("Ctrl + key debug keys (editor and development builds only, Ctrl without Shift/Alt). Off by default.")]
    [SerializeField] private bool debugKeys = false;
    [SerializeField] private Key debugAddPigKey = Key.P;
    [SerializeField] private Key debugCycleConditionKey = Key.O;
    [SerializeField] private Key debugKillKey = Key.K;
    [SerializeField] private Key debugRemoveKey = Key.L;
    [SerializeField] private Key debugActStyleKey = Key.J;
    [SerializeField] private Key debugFightKey = Key.U;

    // ---------------------------------------------------------------- public API

    public IPen Pen { get; private set; }
    public Material SpriteMaterial => spriteMaterial;
    public TMP_FontAsset LabelFont => labelFont;
    public Bounds Area => area;

    /// <summary>Act whose labelling style is shown (1 = names, 2+ = IDs, 3 = glitches).</summary>
    public int VisibleAct => debugActOverride > 0 ? debugActOverride : Mathf.Clamp(currentAct, 1, 3);

    public bool TryGetView(LongPigData pig, out LongPigView view) => views.TryGetValue(pig, out view);

    public Sprite GetSprite(PigCondition c)
    {
        Sprite custom = CustomSprite(c);
        if (custom != null) return custom;
        // A partial custom set falls back to its normal sprite (plus tint) before falling back to placeholders.
        if (sprites.normal != null) return sprites.normal;
        return PigSpriteLibrary.Get(c);
    }

    /// <summary>True when the condition has no dedicated sprite and the tint must carry it.</summary>
    public bool NeedsTintFallback(PigCondition c) => sprites.normal != null && CustomSprite(c) == null;

    public bool WasReportedDead(LongPigData pig) => pig != null && reportedDead.Contains(pig);

    // ---------------------------------------------------------------- internals

    private static readonly List<PenVisuals> instances = new List<PenVisuals>();
    private static int debugHandledFrame = -1;
    private static readonly HashSet<LongPigData> reportedDead = new HashSet<LongPigData>();

    private readonly Dictionary<LongPigData, LongPigView> views = new Dictionary<LongPigData, LongPigView>();
    private readonly List<LongPigView> active = new List<LongPigView>();
    private readonly List<LongPigView> leaving = new List<LongPigView>();
    private readonly HashSet<LongPigData> seen = new HashSet<LongPigData>();
    private readonly List<LongPigData> toRemove = new List<LongPigData>();

    private Transform container;
    private Bounds area;
    private float groundY;
    private Vector3 lastPos;
    private bool areaValid;
    private float penSearchTimer;
    private int currentAct = 1;
    private int debugActOverride;
    private bool isPreview;
    private StubPen stub;

    private Sprite CustomSprite(PigCondition c)
    {
        switch (c)
        {
            case PigCondition.Normal: return sprites.normal;
            case PigCondition.Starved: return sprites.starved;
            case PigCondition.Obese: return sprites.obese;
            case PigCondition.Sick: return sprites.sick;
            case PigCondition.Injured: return sprites.injured;
            case PigCondition.Dead: return sprites.dead;
            default: return null;
        }
    }

    private void Awake()
    {
        // The placement ghost instantiates the same model prefab: no pigs on the ghost.
        isPreview = GetComponentInParent<BuildingPreview>() != null;
        currentAct = GameState.Act;
    }

    private void OnEnable()
    {
        if (isPreview) return;
        instances.Add(this);
        GameEvents.ActChanged += OnActChanged;
        GameEvents.PigDied += OnPigDied;
        if (container != null) container.gameObject.SetActive(true);
    }

    private void OnDisable()
    {
        instances.Remove(this);
        GameEvents.ActChanged -= OnActChanged;
        GameEvents.PigDied -= OnPigDied;
        if (container != null) container.gameObject.SetActive(false);
    }

    private void OnDestroy()
    {
        if (container != null) Destroy(container.gameObject);
        // Release references so dead pigs do not accumulate across runs.
        foreach (var kv in views) reportedDead.Remove(kv.Key);
    }

    private void OnActChanged(int act)
    {
        if (act >= 1 && act <= 3) currentAct = act;
    }

    private static void OnPigDied(LongPigData pig)
    {
        if (pig == null) return;
        reportedDead.Add(pig);
        if (reportedDead.Count > 512) reportedDead.Clear(); // safety cap, only used for exit animation choice
    }

    private void Start()
    {
        if (isPreview) return;
        // Pig views are not parented to the model so model scale never distorts sprites.
        container = new GameObject($"PenVisuals ({name})").transform;
        ResolvePen();
        RecomputeArea();
    }

    private void ResolvePen()
    {
        if (penSource is IPen fromField) { Pen = fromField; return; }
        IPen found = GetComponent<IPen>() ?? GetComponentInParent<IPen>() ?? GetComponentInChildren<IPen>();
        if (found != null)
        {
            Pen = found;
            if (stub != null) { ClearAllViews(); stub = null; }
            return;
        }
        if (Pen == null && stubPenWhenMissing && (Application.isEditor || Debug.isDebugBuild))
        {
            stub = new StubPen(stubCapacity);
            Pen = stub;
        }
    }

    private void RecomputeArea()
    {
        lastPos = transform.position;
        Bounds b = default;
        bool has = false;

        if (areaOverride != null) { b = areaOverride.bounds; has = true; }
        else
        {
            foreach (Collider c in GetComponentsInChildren<Collider>())
            {
                if (!has) { b = c.bounds; has = true; } else b.Encapsulate(c.bounds);
            }
            if (!has)
            {
                foreach (Renderer r in GetComponentsInChildren<Renderer>())
                {
                    if (!has) { b = r.bounds; has = true; } else b.Encapsulate(r.bounds);
                }
            }
        }
        if (!has) b = new Bounds(transform.position, new Vector3(fallbackSize.x, 0f, fallbackSize.y));

        Vector3 size = b.size;
        size.x = Mathf.Max(0.1f, size.x - edgePadding * 2f);
        size.z = Mathf.Max(0.1f, size.z - edgePadding * 2f);
        size.y = 0f;
        groundY = transform.position.y + groundOffset;
        if (!string.IsNullOrEmpty(floorNameHint) && TryFindFloorTop(out float floorTop))
            groundY = Mathf.Max(groundY, floorTop + 0.01f);
        area = new Bounds(new Vector3(b.center.x, groundY, b.center.z), size);
        areaValid = true;

        foreach (LongPigView v in active) v.Confine(area, groundY);
    }

    private bool TryFindFloorTop(out float top)
    {
        top = 0f;
        bool found = false;
        string hint = floorNameHint.ToLowerInvariant();
        foreach (Renderer r in GetComponentsInChildren<Renderer>())
        {
            if (r == null || (container != null && r.transform.IsChildOf(container)) || !r.name.ToLowerInvariant().Contains(hint)) continue;
            top = found ? Mathf.Max(top, r.bounds.max.y) : r.bounds.max.y;
            found = true;
        }
        if (!found)
        {
            foreach (Collider c in GetComponentsInChildren<Collider>())
            {
                if (c == null || !c.name.ToLowerInvariant().Contains(hint)) continue;
                top = found ? Mathf.Max(top, c.bounds.max.y) : c.bounds.max.y;
                found = true;
            }
        }
        return found;
    }

    private void Update()
    {
        if (isPreview || container == null) return;

        // Another task may add the IPen component later (or the stub may be replaced).
        if (stub != null || Pen == null)
        {
            penSearchTimer -= Time.deltaTime;
            if (penSearchTimer <= 0f) { penSearchTimer = 1f; ResolvePen(); }
        }
        if (GameState.Act >= 1 && GameState.Act <= 3) currentAct = GameState.Act;
        if (!areaValid || (transform.position - lastPos).sqrMagnitude > 0.0001f) RecomputeArea();

        HandleDebugKeys();
        SyncViews();
        TickViews(Time.deltaTime);
    }

    private void SyncViews()
    {
        seen.Clear();
        IReadOnlyList<LongPigData> pigs = Pen?.Pigs;
        if (pigs != null)
        {
            for (int i = 0; i < pigs.Count; i++)
            {
                LongPigData pig = pigs[i];
                if (pig == null) continue;
                seen.Add(pig);
                if (!views.ContainsKey(pig)) Spawn(pig);
            }
        }

        toRemove.Clear();
        foreach (var kv in views) if (!seen.Contains(kv.Key)) toRemove.Add(kv.Key);
        foreach (LongPigData pig in toRemove)
        {
            LongPigView v = views[pig];
            views.Remove(pig);
            active.Remove(v);
            if (v != null) { v.BeginLeave(); leaving.Add(v); }
            reportedDead.Remove(pig);
        }
    }

    private void Spawn(LongPigData pig)
    {
        var go = new GameObject(string.IsNullOrEmpty(pig.Name) ? LongPigView.FormatId(pig.Id) : pig.Name);
        go.transform.SetParent(container, false);
        var view = go.AddComponent<LongPigView>();
        Vector3 start = new Vector3(
            UnityEngine.Random.Range(area.min.x, area.max.x), groundY,
            UnityEngine.Random.Range(area.min.z, area.max.z));
        view.Init(this, pig, settings, start);
        views[pig] = view;
        active.Add(view);
    }

    private void TickViews(float dt)
    {
        Camera cam = viewCamera != null ? viewCamera : Camera.main;
        Mouse mouse = Mouse.current;
        Vector2 mousePos = mouse != null ? mouse.position.ReadValue() : Vector2.zero;
        bool hasMouse = mouse != null;

        int cap = Pen != null ? Pen.Capacity : 0;
        float crowding = cap > 0 ? active.Count / (float)cap : 0f;

        for (int i = 0; i < active.Count; i++)
            active[i].Tick(dt, area, groundY, crowding, active, cam, mousePos, hasMouse);

        for (int i = leaving.Count - 1; i >= 0; i--)
        {
            LongPigView v = leaving[i];
            if (v == null || v.IsFinished) { leaving.RemoveAt(i); continue; }
            v.Tick(dt, area, groundY, crowding, active, cam, mousePos, hasMouse);
            if (v.IsFinished) leaving.RemoveAt(i);
        }
    }

    private void ClearAllViews()
    {
        foreach (LongPigView v in active) if (v != null) Destroy(v.gameObject);
        foreach (LongPigView v in leaving) if (v != null) Destroy(v.gameObject);
        active.Clear();
        leaving.Clear();
        views.Clear();
    }

    private void OnDrawGizmosSelected()
    {
        if (!areaValid) return;
        Gizmos.color = new Color(0.5f, 0.7f, 1f, 0.8f);
        Gizmos.DrawWireCube(area.center, new Vector3(area.size.x, 0.05f, area.size.z));
    }

    // ---------------------------------------------------------------- debug (isolation testing)

    private static readonly string[] stubNames =
    {
        "Ellie", "Tom", "Greta", "Jonas", "Mila", "Ben", "Clara", "Otto", "Rosa", "Finn", "Lotte", "Sam"
    };
    private static int stubNextId = 341;

    private void HandleDebugKeys()
    {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        if (!debugKeys || debugHandledFrame == Time.frameCount) return;
        Keyboard kb = Keyboard.current;
        if (kb == null || !kb.ctrlKey.isPressed || kb.shiftKey.isPressed || kb.altKey.isPressed) return;

        bool add = Pressed(kb, debugAddPigKey), cycle = Pressed(kb, debugCycleConditionKey), kill = Pressed(kb, debugKillKey);
        bool remove = Pressed(kb, debugRemoveKey), actStyle = Pressed(kb, debugActStyleKey), fight = Pressed(kb, debugFightKey);
        if (!(add || cycle || kill || remove || actStyle || fight)) return;

        // Only the pen closest to the mouse reacts.
        PenVisuals target = ClosestToMouse();
        if (target != this) return;
        debugHandledFrame = Time.frameCount;

        IReadOnlyList<LongPigData> pigs = Pen?.Pigs;
        if (add && Pen != null)
        {
            var pig = new LongPigData
            {
                Id = stubNextId++,
                Name = stubNames[UnityEngine.Random.Range(0, stubNames.Length)],
                Weight = UnityEngine.Random.Range(45f, 60f), Health = 1f, Stress = 0.15f
            };
            if (!Pen.TryAddPig(pig)) Debug.Log("[PenVisuals] Pen is full.");
        }
        if (cycle && pigs != null && pigs.Count > 0)
        {
            // Cycle one random living pig through the conditions.
            LongPigData p = RandomAlive(pigs);
            if (p != null)
            {
                PigBalanceConfig bal = GameConfig.Instance.PigBalance;
                switch (LongPigView.Evaluate(p, settings))
                {
                    case PigCondition.Normal: p.Weight = bal.underweightKg - 10f; break;              // -> starved
                    case PigCondition.Starved: p.Weight = bal.obeseKg + 20f; break;                   // -> obese
                    case PigCondition.Obese: p.Weight = 75f; p.Health = bal.sickHealthThreshold - 0.1f; p.Stress = 0.2f; break; // -> sick
                    case PigCondition.Sick: p.Health = settings.injuredBelowHealth - 0.1f; p.Stress = Mathf.Max(settings.injuredAboveStress, settings.fightAboveStress) + 0.05f; break; // -> injured + fighting
                    default: p.Weight = 75f; p.Health = 1f; p.Stress = 0.15f; break;                       // -> normal
                }
            }
        }
        if (kill && pigs != null)
        {
            LongPigData p = RandomAlive(pigs);
            if (p != null) p.Alive = false; // corpse stays in the pen until removed (Ctrl+L)
        }
        if (remove && pigs != null && pigs.Count > 0)
        {
            // Remove: dead ones first (corpse linger), else a living one (sent to butcher -> fade).
            LongPigData p = null;
            for (int i = 0; i < pigs.Count; i++) if (!pigs[i].Alive) { p = pigs[i]; break; }
            if (p == null) p = pigs[UnityEngine.Random.Range(0, pigs.Count)];
            Pen.RemovePig(p);
        }
        if (actStyle)
        {
            // Local preview of label style only; does NOT fire GameEvents.ActChanged.
            int next = VisibleAct % 3 + 1;
            foreach (PenVisuals pv in instances) pv.debugActOverride = next;
            Debug.Log($"[PenVisuals] Label style preview: Act {next}");
        }
        if (fight && pigs != null)
        {
            // Toggle a fight: stress everybody up, or calm them down.
            bool calm = false;
            for (int i = 0; i < pigs.Count; i++) if (pigs[i].Stress >= settings.fightAboveStress) { calm = true; break; }
            for (int i = 0; i < pigs.Count; i++) pigs[i].Stress = calm ? 0.15f : settings.fightAboveStress + 0.1f;
        }
#endif
    }

    private static bool Pressed(Keyboard kb, Key key) => key != Key.None && kb[key].wasPressedThisFrame;

    private static LongPigData RandomAlive(IReadOnlyList<LongPigData> pigs)
    {
        int n = pigs.Count;
        if (n == 0) return null;
        int start = UnityEngine.Random.Range(0, n);
        for (int i = 0; i < n; i++)
        {
            LongPigData p = pigs[(start + i) % n];
            if (p != null && p.Alive) return p;
        }
        return null;
    }

    private static PenVisuals ClosestToMouse()
    {
        Mouse mouse = Mouse.current;
        Camera cam = Camera.main;
        PenVisuals best = null;
        float bestD = float.MaxValue;
        foreach (PenVisuals pv in instances)
        {
            if (pv == null || !pv.debugKeys) continue;
            Camera c = pv.viewCamera != null ? pv.viewCamera : cam;
            float d = 0f;
            if (mouse != null && c != null)
            {
                Vector3 sp = c.WorldToScreenPoint(pv.area.center);
                d = Vector2.Distance(mouse.position.ReadValue(), sp);
            }
            if (d < bestD) { bestD = d; best = pv; }
        }
        return best;
    }

    /// <summary>Minimal in-memory pen used only when no real IPen exists (isolation testing).</summary>
    private sealed class StubPen : IPen
    {
        private readonly List<LongPigData> pigs = new List<LongPigData>();
        public StubPen(int capacity) { Capacity = Mathf.Max(1, capacity); }
        public IReadOnlyList<LongPigData> Pigs => pigs;
        public int Capacity { get; }
        public FeedType Feed { get; set; } = FeedType.Standard;
        public bool TryAddPig(LongPigData pig)
        {
            if (pig == null || pigs.Count >= Capacity || pigs.Contains(pig)) return false;
            pigs.Add(pig);
            return true;
        }
        public void RemovePig(LongPigData pig) => pigs.Remove(pig);
    }
}
