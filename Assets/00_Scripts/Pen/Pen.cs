using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// A pen that holds long pigs. Lives on the MODEL prefab of a pen building (next to BuildingModel).
///
/// Capacity = number of BuildingShapeUnit cells in the footprint * pigsPerCell.
/// Capacity is the "recommended" stocking. Corporate's "density optimization" lets the player
/// stock above it, up to Capacity * maxDensity. Density = Pigs.Count / Capacity is exposed so the
/// raising / stress / visuals systems can react to overcrowding (visible on sprites, never as a meter).
///
/// This component only stores pigs and spawns their identity. Growth, stress, death and visuals are
/// owned by other tasks and talk to the pen through IPen, Density and the events below.
/// </summary>
[DisallowMultipleComponent]
public class Pen : MonoBehaviour, IPen
{
    // ---------- Registry (so other systems can find pens without scene references) ----------

    private static readonly List<Pen> all = new List<Pen>();

    /// <summary>All active pens in the scene.</summary>
    public static IReadOnlyList<Pen> All => all;

    /// <summary>Raised when any pen is enabled (placed) or disabled (demolished).</summary>
    public static event Action<Pen> PenAdded, PenRemoved;

    private static int nextId = 1;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        all.Clear();
        nextId = 1;
        PenAdded = null;
        PenRemoved = null;
    }

    // Runs after SubsystemRegistration, so it survives other tasks resetting GameEvents.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void SubscribeRunEvents()
    {
        GameEvents.ActChanged -= OnActChanged;
        GameEvents.ActChanged += OnActChanged;
    }

    /// <summary>
    /// A new run starts with act 1: give it a fresh name bag so Act 1 names stay personal.
    /// Guarded so a late act-1 event never recycles names of pigs already on the farm.
    /// Ids keep counting up on purpose (the body count persists).
    /// </summary>
    private static void OnActChanged(int act)
    {
        if (act != 1) return;
        for (int i = 0; i < all.Count; i++)
            if (all[i].pigs.Count > 0) return;
        LongPigNames.ResetRun();
    }

    /// <summary>Returns the pen that currently holds this pig, or null.</summary>
    public static Pen FindPenOf(LongPigData pig)
    {
        if (pig == null) return null;
        for (int i = 0; i < all.Count; i++)
            if (all[i].pigs.Contains(pig)) return all[i];
        return null;
    }

    /// <summary>
    /// Creates a new long pig with a unique Id and a name from the name list.
    /// The pig is not in any pen yet - use TryAddPig / SpawnPig.
    /// </summary>
    public static LongPigData CreatePig(float weight)
    {
        return new LongPigData
        {
            Id = nextId++,
            Name = LongPigNames.Next(),
            Weight = weight,
            Health = 1f,
            Stress = 0f,
            Alive = true
        };
    }

    // ---------- Tunables ----------

    [Header("Capacity")]
    [Tooltip("How many long pigs fit comfortably on one footprint cell (BuildingShapeUnit).")]
    [SerializeField, Min(1)] private int pigsPerCell = 1;

    [Tooltip("Hard stocking limit as a multiple of Capacity. 1 = no overcrowding possible, " +
             "1.5 = 'density optimization' up to 150%.")]
    [SerializeField, Range(1f, 3f)] private float maxDensity = 1.5f;

    [Tooltip("Used only if the model has no BuildingShapeUnit children (e.g. a test cube).")]
    [SerializeField, Min(1)] private int fallbackCells = 1;

    [Header("Defaults")]
    [SerializeField] private FeedType startFeed = FeedType.Standard; // SIMP2: GrowMax as default tested and rejected: it eats the cash-starved first minutes (sim_v5 slow first-timer 7 % -> 0 % promoted); the 60 free Harvest Blend rations carry Act 1, the tutorial's feed step points to GrowMax

    [Tooltip("Weight range (kg) of a newly delivered long pig created by SpawnPig().")]
    [SerializeField] private Vector2 spawnWeightRange = new Vector2(40f, 50f);

    [Header("Automation")]
    [Tooltip("Auto-ship at market weight: ready units walk onto an adjacent output belt by themselves.")]
    [SerializeField] private bool autoShip = false;
    [Tooltip("Seconds between two units stepping onto the belt.")]
    [SerializeField, Min(0.1f)] private float autoShipInterval = 0.8f;

    [Header("Debug (editor / development builds only, hold Ctrl)")]
    [SerializeField] private bool enableDebugKeys = false;
    [SerializeField] private bool showDebugLabel = false;

    // ---------- State ----------

    private readonly List<LongPigData> pigs = new List<LongPigData>();
    private int cellCount = -1;
    private FeedType feed;
    private bool isPreview;

    /// <summary>
    /// True when this pen sits on the placement ghost (BuildingPreview instantiates the same model prefab).
    /// A preview pen never registers in Pen.All, never fires PenAdded/PenRemoved and never takes pigs.
    /// </summary>
    public bool IsPreview => isPreview;

    /// <summary>Pig added / removed / feed changed. Use for refreshing sprites and info panels.</summary>
    public event Action Changed;
    public event Action<LongPigData> PigAdded, PigRemoved;
    public event Action<FeedType> FeedChanged;
    /// <summary>
    /// A pig was refused because the pen is at its hard limit (UI can flash the pen and name the pig
    /// via LongPigNames.DisplayName). The argument is the refused pig, or null for SpawnPig (no pig created).
    /// </summary>
    public event Action<LongPigData> Refused;

    // ---------- IPen ----------

    public IReadOnlyList<LongPigData> Pigs => pigs;

    /// <summary>Recommended stocking: footprint cells * pigsPerCell.</summary>
    public int Capacity => CellCount * pigsPerCell;

    public FeedType Feed
    {
        get => feed;
        set
        {
            if (feed == value) return;
            feed = value;
            FeedChanged?.Invoke(feed);
            Changed?.Invoke();
        }
    }

    public bool TryAddPig(LongPigData pig)
    {
        if (isPreview || pig == null || pigs.Contains(pig)) return false;

        if (IsFull)
        {
            Refused?.Invoke(pig);
            return false;
        }

        // A pig can only be in one pen at a time.
        Pen previous = FindPenOf(pig);
        if (previous != null) previous.RemovePig(pig);

        pigs.Add(pig);
        PigAdded?.Invoke(pig);
        Changed?.Invoke();
        return true;
    }

    public void RemovePig(LongPigData pig)
    {
        if (pig == null || !pigs.Remove(pig)) return;
        PigRemoved?.Invoke(pig);
        Changed?.Invoke();
    }

    // ---------- Automation (auto-ship onto an output belt) ----------

    /// <summary>Raised when Auto-ship is switched on or off.</summary>
    public event Action<bool> AutoShipChanged;
    /// <summary>A unit stepped onto the output belt.</summary>
    public event Action<LongPigData> UnitAutoShipped;

    /// <summary>Shown when the toggle is disabled (no output belt).</summary>
    public const string NoBeltReason = "Needs an output belt: lay a conveyor from the pen's fence, pointing away from the pen.";

    /// <summary>
    /// "Auto-ship at market weight". Switching it on without an output belt is refused (stays off).
    /// If the belt is demolished later the flag stays on but the pen idles until a belt is laid again.
    /// </summary>
    public bool AutoShip
    {
        get => autoShip;
        set
        {
            if (isPreview || autoShip == value) return;
            if (value && !HasOutputBelt) return;
            autoShip = value;
            autoShipTimer = 0.2f;
            AutoShipChanged?.Invoke(autoShip);
            Changed?.Invoke();
            if (autoShip) AutomationEvents.RaiseAutoShipEnabled(this);
        }
    }

    /// <summary>True when a conveyor leaves this pen (Auto-ship possible).</summary>
    public bool HasOutputBelt => !isPreview && OwnerBuilding != null && ConveyorNetwork.HasOutput(OwnerBuilding);

    /// <summary>Whether the toggle can be switched on, and why not.</summary>
    public bool CanAutoShip(out string reason)
    {
        reason = HasOutputBelt ? null : NoBeltReason;
        return reason == null;
    }

    /// <summary>Null when Auto-ship can run, else the reason for the disabled toggle / idle state.</summary>
    public string AutoShipBlockedReason
    {
        get
        {
            if (!HasOutputBelt) return NoBeltReason;
            return null;
        }
    }

    public const float AutoShipWeightMin = 60f, AutoShipWeightMax = 130f;
    private float autoShipWeightOverride = -1f;

    /// <summary>
    /// Weight from which Auto-ship sends a unit. Defaults to the simulation's market weight; the inspector stepper sets
    /// a per-pen value (clamped 60-130 kg). Raises AutoShipChanged so views refresh.
    /// </summary>
    public float AutoShipWeightKg
    {
        get => autoShipWeightOverride > 0f ? autoShipWeightOverride : (sim != null ? sim.MarketWeightKg : 90f);
        set
        {
            float v = Mathf.Clamp(value, AutoShipWeightMin, AutoShipWeightMax);
            if (Mathf.Approximately(v, AutoShipWeightKg)) return;
            autoShipWeightOverride = v;
            AutoShipChanged?.Invoke(autoShip);
        }
    }

    /// <summary>Living units at or above the Auto-ship weight.</summary>
    public int ReadyCount
    {
        get
        {
            int n = 0;
            float kg = AutoShipWeightKg;
            for (int i = 0; i < pigs.Count; i++) if (pigs[i].Alive && pigs[i].Weight >= kg) n++;
            return n;
        }
    }

    /// <summary>The Building this pen belongs to.</summary>
    public Building OwnerBuilding
    {
        get
        {
            if (owner == null) owner = GetComponentInParent<Building>();
            return owner;
        }
    }

    private Building owner;
    private PenSimulation sim;
    private float autoShipTimer;

    private void TickAutoShip(float dt)
    {
        if (!autoShip || isPreview || pigs.Count == 0) return;
        autoShipTimer -= dt;
        if (autoShipTimer > 0f) return;
        autoShipTimer = autoShipInterval;

        // Heaviest ready unit first.
        float kg = AutoShipWeightKg;
        LongPigData pick = null;
        for (int i = 0; i < pigs.Count; i++)
        {
            LongPigData p = pigs[i];
            if (p == null || !p.Alive || p.Weight < kg) continue;
            if (pick == null || p.Weight > pick.Weight) pick = p;
        }
        if (pick == null) return;
        Building b = OwnerBuilding;
        if (b == null) return;
        ConveyorBelt belt = ConveyorNetwork.FindFreeOutput(b);
        if (belt == null) return;

        if (!belt.TryInsert(BeltItem.ForUnit(pick), belt.Direction)) return;
        RemovePig(pick);
        UnitAutoShipped?.Invoke(pick);
        AutomationEvents.RaiseUnitAutoShipped(this, pick);
    }

    // ---------- Extra API for other tasks ----------

    /// <summary>Number of footprint cells (BuildingShapeUnit children of the model).</summary>
    public int CellCount
    {
        get
        {
            if (cellCount < 0) RecountCells();
            return cellCount;
        }
    }

    /// <summary>Absolute stocking limit: ceil(Capacity * maxDensity).</summary>
    public int HardLimit => Mathf.Max(Capacity, Mathf.CeilToInt(Capacity * maxDensity));

    /// <summary>
    /// AliveCount / Capacity. 1 = full, above 1 = overcrowded ("density optimized").
    /// Definition: crowding counts LIVING pigs only (same as PenCrises). Corpses do not crowd,
    /// but they still occupy slots (see IsFull / PendingDisposal) until RemoveDead() is called.
    /// </summary>
    public float Density => Capacity > 0 ? AliveCount / (float)Capacity : 0f;

    /// <summary>Same as Density, named explicitly for readers who want to be sure corpses are excluded.</summary>
    public float AliveDensity => Density;

    /// <summary>Pigs.Count / Capacity including corpses (slot usage).</summary>
    public float OccupiedDensity => Capacity > 0 ? pigs.Count / (float)Capacity : 0f;

    /// <summary>True when more LIVING pigs than Capacity. Other systems should raise stress / fights from this.</summary>
    public bool IsOvercrowded => AliveCount > Capacity;

    /// <summary>True when no more pigs can be added at all. Corpses block slots until disposed of.</summary>
    public bool IsFull => pigs.Count >= HardLimit;

    /// <summary>Dead pigs still lying in the pen (block slots, not counted in Density).</summary>
    public int PendingDisposal => pigs.Count - AliveCount;

    public int FreeSlots => Mathf.Max(0, HardLimit - pigs.Count);

    public int AliveCount
    {
        get
        {
            int n = 0;
            for (int i = 0; i < pigs.Count; i++) if (pigs[i].Alive) n++;
            return n;
        }
    }

    public float MaxDensity => maxDensity;

    /// <summary>Creates a new pig with a unique id/name and puts it in this pen. Returns null if full.</summary>
    public LongPigData SpawnPig()
    {
        if (isPreview) return null;
        if (IsFull)
        {
            Refused?.Invoke(null);
            return null;
        }

        LongPigData pig = CreatePig(UnityEngine.Random.Range(spawnWeightRange.x, spawnWeightRange.y));
        return TryAddPig(pig) ? pig : null;
    }

    /// <summary>
    /// Creates a pig of the given weight (e.g. the starter units of a pre-placed pen) and puts it in this pen.
    /// Returns null if the pen is full or a preview.
    /// </summary>
    public LongPigData SpawnPig(float weight)
    {
        if (isPreview) return null;
        if (IsFull)
        {
            Refused?.Invoke(null);
            return null;
        }
        LongPigData pig = CreatePig(weight);
        return TryAddPig(pig) ? pig : null;
    }

    /// <summary>Weight range (kg) of newly delivered units (shared with the pen panel's purchases).</summary>
    public Vector2 SpawnWeightRange => spawnWeightRange;

    /// <summary>Removes all dead pigs from the pen and returns them (for disposal / cover-up systems).</summary>
    public List<LongPigData> RemoveDead()
    {
        List<LongPigData> dead = new List<LongPigData>();
        for (int i = pigs.Count - 1; i >= 0; i--)
            if (!pigs[i].Alive) dead.Add(pigs[i]);
        foreach (LongPigData pig in dead) RemovePig(pig);
        return dead;
    }

    /// <summary>Recount footprint cells (call if the model's children change at runtime).</summary>
    public void RecountCells()
    {
        int units = GetComponentsInChildren<BuildingShapeUnit>(true).Length;
        cellCount = units > 0 ? units : fallbackCells;
    }

    /// <summary>
    /// Short corporate status line for info panels, e.g. "Units: 9/8 - Density optimized (113%)".
    /// Deliberately no welfare wording: only stocking numbers, Corporate's view.
    /// </summary>
    public string GetStatusLine()
    {
        string label = GameState.Act <= 1 ? "Residents" : "Units";
        int alive = AliveCount;
        int dead = pigs.Count - alive;
        string state;
        if (pigs.Count == 0) state = "Awaiting intake";
        else if (IsFull) state = "Fully optimized";
        else if (IsOvercrowded) state = "Density optimized";
        else if (alive == 0) state = "Awaiting intake";
        else state = "Standard stocking";
        string line = $"{label}: {alive}/{Capacity} - {state} ({Mathf.RoundToInt(Density * 100f)}%)";
        // Corpses block slots: show it, so a refused intake can be traced to its cause.
        if (dead > 0) line += $", {dead} pending disposal";
        return line;
    }

    // ---------- Unity ----------

    private void Awake()
    {
        isPreview = GetComponentInParent<BuildingPreview>(true) != null;
        sim = GetComponent<PenSimulation>();
        feed = startFeed;
        RecountCells();
    }

    private void OnEnable()
    {
        if (isPreview) return;
        if (!all.Contains(this)) all.Add(this);
        PenAdded?.Invoke(this);
    }

    private void OnDisable()
    {
        if (isPreview) return;
        all.Remove(this);
        PenRemoved?.Invoke(this);
    }

    private void OnValidate()
    {
        cellCount = -1;
        if (spawnWeightRange.y < spawnWeightRange.x) spawnWeightRange.y = spawnWeightRange.x;
    }

    // ---------- Debug (isolation testing, editor / development builds only) ----------
    // All keys require Ctrl, which no other task uses (ActManager / Butcher use plain F-keys,
    // PenSimulation uses Shift). Ctrl+Shift is ignored so Shift bindings never double-fire.

    private void Update()
    {
        if (isPreview) return;
        TickAutoShip(Time.deltaTime);
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        DebugUpdate();
#endif
    }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
    private static BuildingSelection selection;

    /// <summary>The pen debug keys act on: the selected building's pen, else the first pen.</summary>
    private static Pen DebugTarget()
    {
        if (selection == null) selection = FindAnyObjectByType<BuildingSelection>();
        if (selection != null && selection.SelectedBuilding != null)
        {
            Pen selected = selection.SelectedBuilding.GetComponentInChildren<Pen>();
            if (selected != null && !selected.isPreview) return selected;
        }
        return all.Count > 0 ? all[0] : null;
    }

    private void DebugUpdate()
    {
        if (isPreview || !enableDebugKeys || all.Count == 0 || all[0] != this) return; // only one pen polls keys
        Keyboard kb = Keyboard.current;
        if (kb == null) return;
        if (!kb.ctrlKey.isPressed || kb.shiftKey.isPressed) return;

        Pen target = DebugTarget();
        if (target == null) return;

        if (kb.f5Key.wasPressedThisFrame)
        {
            LongPigData pig = target.SpawnPig();
            Debug.Log(pig != null
                ? $"[Pen] Intake: {LongPigNames.DisplayName(pig)} ({pig.Weight:0} kg). {target.GetStatusLine()}"
                : $"[Pen] Intake refused - pen fully optimized. {target.GetStatusLine()}", target);
        }
        if (kb.f6Key.wasPressedThisFrame && target.pigs.Count > 0)
        {
            LongPigData pig = target.pigs[target.pigs.Count - 1];
            target.RemovePig(pig);
            Debug.Log($"[Pen] Rehomed {LongPigNames.DisplayName(pig)}. {target.GetStatusLine()}", target);
        }
        if (kb.f7Key.wasPressedThisFrame)
        {
            target.Feed = (FeedType)(((int)target.Feed + 1) % 3);
            Debug.Log($"[Pen] Feed set to {target.Feed}.", target);
        }
        if (kb.f8Key.wasPressedThisFrame)
        {
            int added = 0;
            while (!target.IsFull && target.SpawnPig() != null) added++;
            Debug.Log($"[Pen] Bulk intake of {added}. {target.GetStatusLine()}", target);
        }
        if (kb.f9Key.wasPressedThisFrame)
        {
            // Read-only: previews the labels for all three acts. GameState.Act is owned by ActManager.
            for (int act = 1; act <= 3; act++)
                Debug.Log($"[Pen] Act {act} labels: " +
                          string.Join(", ", target.pigs.ConvertAll(p => LongPigNames.DisplayName(p, act))), target);
        }
        if (kb.f10Key.wasPressedThisFrame && target.pigs.Count > 0)
        {
            // Kill the last living pig (no GameEvents fired) to test "pending disposal" and RemoveDead().
            for (int i = target.pigs.Count - 1; i >= 0; i--)
                if (target.pigs[i].Alive) { target.pigs[i].Alive = false; target.Changed?.Invoke(); break; }
            Debug.Log($"[Pen] Shrinkage logged. {target.GetStatusLine()}", target);
        }
    }

    private void OnGUI()
    {
        if (isPreview || !showDebugLabel) return;
        Camera cam = Camera.main;
        if (cam == null) return;

        Vector3 screen = cam.WorldToScreenPoint(transform.position + Vector3.up * 1.5f);
        if (screen.z < 0f) return;

        Rect rect = new Rect(screen.x - 150f, Screen.height - screen.y - 12f, 300f, 24f);
        GUI.Label(rect, $"{GetStatusLine()} | {feed}");
    }
#endif

    private void OnDrawGizmosSelected()
    {
        Gizmos.color = IsOvercrowded ? new Color(0.8f, 0.3f, 0.3f) : new Color(0.5f, 0.6f, 0.7f);
        foreach (BuildingShapeUnit unit in GetComponentsInChildren<BuildingShapeUnit>(true))
            Gizmos.DrawWireCube(unit.transform.position, new Vector3(0.9f, 0.1f, 0.9f));
    }
}
