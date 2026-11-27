using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

/// <summary>
/// T10 - Processing Plant.
/// Lives on the MODEL prefab of the processing plant building.
/// Pulls Meat from Services.Resources batch by batch and turns it into the
/// selected product (Mince, Fillet or Sausage) on a timer. Finished batches go into
/// a small cold store on the building; the player collects them by clicking the building.
/// When the cold store is full the line stops until the player collects.
///
/// PRODUCTION CHOICE (<see cref="Choice"/>): Mince | Fillet | Sausage | Auto. Auto ("follow open orders") re-tools
/// between batches to the processed product with the largest unmet accepted-order demand (in Meat used, after stock,
/// cold stores, belts and docks are counted); with no such demand it keeps its last product.
/// Automation: Meat crates from INPUT belts fill a small input hopper that is used before farm stock; with an OUTPUT
/// belt finished batches leave as crates instead of waiting for a click (a blocked belt falls back to cold storage).
///
/// Input:
///   Collect: inspector button or C (Collect all); world clicks only select.
///   Right click on the plant     -> next product choice (Mince, Fillet, Sausage, Auto).
///   E / Q while selected         -> next / previous product choice.
/// Debug (editor / development builds only, toggle with enableDebugKeys):
///   F3 -> add Meat to Services.Resources (installs a stub IResources if none exists).
///   F4 -> instantly finish the running batch on every plant.
/// (F5-F12 and the digit keys are used by other systems.)
/// </summary>
public class ProcessingPlant : MonoBehaviour, IBeltConsumer
{
    [Serializable]
    public class Recipe
    {
        public ResourceType Output = ResourceType.Mince;
        [Min(1)] public int MeatPerBatch = 1;
        [Min(1)] public int OutputPerBatch = 1;
        [Min(0.1f)] public float SecondsPerBatch = 6f;

        [Tooltip("Label per act (index 0 = Act 1, 1 = Act 2, 2 = Act 3). Marbles' wording.")]
        public string[] ActLabels = new string[3];
    }

    public enum PlantState { AwaitingInput, Processing, StorageFull, Off, Reserved }

    // ------------------------------------------------------------------ registry

    private static readonly List<ProcessingPlant> all = new List<ProcessingPlant>();

    /// <summary>All live (non-preview) plants.</summary>
    public static IReadOnlyList<ProcessingPlant> All => all;

    /// <summary>True when at least one plant exists (processed products can be ordered).</summary>
    public static bool AnyExists => all.Count > 0;

    /// <summary>True when some plant is currently tooled for this product.</summary>
    public static bool AnyProduces(ResourceType product)
    {
        foreach (var p in all) if (p != null && p.product == product) return true;
        return false;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => all.Clear();

    // ------------------------------------------------------------------ tunables

    [Header("Production")]
    [SerializeField] private ResourceType product = ResourceType.Mince;

    [SerializeField] private Recipe[] recipes =
    {
        new Recipe { Output = ResourceType.Mince,   MeatPerBatch = 1, OutputPerBatch = 2, SecondsPerBatch = 5f,
                     ActLabels = new[] { "Sunny Mince", "Mince  (SKU M-01)", "MINCE" } },
        new Recipe { Output = ResourceType.Fillet,  MeatPerBatch = 3, OutputPerBatch = 1, SecondsPerBatch = 9f,  // SIMP2: 12 -> 10 s (Q3 x4.6, see ActManager); SIMPB2: 10 -> 9 s with plant growth 2.2 (GameBootstrap): the worst Q3 pair now fits two plants (99 s)
                     ActLabels = new[] { "Farmhouse Fillet", "Fillet  (SKU F-02)", "FILLET" } },
        new Recipe { Output = ResourceType.Sausage, MeatPerBatch = 2, OutputPerBatch = 3, SecondsPerBatch = 9f,
                     ActLabels = new[] { "Grandpa's Sausages", "Sausage  (SKU S-03)", "SAUSAGE" } },
    };

    [Tooltip("How many finished batches the cold store holds before the line stops.")]
    [SerializeField, Min(1)] private int maxStoredBatches = 6;

    [Tooltip("Speed bonus per building level above 1 (0.25 = +25% per level).")]
    [SerializeField, Min(0f)] private float speedBonusPerLevel = 0.25f;

    [Tooltip("Production choice at placement. Auto = follow open orders.")]
    [SerializeField] private PlantProduct choice = PlantProduct.Auto;

    [Tooltip("Meat the input hopper holds (crates from input belts). A full hopper backs the belt up.")]
    [SerializeField, Min(1)] private int inputCapacity = 15;

    [Tooltip("Seconds between two Auto re-evaluations.")]
    [SerializeField, Min(0.2f)] private float autoInterval = 1.5f;

    [Tooltip("BAL2: Auto also plans for offers still on the table. Off: Auto follows signed (accepted) orders only, so " +
             "holding an offer costs line time (its delivery clock already runs from arrival).")]
    [SerializeField] private bool autoPlansForOffers = false;

    [Tooltip("BAL2: extra seconds for a batch that takes any Fresh Cuts from farm stock instead of the belt hopper " +
             "(hand loading). A belt-fed line runs at recipe speed.")]
    [SerializeField, Min(0f)] private float handLoadSeconds = 3f;

    [Tooltip("When switching product mid-batch, the raw product of that batch is returned.")]
    [SerializeField] private bool refundOnSwitch = true;

    [Header("Indicator (all optional)")]
    [Tooltip("Optional existing label. If empty, a world-space TextMeshPro label is created at runtime.")]
    [SerializeField] private TMP_Text label;
    [Tooltip("Optional object (e.g. a sprite bubble) shown while output is ready. It bobs up and down.")]
    [SerializeField] private GameObject readyIndicator;
    [Tooltip("Optional transform that gets a short squash on collect (use a visual child, not the model root).")]
    [SerializeField] private Transform punchTarget;
    [SerializeField] private Vector3 labelOffset = new Vector3(0f, 1.2f, 0f);
    [SerializeField, Min(0.1f)] private float labelFontSize = 3f;
    [SerializeField] private Color colorNormal = new Color(0.86f, 0.90f, 0.95f);
    [SerializeField] private Color colorReady = new Color(1.00f, 0.86f, 0.45f);
    [SerializeField] private Color colorWarning = new Color(0.95f, 0.55f, 0.45f);
    [SerializeField] private Color colorMuted = new Color(0.60f, 0.66f, 0.74f);

    [Header("Audio (optional)")]
    [SerializeField] private AudioClip collectClip;
    [SerializeField] private AudioClip batchDoneClip;
    [SerializeField] private AudioClip switchClip;
    [SerializeField, Range(0f, 1f)] private float volume = 0.7f;

    [Header("Tone")]
    [Tooltip("Act 3: status lines occasionally flicker to the plain truth for a split second.")]
    [SerializeField] private bool act3Glitch = true;
    [SerializeField, Min(0f)] private float glitchChancePerSecond = 0.08f;

    [Header("Line control")]
    [Tooltip("Key that switches the selected plant's line on / off.")]
    [SerializeField] private Key toggleLineKey = Key.X;

    [Header("Debug")]
    [SerializeField] private bool enableDebugKeys = false;
    [SerializeField, Min(1)] private int debugMeatAmount = 10;

    // ------------------------------------------------------------------ public API

    public event Action<ResourceType, int> Collected;
    public event Action<ResourceType> ProductChanged;
    /// <summary>Any change the plant UI shows: choice, product, line switch, hopper, batch start / end, collect.</summary>
    public event Action Changed;

    /// <summary>
    /// What the line makes right now (Mince, Fillet or Sausage). Setting it is a manual choice: it turns Auto off.
    /// In Auto mode this is the product Auto picked last.
    /// </summary>
    public ResourceType Product
    {
        get => product;
        set
        {
            if (!IsProduct(value)) return;
            Choice = ChoiceFor(value);
        }
    }

    /// <summary>Production choice: a fixed product, or Auto ("follow open orders").</summary>
    public PlantProduct Choice
    {
        get => choice;
        set
        {
            if (choice == value) return;
            choice = value;
            if (choice == PlantProduct.Auto)
            {
                autoTimer = 0f;
                EvaluateAuto(true);
                SpawnPopup("Line set: follow open orders", 0f, colorNormal);
            }
            else SetProduct(ProductFor(choice));
            PlayClip(switchClip);
            AutomationEvents.RaiseProductionChoiceChanged(this, choice);
            RaiseChanged();
            RefreshIndicator();
        }
    }

    /// <summary>True while the choice is Auto ("follow open orders").</summary>
    public bool FollowOrders
    {
        get => choice == PlantProduct.Auto;
        set => Choice = value ? PlantProduct.Auto : ChoiceFor(product);
    }

    /// <summary>Line switch (same as <see cref="LineOn"/>).</summary>
    public bool IsRunning
    {
        get => lineOn;
        set => LineOn = value;
    }

    /// <summary>Meat waiting in the input hopper (from belts).</summary>
    public int InputMeat => inputMeat;
    public int InputCapacity => inputCapacity;
    /// <summary>Batches the hopper and the usable farm stock could start right now, for the current product.</summary>
    public int QueueLength
    {
        get
        {
            Recipe r = GetRecipe(product);
            if (r == null) return 0;
            int stock = Services.Resources != null ? Mathf.Max(0, Services.Resources.Get(ResourceType.Meat) - ReservedMeat) : 0;
            return (inputMeat + stock) / Mathf.Max(1, r.MeatPerBatch);
        }
    }
    /// <summary>Seconds left on the running batch (0 when idle).</summary>
    public float SecondsLeft => batchRunning ? Mathf.Max(0f, CurrentDuration - batchTimer) : 0f;
    public bool IsBatchRunning => batchRunning;
    public int MaxStoredBatches => maxStoredBatches;
    /// <summary>Finished units of a product waiting in cold storage.</summary>
    public int StoredOf(ResourceType type) => stored.TryGetValue(type, out int n) ? n : 0;
    public bool HasOutputBelt => building != null && ConveyorNetwork.HasOutput(building);
    public bool HasInputBelt => building != null && ConveyorNetwork.HasInput(building);

    /// <summary>The three fixed choices plus Auto, in cycle order.</summary>
    public static readonly PlantProduct[] Choices = { PlantProduct.Mince, PlantProduct.Fillet, PlantProduct.Sausage, PlantProduct.Auto };

    /// <summary>Recipe numbers for the UI (null for unknown products).</summary>
    public Recipe GetRecipeFor(ResourceType output) => GetRecipe(output);

    /// <summary>Player-facing name of a choice in the current act ("Sunny Mince", "Follow open orders").</summary>
    public string ChoiceLabel(PlantProduct c) =>
        c == PlantProduct.Auto ? (GameState.Act <= 1 ? "Follow open orders" : "AUTO (orders)") : DisplayName(ProductFor(c));

    public static ResourceType ProductFor(PlantProduct c) =>
        c == PlantProduct.Fillet ? ResourceType.Fillet : c == PlantProduct.Sausage ? ResourceType.Sausage : ResourceType.Mince;

    public static PlantProduct ChoiceFor(ResourceType t) =>
        t == ResourceType.Fillet ? PlantProduct.Fillet : t == ResourceType.Sausage ? PlantProduct.Sausage : PlantProduct.Mince;
    public PlantState State { get; private set; } = PlantState.AwaitingInput;
    public float Progress01 => batchRunning ? Mathf.Clamp01(batchTimer / CurrentDuration) : 0f;
    public int StoredBatches => storedBatches;
    public bool HasOutput => storedBatches > 0;
    public bool IsFull => storedBatches >= maxStoredBatches;

    /// <summary>Line switch. Off = the plant takes no Meat at all (keep raw cuts for Meat orders).</summary>
    public bool LineOn
    {
        get => lineOn;
        set
        {
            if (lineOn == value) return;
            lineOn = value;
            SpawnPopup(lineOn ? "Line running" : "Line paused", 0f, colorNormal);
            PlayClip(switchClip);
            RaiseChanged();
            RefreshIndicator();
        }
    }

    public void ToggleLine() => LineOn = !LineOn;

    private bool lineOn = true;
    private bool registered;
    private int inputMeat;
    private float autoTimer;
    private float lastBeltPush = -10f;

    // ------------------------------------------------------------------ runtime

    private readonly Dictionary<ResourceType, int> stored = new Dictionary<ResourceType, int>();
    private int storedBatches;
    private bool batchRunning;
    private Recipe batchRecipe;          // recipe of the running batch (meat already paid)
    private float batchTimer;
    private bool batchHandLoaded;        // BAL2: the running batch took Fresh Cuts from farm stock (+handLoadSeconds)

    private Building building;
    private BuildingSelection selection;
    private BuildingSystem buildingSystem;
    private Camera cam;
    private Transform labelTransform;
    private Vector3 readyIndicatorBase;
    private Vector3 anchor;
    private bool anchorCached;
    private float punchTime = -10f;
    private Vector3 punchBaseScale = Vector3.one;
    private AudioSource audioSource;

    private float glitchUntil;
    private string glitchText;
    private bool warnedNoResources;

    private static int lastDebugMeatFrame = -1;
    private static readonly ResourceType[] productOrder = { ResourceType.Mince, ResourceType.Fillet, ResourceType.Sausage };

    // ================================================================== lifecycle

    private void Awake()
    {
        if (!IsProduct(product)) product = ResourceType.Mince;
        if (punchTarget != null) punchBaseScale = punchTarget.localScale;
        if (readyIndicator != null)
        {
            readyIndicatorBase = readyIndicator.transform.localPosition;
            readyIndicator.SetActive(false);
        }
    }

    private void Start()
    {
        building = GetComponentInParent<Building>();

        // The placement ghost (BuildingPreview) instantiates the same model prefab: stay inert there.
        if (building == null && GetComponentInParent<BuildingPreview>() != null)
        {
            if (readyIndicator != null) readyIndicator.SetActive(false);
            enabled = false;
            return;
        }

        if (!registered) { all.Add(this); registered = true; }
        if (choice == PlantProduct.Auto) EvaluateAuto(true);
        else product = ProductFor(choice);
        selection = FindFirstObjectByType<BuildingSelection>();
        buildingSystem = FindFirstObjectByType<BuildingSystem>();
        cam = Camera.main;
        anchor = ComputeAnchor(); // buildings never move or rotate, cache before the label adds a renderer
        EnsureLabel();
        RefreshIndicator();
    }

    private void OnEnable() => GameEvents.ActChanged += OnActChanged;
    private void OnDisable() => GameEvents.ActChanged -= OnActChanged;

    private void OnDestroy()
    {
        if (registered) { all.Remove(this); registered = false; }
        // Building demolished mid-batch: give the raw product back so nothing silently vanishes.
        if (batchRunning && batchRecipe != null && Services.Resources != null)
            Services.Resources.Add(ResourceType.Meat, batchRecipe.MeatPerBatch);
        batchRunning = false;
        if (inputMeat > 0 && Services.Resources != null && gameObject.scene.isLoaded)
            Services.Resources.Add(ResourceType.Meat, inputMeat);
        inputMeat = 0;
    }

    private void OnValidate()
    {
        if (!IsProduct(product)) product = ResourceType.Mince;
    }

    private void Update()
    {
        HandleInput();
        if (choice == PlantProduct.Auto)
        {
            autoTimer -= Time.deltaTime;
            if (autoTimer <= 0f) { autoTimer = autoInterval; EvaluateAuto(false); }
        }
        Tick(Time.deltaTime);
        FlushToBelt();
        RefreshIndicator();
    }

    private void RaiseChanged()
    {
        try { Changed?.Invoke(); }
        catch (Exception e) { Debug.LogException(e, this); }
    }

    // ================================================================== automation

    /// <summary>Input belt: Meat crates fill the hopper (refused while it is full; other goods are refused).</summary>
    public bool TryAcceptFromBelt(BeltItem item, ConveyorBelt from)
    {
        if (!registered || item == null || item.IsUnit || item.Resource != ResourceType.Meat) return false;
        // Pass-through: on Auto, while accepted Fresh Cuts orders are short, the crate goes to farm stock instead of the
        // hopper - a fully belted chain must not starve Meat orders. BAL2: no longer waits until the hopper holds a batch
        // (two hungry Auto lines kept their hoppers below one batch and the Meat order starved, sim_v5.py / review).
        if (choice == PlantProduct.Auto && Services.Resources != null && OrderManager.Instance != null)
        {
            Recipe r = GetRecipe(product);
            int batch = r != null ? Mathf.Max(1, r.MeatPerBatch) : 1;
            int owed = OrderManager.Instance.OpenDemand(ResourceType.Meat, false) - Services.Resources.Get(ResourceType.Meat); // FE2: accepted only (matches ReservedMeat)
            if (owed > 0)
            {
                Services.Resources.Add(ResourceType.Meat, item.Amount);
                SpawnPopup($"+{item.Amount} Fresh Cuts to stock (open order)", 0f, colorNormal);
                RaiseChanged();
                return true;
            }
            // No processed demand and the hopper already holds a batch: keep the raw Fresh Cuts as stock (the belt
            // keeps moving; nothing is processed into surplus).
            if (!AutoHasDemand && BufferFull && inputMeat >= batch)
            {
                Services.Resources.Add(ResourceType.Meat, item.Amount);
                SpawnPopup($"+{item.Amount} Fresh Cuts to stock (no order for processed goods)", 0f, colorNormal);
                RaiseChanged();
                return true;
            }
        }
        if (inputMeat > 0 && inputMeat + item.Amount > inputCapacity) return false;
        inputMeat += item.Amount;
        RaiseChanged();
        return true;
    }

    /// <summary>Output belt: finished batches leave as crates (one crate per batch).</summary>
    private void FlushToBelt()
    {
        if (storedBatches <= 0 || building == null) return;
        foreach (ResourceType type in productOrder)
        {
            int n = StoredOf(type);
            if (n <= 0) continue;
            Recipe r = GetRecipe(type);
            int amount = Mathf.Min(n, r != null ? Mathf.Max(1, r.OutputPerBatch) : n);
            if (!ConveyorNetwork.TryPushOutput(building, BeltItem.ForCrate(type, amount))) return;
            stored[type] = n - amount;
            storedBatches = Mathf.Max(0, storedBatches - 1);
            if (StoredOf(type) <= 0) stored.Remove(type);
            if (stored.Count == 0) storedBatches = 0;
            lastBeltPush = Time.time;
            RaiseChanged();
            return; // one crate per frame; the belt spacing limits the rate anyway
        }
    }

    /// <summary>
    /// "Follow open orders": the accepted order that runs out first and still lacks goods wins (balance ECO,
    /// sim_v4.py: picking the largest demand let a big Sausage order starve a Mince order due in 20 s - Act 3 misses
    /// with the Meat already in the hopper). Without such an order: the processed product with the largest unmet
    /// demand, measured in Meat (units owed minus stock, cold stores, running batches, belts and docks); offered orders
    /// break a tie of zero only while <see cref="autoPlansForOffers"/> is on (BAL2: off). Re-tools only between batches.
    /// Returns the product it picked.
    /// </summary>
    public ResourceType EvaluateAuto(bool force)
    {
        ResourceType best = product;
        float bestNeed = 0f;
        OrderManager om = OrderManager.Instance;
        if (om != null)
        {
            // FE2: split work across plants - an order whose product another line is already making goes to the back,
            // so a second plant takes the next order (a small Mince order no longer starves behind a big Fillet one).
            // With no other order short, both lines still work on the same one.
            Order urgent = null, urgentBusy = null;
            foreach (Order o in om.Orders)
            {
                if (o == null || o.State != OrderState.Accepted || !IsProduct(o.Product)) continue;
                if (UnmetMeatDemand(o.Product, false) <= 0f) continue;
                if (OtherLineMakes(o.Product))
                {
                    if (urgentBusy == null || o.TimeLeft < urgentBusy.TimeLeft) urgentBusy = o;
                }
                else if (urgent == null || o.TimeLeft < urgent.TimeLeft) urgent = o;
            }
            if (urgent == null) urgent = urgentBusy;
            if (urgent != null)
            {
                best = urgent.Product;
                AutoTarget = best;
                AutoHasDemand = true;
                if (best != product && (force || !batchRunning)) SwitchProduct(best, false);
                return best;
            }
        }
        for (int pass = 0; pass < (autoPlansForOffers ? 2 : 1) && bestNeed <= 0f; pass++)
        {
            foreach (ResourceType t in productOrder)
            {
                float need = UnmetMeatDemand(t, pass == 1);
                if (need > bestNeed + 0.01f) { bestNeed = need; best = t; }
            }
        }
        AutoTarget = best;
        AutoHasDemand = bestNeed > 0f;
        if (best != product && (force || !batchRunning)) SwitchProduct(best, false);
        return best;
    }

    /// <summary>True if another plant is running a batch of this product right now.</summary>
    private bool OtherLineMakes(ResourceType t)
    {
        foreach (ProcessingPlant p in all)
            if (p != null && p != this && p.batchRunning && p.batchRecipe != null && p.batchRecipe.Output == t) return true;
        return false;
    }

    /// <summary>
    /// False while Auto finds no unmet demand for any processed product (accepted orders; offers too only with
    /// <see cref="autoPlansForOffers"/>). The line then idles and
    /// raw Fresh Cuts stay in stock, usable by any later order, instead of turning into surplus sold at half price.
    /// </summary>
    public bool AutoHasDemand { get; private set; } = true;

    /// <summary>True while an Auto line waits because no order wants a processed product.</summary>
    public bool AutoIdleNoDemand => choice == PlantProduct.Auto && !AutoHasDemand && !batchRunning && BufferFull;

    /// <summary>Units of the current product Auto keeps ready without an order (about one small order's worth).</summary>
    public const int AutoBufferUnits = 6;

    private bool BufferFull
    {
        get
        {
            int have = Services.Resources != null ? Services.Resources.Get(product) : 0;
            have += ShippingDock.TotalHeld(product);
            foreach (ProcessingPlant p in all) if (p != null) have += p.StoredOf(product);
            return have >= AutoBufferUnits;
        }
    }

    /// <summary>The product Auto wants right now (equals <see cref="Product"/> unless a batch is still finishing).</summary>
    public ResourceType AutoTarget { get; private set; } = ResourceType.Mince;

    private float UnmetMeatDemand(ResourceType t, bool includeOffered)
    {
        OrderManager om = OrderManager.Instance;
        if (om == null) return 0f;
        int owed = om.OpenDemand(t, includeOffered);
        if (owed <= 0) return 0f;
        int supply = Services.Resources != null ? Services.Resources.Get(t) : 0;
        supply += ConveyorNetwork.CountOnBelts(t) + ShippingDock.TotalHeld(t);
        foreach (ProcessingPlant p in all)
        {
            if (p == null) continue;
            supply += p.StoredOf(t);
            if (p.batchRunning && p.batchRecipe != null && p.batchRecipe.Output == t && p != this) supply += p.batchRecipe.OutputPerBatch;
        }
        int missing = owed - supply;
        if (missing <= 0) return 0f;
        Recipe r = GetRecipe(t);
        float meatPerUnit = r != null ? r.MeatPerBatch / (float)Mathf.Max(1, r.OutputPerBatch) : 1f;
        return missing * meatPerUnit;
    }

    // ================================================================== production

    private float SpeedMultiplier
    {
        get
        {
            int level = building != null ? building.Level : 1;
            return 1f + speedBonusPerLevel * Mathf.Max(0, level - 1);
        }
    }

    private float CurrentDuration
    {
        get
        {
            Recipe r = batchRecipe ?? GetRecipe(product);
            float extra = batchRunning && batchHandLoaded ? handLoadSeconds : 0f;   // BAL2: hand-loaded from farm stock
            return r != null ? r.SecondsPerBatch / SpeedMultiplier + extra : 1f;
        }
    }

    private void Tick(float dt)
    {
        if (!batchRunning)
        {
            // Balance ECO: re-tool between batches. Without this a stocked hopper started the next batch of the old
            // product in the same frame the last one ended, so an Auto line never switched while Meat kept coming.
            if (choice == PlantProduct.Auto) EvaluateAuto(false);
            if (IsFull) { State = PlantState.StorageFull; return; }
            if (!lineOn) { State = PlantState.Off; return; }
            if (AutoIdleNoDemand) { State = PlantState.AwaitingInput; return; }
            if (!TryStartBatch(out bool reserved)) { State = reserved ? PlantState.Reserved : PlantState.AwaitingInput; return; }
        }

        State = PlantState.Processing;
        batchTimer += dt;
        if (batchTimer >= CurrentDuration)
            CompleteBatch();
    }

    /// <summary>BAL2: seconds a batch takes longer when it is loaded by hand from farm stock (no belt hopper).</summary>
    public float HandLoadSeconds => handLoadSeconds;
    /// <summary>BAL2: true while the running batch was hand-loaded from farm stock.</summary>
    public bool BatchHandLoaded => batchRunning && batchHandLoaded;
    /// <summary>BAL2: whether Auto also plans for offers still on the table.</summary>
    public bool PlansForOffers => autoPlansForOffers;

    /// <summary>Meat promised to accepted Meat orders. The plant never takes it.</summary>
    private static int ReservedMeat => OrderManager.Instance != null ? OrderManager.Instance.ReservedMeat : 0;

    private bool TryStartBatch(out bool reserved)
    {
        reserved = false;
        Recipe recipe = GetRecipe(product);
        IResources res = Services.Resources;
        if (recipe == null) return false;

        if (res == null)
        {
            if (!warnedNoResources)
            {
                warnedNoResources = true;
                Debug.LogWarning("[ProcessingPlant] Services.Resources is null - line idles. Press F3 to install a stub with meat.", this);
            }
            return false;
        }

        // Belt hopper first (that Meat was sent here on purpose), the rest from farm stock.
        int fromHopper = Mathf.Min(inputMeat, recipe.MeatPerBatch);
        int fromStock = recipe.MeatPerBatch - fromHopper;
        if (fromStock > 0)
        {
            int have = res.Get(ResourceType.Meat);
            if (have < fromStock) return false;
            if (have - ReservedMeat < fromStock) { reserved = fromHopper == 0; return false; }

            // Silent: a waiting line must not shake the Meat entry of the resource bar every frame.
            bool spent = res is ResourceManager rm
                ? rm.TrySpendSilent(ResourceType.Meat, fromStock)
                : res.TrySpend(ResourceType.Meat, fromStock);
            if (!spent) return false;
        }
        inputMeat -= fromHopper;

        batchRecipe = recipe;
        batchRunning = true;
        batchHandLoaded = fromStock > 0 && handLoadSeconds > 0f;
        batchTimer = 0f;
        RaiseChanged();
        return true;
    }

    private void CompleteBatch()
    {
        Recipe r = batchRecipe;
        batchRunning = false;
        batchRecipe = null;
        batchTimer = 0f;
        if (r == null) return;

        stored.TryGetValue(r.Output, out int current);
        stored[r.Output] = current + r.OutputPerBatch;
        storedBatches++;

        PlayClip(batchDoneClip);
        State = IsFull ? PlantState.StorageFull : PlantState.AwaitingInput;
        RaiseChanged();
    }

    /// <summary>Moves everything in cold storage into Services.Resources. Returns units collected.</summary>
    public int Collect()
    {
        if (storedBatches == 0) return 0;

        IResources res = Services.Resources;
        if (res == null)
        {
            Debug.LogWarning("[ProcessingPlant] Cannot collect: Services.Resources is null. Output stays in storage.", this);
            return 0;
        }

        int total = 0;
        float popupY = 0f;
        foreach (ResourceType type in productOrder)
        {
            if (!stored.TryGetValue(type, out int amount) || amount <= 0) continue;
            res.Add(type, amount);
            total += amount;
            SpawnPopup($"+{amount} {ShortName(type)}", popupY);
            popupY += 0.45f;
            Collected?.Invoke(type, amount);
        }

        stored.Clear();
        storedBatches = 0;
        punchTime = Time.time;
        PlayClip(collectClip);
        RaiseChanged();
        RefreshIndicator();
        return total;
    }

    /// <summary>
    /// Switch the line to another product (a manual choice: Auto is turned off). Only Mince, Fillet and Sausage are valid.
    /// </summary>
    public void SetProduct(ResourceType newProduct)
    {
        if (!IsProduct(newProduct)) return;
        if (choice != ChoiceFor(newProduct))
        {
            choice = ChoiceFor(newProduct);
            AutomationEvents.RaiseProductionChoiceChanged(this, choice);
        }
        SwitchProduct(newProduct, true);
        RaiseChanged();
    }

    private void SwitchProduct(ResourceType newProduct, bool announce)
    {
        if (!IsProduct(newProduct) || newProduct == product) return;

        if (batchRunning && batchRecipe != null)
        {
            if (refundOnSwitch && Services.Resources != null)
                Services.Resources.Add(ResourceType.Meat, batchRecipe.MeatPerBatch);
            batchRunning = false;
            batchRecipe = null;
            batchTimer = 0f;
        }

        product = newProduct;
        if (announce) PlayClip(switchClip);
        SpawnPopup(choice == PlantProduct.Auto ? $"Auto: {DisplayName(product)}" : $"Line set: {DisplayName(product)}", 0f, colorNormal);
        ProductChanged?.Invoke(product);
        RaiseChanged();
        RefreshIndicator();
    }

    /// <summary>Steps through the production choices (Mince, Fillet, Sausage, Auto).</summary>
    public void CycleProduct(int direction = 1)
    {
        int n = Choices.Length;
        int i = Array.IndexOf(Choices, choice);
        Choice = Choices[((i + direction) % n + n) % n];
    }

    // ================================================================== input

    private bool IsSelected => selection != null && building != null && selection.SelectedBuilding == building;
    private bool IsPlacing => buildingSystem != null && buildingSystem.isPlacing;

    private void HandleInput()
    {
        Keyboard kb = Keyboard.current;

        if (InputGate.HotkeysBlocked) return;   // crisis memo / end screen / pause menu own the input
        // World clicks only select (audit A1-1/A1-2). Collect and the production choice live in the inspector;
        // right-click is "back" and must never retool the line.

        // Digits are used by BuildingSystem / FeedStore, so the line is switched with Q / E.
        if (kb != null && IsSelected && !IsPlacing)
        {
            if (kb[GameKeys.NextProduct].wasPressedThisFrame) CycleProduct(1);
            else if (kb[GameKeys.PrevProduct].wasPressedThisFrame) CycleProduct(-1);
            if (kb[GameKeys.LineToggle].wasPressedThisFrame) ToggleLine();
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        if (enableDebugKeys && kb != null && (kb.leftCtrlKey.isPressed || kb.rightCtrlKey.isPressed)
            && (kb.leftAltKey.isPressed || kb.rightAltKey.isPressed)) // Ctrl+Alt: plain F3 is a speed key
        {
            if (kb.f3Key.wasPressedThisFrame && lastDebugMeatFrame != Time.frameCount)
            {
                lastDebugMeatFrame = Time.frameCount; // only one plant handles it per frame
                if (Services.Resources == null)
                {
                    Services.Resources = new StubResources();
                    Debug.Log("[ProcessingPlant] Installed stub IResources for isolated testing.");
                }
                Services.Resources.Add(ResourceType.Meat, debugMeatAmount);
                Debug.Log($"[ProcessingPlant] DEBUG +{debugMeatAmount} Meat (now {Services.Resources.Get(ResourceType.Meat)}).");
            }
            if (kb.f4Key.wasPressedThisFrame && batchRunning)
                batchTimer = CurrentDuration;
        }
#endif
    }

    private static bool PointerOverUI() =>
        EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();

    private bool ClickedThisPlant(Mouse mouse)
    {
        if (cam == null) cam = Camera.main;
        if (cam == null) return false;

        Ray ray = cam.ScreenPointToRay(mouse.position.ReadValue());
        if (!Physics.Raycast(ray, out RaycastHit hit, Mathf.Infinity, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            return false;

        Transform root = building != null ? building.transform : transform;
        return hit.collider.transform.IsChildOf(root);
    }

    // ================================================================== indicator

    private void EnsureLabel()
    {
        if (label == null)
        {
            var go = new GameObject("ProcessingPlantLabel");
            go.transform.SetParent(transform, false);
            var tmp = go.AddComponent<TextMeshPro>();
            tmp.alignment = TextAlignmentOptions.Bottom;
            tmp.textWrappingMode = TextWrappingModes.NoWrap;
            tmp.fontSize = labelFontSize;
            tmp.rectTransform.sizeDelta = new Vector2(8f, 3f);
            tmp.rectTransform.pivot = new Vector2(0.5f, 0f);
            label = tmp;
        }
        labelTransform = label.transform;
        labelTransform.position = AnchorPosition() + labelOffset;
    }

    private Vector3 AnchorPosition() => anchorCached ? anchor : ComputeAnchor();

    private Vector3 ComputeAnchor()
    {
        anchorCached = true;
        if (building != null) return building.GetUIAnchorPosition();

        Renderer[] renderers = GetComponentsInChildren<Renderer>();
        Bounds b = default;
        bool any = false;
        foreach (Renderer r in renderers)
        {
            if (r is TMP_Text || r.GetComponent<TMP_Text>() != null) continue;
            if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
        }
        return any ? new Vector3(b.center.x, b.max.y, b.center.z) : transform.position;
    }

    private void LateUpdate()
    {
        if (cam == null) cam = Camera.main;
        if (labelTransform != null && cam != null)
            labelTransform.rotation = cam.transform.rotation; // billboard, buildings never rotate

        if (readyIndicator != null && readyIndicator.activeSelf)
            readyIndicator.transform.localPosition = readyIndicatorBase + Vector3.up * (Mathf.Sin(Time.time * 4f) * 0.08f);

        if (punchTarget != null)
        {
            float t = (Time.time - punchTime) / 0.25f;
            float s = t < 1f ? 1f + Mathf.Sin(t * Mathf.PI) * 0.12f : 1f;
            punchTarget.localScale = new Vector3(punchBaseScale.x * s, punchBaseScale.y / s, punchBaseScale.z * s);
        }
    }

    private void RefreshIndicator()
    {
        if (readyIndicator != null && readyIndicator.activeSelf != HasOutput)
            readyIndicator.SetActive(HasOutput);

        if (label == null) return;
        // The world status badge replaces the text label (ui-spec 10); the inspector shows the details.
        if (label.gameObject.activeSelf) label.gameObject.SetActive(false);
        return;
#pragma warning disable CS0162
        int act = Mathf.Clamp(GameState.Act, 1, 3);
        float pulse = 0.5f + 0.5f * Mathf.Sin(Time.time * 5f);
        var sb = new System.Text.StringBuilder(160);

        // Line 1: product (always).
        sb.Append("<b>").Append(DisplayName(product)).Append("</b>");
        if (choice == PlantProduct.Auto) sb.Append("<size=70%><color=#").Append(ColorUtility.ToHtmlStringRGB(colorMuted)).Append(">  AUTO</color></size>");
        if (inputMeat > 0) sb.Append("<size=70%><color=#").Append(ColorUtility.ToHtmlStringRGB(colorMuted)).Append(">  hopper ").Append(inputMeat).Append('/').Append(inputCapacity).Append("</color></size>");

        // Line 2: status.
        sb.Append('\n');
        string status;
        Color statusColor;
        switch (State)
        {
            case PlantState.Processing:
                status = $"{Bar(Progress01, 10)}  {Mathf.CeilToInt(Mathf.Max(0f, CurrentDuration - batchTimer))}s";
                statusColor = colorNormal;
                break;
            case PlantState.Off:
                status = act == 1 ? "Line paused - [X] to restart" : act == 2 ? "LINE IDLE (paused)" : "IDLE. CORPORATE IS WATCHING.";
                statusColor = colorMuted;
                break;
            case PlantState.Reserved:
                status = act == 1 ? "Holding fresh cuts for a Fresh Cuts order" : "Input reserved for raw orders";
                statusColor = colorMuted;
                break;
            case PlantState.StorageFull:
                status = act == 1 ? "Cold store full - click to collect" : "LINE STOPPED - storage full";
                statusColor = Color.Lerp(colorWarning, colorReady, pulse);
                break;
            default:
                status = AwaitingText(act);
                statusColor = colorMuted;
                break;
        }
        status = MaybeGlitch(status, act);
        sb.Append("<size=80%><color=#").Append(ColorUtility.ToHtmlStringRGB(statusColor)).Append('>')
          .Append(status).Append("</color></size>");

        // Line 3: ready output.
        if (HasOutput && State != PlantState.StorageFull && Time.time - lastBeltPush < 1.5f)
        {
            sb.Append("\n<size=75%><color=#").Append(ColorUtility.ToHtmlStringRGB(colorMuted)).Append(">-> belt</color></size>");
        }
        else if (HasOutput && State != PlantState.StorageFull)
        {
            sb.Append("\n<size=85%><color=#").Append(ColorUtility.ToHtmlStringRGB(Color.Lerp(colorNormal, colorReady, pulse)))
              .Append(">READY ").Append(StoredSummary()).Append(" - click</color></size>");
        }
        else if (HasOutput)
        {
            sb.Append("\n<size=75%><color=#").Append(ColorUtility.ToHtmlStringRGB(colorReady)).Append('>')
              .Append(StoredSummary()).Append("</color></size>");
        }

        // Line 4: product hint, only while selected (keeps the screen calm otherwise).
        if (IsSelected)
        {
            sb.Append("\n<size=65%>");
            foreach (ResourceType p in productOrder)
            {
                Recipe r = GetRecipe(p);
                bool cur = p == product && choice != PlantProduct.Auto;
                sb.Append("<color=#").Append(ColorUtility.ToHtmlStringRGB(cur ? colorReady : colorMuted)).Append('>');
                if (cur) sb.Append('>');
                sb.Append(ShortName(p));
                if (r != null) sb.Append(' ').Append(r.MeatPerBatch).Append("->").Append(r.OutputPerBatch)
                                 .Append(' ').Append(Mathf.RoundToInt(r.SecondsPerBatch / SpeedMultiplier)).Append('s');
                sb.Append("</color>   ");
            }
            sb.Append("<color=#").Append(ColorUtility.ToHtmlStringRGB(choice == PlantProduct.Auto ? colorReady : colorMuted)).Append('>')
              .Append(choice == PlantProduct.Auto ? ">" : "").Append("Auto</color>");
            sb.Append("\n<color=#").Append(ColorUtility.ToHtmlStringRGB(colorMuted)).Append(">[Q/E or right-click] retool line   [X] line " + (lineOn ? "on" : "OFF") + "</color>");
            sb.Append("</size>");
        }

        label.text = sb.ToString();
        label.color = Color.white;
#pragma warning restore CS0162
    }

    private string AwaitingText(int act)
    {
        Recipe r = GetRecipe(product);
        int have = (Services.Resources != null ? Services.Resources.Get(ResourceType.Meat) : 0) + inputMeat;
        int need = r != null ? r.MeatPerBatch : 1;
        switch (act)
        {
            case 1: return $"Awaiting fresh cuts from the butcher ({have}/{need})";
            case 2: return $"Input low: {have}/{need} units";
            default: return $"INPUT EMPTY {have}/{need}";
        }
    }

    private string MaybeGlitch(string text, int act)
    {
        if (!act3Glitch || act < 3) return text;
        if (Time.time < glitchUntil) return glitchText;
        if (UnityEngine.Random.value < glitchChancePerSecond * Time.deltaTime)
        {
            string[] truths = { "every body was somebody", "they had names", "AWAITING BODIES", "still warm" };
            glitchText = truths[UnityEngine.Random.Range(0, truths.Length)];
            glitchUntil = Time.time + 0.15f;
            return glitchText;
        }
        return text;
    }

    private string StoredSummary()
    {
        var sb = new System.Text.StringBuilder();
        foreach (ResourceType t in productOrder)
        {
            if (!stored.TryGetValue(t, out int n) || n <= 0) continue;
            if (sb.Length > 0) sb.Append(", ");
            sb.Append(n).Append(' ').Append(ShortName(t));
        }
        sb.Append("  (").Append(storedBatches).Append('/').Append(maxStoredBatches).Append(')');
        return sb.ToString();
    }

    private static string Bar(float t, int width)
    {
        int filled = Mathf.Clamp(Mathf.RoundToInt(t * width), 0, width);
        return "[" + new string('#', filled) + new string('-', width - filled) + "]";
    }

    private void SpawnPopup(string text, float yOffset, Color? color = null)
    {
        var go = new GameObject("ProcessingPlantPopup");
        go.transform.position = AnchorPosition() + labelOffset + Vector3.up * (1.2f + yOffset);
        var tmp = go.AddComponent<TextMeshPro>();
        tmp.text = text;
        tmp.fontSize = labelFontSize * 1.1f;
        tmp.alignment = TextAlignmentOptions.Center;
        tmp.textWrappingMode = TextWrappingModes.NoWrap;
        tmp.color = color ?? colorReady;
        go.AddComponent<FloatingPopup>().Init(cam);
    }

    private void PlayClip(AudioClip clip)
    {
        if (clip == null) return;
        if (audioSource == null)
        {
            audioSource = gameObject.AddComponent<AudioSource>();
            audioSource.playOnAwake = false;
            audioSource.spatialBlend = 0f;
        }
        audioSource.PlayOneShot(clip, volume);
    }

    private void OnActChanged(int act) => RefreshIndicator();

    // ================================================================== helpers

    private static bool IsProduct(ResourceType t) =>
        t == ResourceType.Mince || t == ResourceType.Fillet || t == ResourceType.Sausage;

    private Recipe GetRecipe(ResourceType output)
    {
        if (recipes == null) return null;
        foreach (Recipe r in recipes)
            if (r != null && r.Output == output) return r;
        return null;
    }

    private string DisplayName(ResourceType t)
    {
        Recipe r = GetRecipe(t);
        int idx = Mathf.Clamp(GameState.Act, 1, 3) - 1;
        if (r != null && r.ActLabels != null && idx < r.ActLabels.Length && !string.IsNullOrEmpty(r.ActLabels[idx]))
            return r.ActLabels[idx];
        return ShortName(t);
    }

    private static string ShortName(ResourceType t) => t.ToString();

    // ================================================================== nested helpers

    /// <summary>Rises, faces the camera and fades out, then destroys itself.</summary>
    private class FloatingPopup : MonoBehaviour
    {
        private const float Lifetime = 1.1f;
        private TMP_Text text;
        private Camera cam;
        private float age;
        private Color baseColor;

        public void Init(Camera camera)
        {
            cam = camera != null ? camera : Camera.main;
            text = GetComponent<TMP_Text>();
            baseColor = text.color;
        }

        private void Update()
        {
            age += Time.deltaTime;
            transform.position += Vector3.up * (1.2f * Time.deltaTime);
            if (cam != null) transform.rotation = cam.transform.rotation;
            if (text != null)
            {
                Color c = baseColor;
                c.a = 1f - Mathf.Clamp01((age - Lifetime * 0.5f) / (Lifetime * 0.5f));
                text.color = c;
            }
            if (age >= Lifetime) Destroy(gameObject);
        }
    }

    /// <summary>Minimal IResources used only when testing this building alone (installed by F3).</summary>
    private class StubResources : IResources
    {
        private readonly Dictionary<ResourceType, int> values = new Dictionary<ResourceType, int>();
        public event Action Changed;

        public int Get(ResourceType type) => values.TryGetValue(type, out int v) ? v : 0;

        public void Add(ResourceType type, int amount)
        {
            values[type] = Get(type) + amount;
            Changed?.Invoke();
            Debug.Log($"[StubResources] {type}: {Get(type)}");
        }

        public bool TrySpend(ResourceType type, int amount)
        {
            if (amount < 0 || Get(type) < amount) return false;
            values[type] = Get(type) - amount;
            Changed?.Invoke();
            return true;
        }
    }
}
