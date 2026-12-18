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
    // Balance values live in GameConfig: PigEconomy (pigsPerCell, maxDensity, fallbackCells), PigBalance (spawn weight,
    // auto-ship weight range, market weight) and Automation (penAutoShipInterval).
    // UI 1.0: every pen eats Feed (FeedType.Standard); GrowMax is a per-pig dose (PenSimulation.DoseGrowMax).

    private static PigEconomyConfig Economy => GameConfig.Instance.PigEconomy;
    private static PigBalanceConfig Balance => GameConfig.Instance.PigBalance;

    [Header("Debug (editor / development builds only, hold Ctrl)")]
    [SerializeField] private bool enableDebugKeys = false;
    [SerializeField] private bool showDebugLabel = false;

    // ---------- State ----------

    private readonly List<LongPigData> pigs = new List<LongPigData>();
    private int cellCount = -1;
    private FeedType feed = FeedType.Standard;
    private bool isPreview;
    private bool wasOverCapacity;   // for LPGameEvents.PenOverCapacity (raised on the <= Capacity -> > Capacity edge)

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
    public int Capacity => CellCount * Mathf.Max(1, Economy.pigsPerCell);

    /// <summary>
    /// Always <see cref="FeedType.Standard"/> ("Feed"). UI 1.0: the setter ignores every other value (GrowMax is a dose,
    /// see <see cref="PenSimulation.DoseGrowMax"/>; Filler is removed).
    /// </summary>
    public FeedType Feed
    {
        get => FeedType.Standard;
        set
        {
            if (value != FeedType.Standard || feed == FeedType.Standard) return;
            feed = FeedType.Standard;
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
        CheckOverCapacity();
        return true;
    }

    public void RemovePig(LongPigData pig)
    {
        if (pig == null || !pigs.Remove(pig)) return;
        PigRemoved?.Invoke(pig);
        Changed?.Invoke();
        CheckOverCapacity();
    }

    /// <summary>Raises <see cref="LPGameEvents.PenOverCapacity"/> when AliveCount goes from &lt;= Capacity to &gt; Capacity.</summary>
    private void CheckOverCapacity()
    {
        if (isPreview) return;
        bool over = AliveCount > Capacity;
        if (over == wasOverCapacity) return;
        wasOverCapacity = over;
        if (over) LPGameEvents.RaisePenOverCapacity(this);
    }

    // ---------- Automation (auto-ship onto an output belt) ----------

    /// <summary>Raised when Auto-ship turns on or off (UI 1.0: when an output belt appears / disappears).</summary>
    public event Action<bool> AutoShipChanged;
    /// <summary>A unit stepped onto the output belt.</summary>
    public event Action<LongPigData> UnitAutoShipped;

    /// <summary>Shown when the toggle is disabled (no output belt).</summary>
    public const string NoBeltReason = "Needs an output belt: lay a conveyor from the pen's fence, pointing away from the pen.";

    /// <summary>
    /// "Auto-ship at market weight". UI 1.0 (plan 2.2): on whenever an output belt exists, no toggle anywhere.
    /// The setter is a no-op (kept so old callers compile).
    /// </summary>
    public bool AutoShip
    {
        get => HasOutputBelt;
        set { }
    }

    private bool beltKnown;              // last polled HasOutputBelt
    private bool autoShipAnnounced;      // AutomationEvents.RaiseAutoShipEnabled raised once per pen (first belt)
    private float beltPollTimer;

    /// <summary>Polls the output belt (4 Hz) and raises AutoShipChanged / AutoShipEnabled on changes.</summary>
    private void PollOutputBelt(float dt)
    {
        beltPollTimer -= dt;
        if (beltPollTimer > 0f) return;
        beltPollTimer = 0.25f;
        bool has = HasOutputBelt;
        if (has == beltKnown) return;
        beltKnown = has;
        autoShipTimer = 0.2f;
        AutoShipChanged?.Invoke(has);
        Changed?.Invoke();
        if (has && !autoShipAnnounced)
        {
            autoShipAnnounced = true;
            AutomationEvents.RaiseAutoShipEnabled(this);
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

    public static float AutoShipWeightMin => Balance.autoShipWeightMinKg;
    public static float AutoShipWeightMax => Balance.autoShipWeightMaxKg;
    private float autoShipWeightOverride = -1f;

    /// <summary>
    /// Weight from which Auto-ship sends a unit, and this pen's market weight (ready ring, panel, classes). Defaults to
    /// PigBalance.marketKg; the inspector stepper sets a per-pen value (clamped to the PigBalance auto-ship range).
    /// Raises AutoShipChanged so views refresh.
    /// </summary>
    public float AutoShipWeightKg
    {
        get => autoShipWeightOverride > 0f ? autoShipWeightOverride : Balance.marketKg;
        set
        {
            float v = Mathf.Clamp(value, AutoShipWeightMin, AutoShipWeightMax);
            if (Mathf.Approximately(v, AutoShipWeightKg)) return;
            autoShipWeightOverride = v;
            AutoShipChanged?.Invoke(beltKnown);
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
    private float autoShipTimer;

    private void TickAutoShip(float dt)
    {
        PollOutputBelt(dt);
        if (!beltKnown || isPreview || pigs.Count == 0) return;
        autoShipTimer -= dt;
        if (autoShipTimer > 0f) return;
        autoShipTimer = Mathf.Max(0.1f, GameConfig.Instance.Automation.penAutoShipInterval);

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
    public int HardLimit => Mathf.Max(Capacity, Mathf.CeilToInt(Capacity * MaxDensity));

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

    public float MaxDensity => Mathf.Max(1f, Economy.maxDensity);

    /// <summary>Creates a new pig with a unique id/name and puts it in this pen. Returns null if full.</summary>
    public LongPigData SpawnPig()
    {
        if (isPreview) return null;
        if (IsFull)
        {
            Refused?.Invoke(null);
            return null;
        }

        Vector2 range = SpawnWeightRange;
        LongPigData pig = CreatePig(UnityEngine.Random.Range(range.x, range.y));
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
    public Vector2 SpawnWeightRange => Balance.spawnWeightRangeKg;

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
        cellCount = units > 0 ? units : Mathf.Max(1, Economy.fallbackCells);
    }

    /// <summary>
    /// Short corporate status line for info panels, e.g. "Units: 9/8 - Density optimized (113%)".
    /// Deliberately no welfare wording: only stocking numbers, Corporate's view.
    /// </summary>
    public string GetStatusLine()
    {
        string label = "Long pigs";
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
        feed = FeedType.Standard;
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
    }

    // ---------- Debug (isolation testing, editor / development builds only) ----------
    // All keys require Ctrl, which no other task uses (ActManager / Butcher use plain F-keys,
    // PenSimulation uses Shift). Ctrl+Shift is ignored so Shift bindings never double-fire.

    private void Update()
    {
        if (isPreview) return;
        TickAutoShip(Time.deltaTime);
        CheckOverCapacity(); // deaths / capacity changes do not pass through TryAddPig / RemovePig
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
        GUI.Label(rect, GetStatusLine());
    }
#endif

    private void OnDrawGizmosSelected()
    {
        Gizmos.color = IsOvercrowded ? new Color(0.8f, 0.3f, 0.3f) : new Color(0.5f, 0.6f, 0.7f);
        foreach (BuildingShapeUnit unit in GetComponentsInChildren<BuildingShapeUnit>(true))
            Gizmos.DrawWireCube(unit.transform.position, new Vector3(0.9f, 0.1f, 0.9f));
    }
}
