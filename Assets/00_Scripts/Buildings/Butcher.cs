using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

/// <summary>
/// Butcher ("Processing Station"). Lives on the butcher building's MODEL prefab.
///
/// Flow:
///   GameEvents.PigSentToButcher -> static router -> queue of the least busy butcher
///   -> per-pig timer (heavier units take longer) -> weight becomes Meat stored at the building
///   -> GameEvents.PigProcessed is fired -> player clicks the building to collect the Meat
///      into Services.Resources (ResourceType.Meat).
///
/// Cold storage is limited: when it is full the line halts until the player collects.
/// Automation: units arriving on an INPUT belt join this butcher's line directly (GameEvents.PigSentToButcher is
/// fired on arrival, so tallies and Marbles see them like a manual send). With an OUTPUT belt the Meat leaves in
/// crates (up to AutomationBalance.MeatPerCrate each) instead of waiting for a click; a blocked belt falls back to
/// cold storage and the click.
/// All feedback is world-space (status line, progress bar, pulsing "ready" badge, popups);
/// there is deliberately no welfare readout - a sick unit just yields visibly less ("trimmed").
/// </summary>
[DisallowMultipleComponent]
public class Butcher : MonoBehaviour, IBeltConsumer
{
    // ------------------------------------------------------------------ tunables

    [Header("Processing")]
    [Tooltip("Fixed seconds per unit, independent of weight.")]
    [SerializeField, Min(0.1f)] private float baseSecondsPerPig = 3f;
    [Tooltip("Additional seconds per kg of live weight (obese units block the line longer).")]
    [SerializeField, Min(0f)] private float secondsPerKg = 0.04f;
    [Tooltip("Processing speed bonus per building level above 1 (0.25 = +25% per level).")]
    [SerializeField, Min(0f)] private float speedBonusPerLevel = 0.25f;

    [Header("Yield")]
    [Tooltip("Live weight (kg) that yields nothing: frame, offal, 'trim'. Meat = (weight - this) * meatPerKg * health factor.")]
    [SerializeField, Min(0f)] private float yieldBaseKg = 50f; // ECO: 40 -> 50 (sim_v4.py: light 80 kg harvests were the dominant line)
    [Tooltip("Meat per kg ABOVE yieldBaseKg. 0.12: a 60 kg unit gives 1 Meat, an 80 kg unit 3, a 90 kg market unit 4.8, a 120 kg GrowMax unit 8. " +
             "Buying a unit and sending it straight back is therefore never worth it - growth is (Balance ECO, sim_v4.py).")]
    [SerializeField, Min(0f)] private float meatPerKg = 0.12f; // ECO: 0.10 -> 0.12 (market weight stays ~5 Meat)
    [Tooltip("Living units below this weight are refused by the pen panel and condemned (0 Meat) if they reach the line anyway.")]
    [SerializeField, Min(0f)] private float minSlaughterWeightKg = 60f;
    [Tooltip("Yield multiplier for a unit at Health 0 (lerps to 1 at Health 1). Unset health (0 on a living unit) is treated as healthy.")]
    [SerializeField, Range(0f, 1f)] private float yieldAtZeroHealth = 0.6f;
    [Tooltip("Below this health-based yield factor at least 1 Meat is trimmed, so '-N trimmed' stays visible at small yields.")]
    [SerializeField, Range(0f, 1f)] private float trimVisibleBelowFactor = 0.9f;
    [Tooltip("Minimum Meat per processed unit at or above the minimum slaughter weight.")]
    [SerializeField, Min(0)] private int minMeatPerPig = 1;

    [Header("Automation")]
    [Tooltip("Units waiting in line before an input belt has to hold the next one (keeps the queue visible on the belt).")]
    [SerializeField, Min(1)] private int beltQueueLimit = 3;

    [Header("Cold storage")]
    [Tooltip("Max Meat held at the building (~3 market units). The line halts before starting a unit that would not fit.")]
    [SerializeField, Min(1)] private int storageCapacity = 24;

    [Header("Indicator (world space)")]
    [Tooltip("Optional designer-made object shown while Meat is ready (e.g. a crate sprite). The runtime badge is shown regardless.")]
    [SerializeField] private GameObject readyIndicator;
    [Tooltip("Camera used for click raycasts and billboarding. Falls back to Camera.main.")]
    [SerializeField] private Camera viewCamera;
    [SerializeField] private float indicatorHeight = 0.6f;
    [SerializeField, Min(0.1f)] private float indicatorScale = 1f;
    [SerializeField] private float progressBarWidth = 1.4f;
    [SerializeField] private Color readyColor = new Color(1f, 0.86f, 0.45f);
    [SerializeField] private Color fullColor = new Color(0.95f, 0.38f, 0.33f);
    [SerializeField] private Color statusColor = new Color(0.86f, 0.9f, 0.95f);
    [SerializeField] private Color barFillColor = new Color(0.86f, 0.55f, 0.58f);
    [SerializeField] private Color barBackColor = new Color(0.16f, 0.19f, 0.24f, 0.85f);

    [Header("Audio (optional)")]
    [SerializeField] private AudioClip processedClip;
    [SerializeField] private AudioClip collectClip;
    [SerializeField] private AudioClip haltedClip;
    [SerializeField, Range(0f, 1f)] private float volume = 0.7f;

    [Header("Debug")]
    [Tooltip("Editor / development builds only: Shift+F9 = send a stub unit to the butcher, Shift+F10 = collect all butchers.")]
    [SerializeField] private bool enableDebugKeys = false;

    // ------------------------------------------------------------------ public read-only state

    /// <summary>Living units lighter than this are not accepted for processing (shared with PenPanelUI).</summary>
    public static float MinSlaughterWeightKg { get; private set; } = 60f;

    public int StoredMeat => storedMeat;
    public int StorageCapacity => storageCapacity;
    public bool HasOutput => storedMeat > 0;
    public bool IsStorageFull => isHalted;
    public bool IsProcessing => current != null;
    public LongPigData CurrentPig => current;
    public int QueueLength => queue.Count;
    /// <summary>Units waiting plus the one on the line.</summary>
    public int Load => queue.Count + (current != null ? 1 : 0);
    public float Progress01 => current == null || duration <= 0f ? 0f : Mathf.Clamp01(timer / duration);
    /// <summary>Game seconds until the current unit is done (0 when idle).</summary>
    public float SecondsLeft => current == null ? 0f : Mathf.Max(0f, duration - timer);
    /// <summary>Units waiting at this line, in processing order (read-only view for the inspector).</summary>
    public IReadOnlyCollection<LongPigData> Queue => queue;
    /// <summary>Expected Fresh Cuts from one unit at this Butcher (same formula as processing, without carry).</summary>
    public int EstimateMeat(LongPigData pig) => pig == null ? 0 : ComputeMeat(pig, out _);
    /// <summary>Game seconds this Butcher needs for one unit.</summary>
    public float EstimateSeconds(LongPigData pig) => pig == null ? 0f : ComputeDuration(pig);
    /// <summary>True when a belt leaves this butcher (Meat is shipped in crates instead of stored).</summary>
    public bool HasOutputBelt => building != null && ConveyorNetwork.HasOutput(building);
    /// <summary>True when a belt brings units into this butcher.</summary>
    public bool HasInputBelt => building != null && ConveyorNetwork.HasInput(building);

    /// <summary>Short status line for info panels (euphemistic, no welfare data).</summary>
    public string StatusText
    {
        get
        {
            if (runEnded) return "Line closed";
            if (isHalted) return $"Cold storage full ({storedMeat}/{storageCapacity}) - line halted" + (queue.Count > 0 ? $" (+{queue.Count} waiting)" : "");
            if (current != null) return $"Processing {DisplayName(current)}" + (queue.Count > 0 ? $" (+{queue.Count} waiting)" : "");
            if (storedMeat > 0) return HasOutputBelt ? $"{storedMeat} Meat waiting for the belt" : $"{storedMeat} Meat ready";
            return GameState.Act <= 1 ? "Ready for the next guest" : "Awaiting units";
        }
    }

    // ------------------------------------------------------------------ static routing

    private static readonly List<Butcher> activeButchers = new List<Butcher>();
    private static readonly Queue<LongPigData> unassigned = new Queue<LongPigData>();
    private static bool applicationQuitting;

    public static IReadOnlyList<Butcher> ActiveButchers => activeButchers;
    /// <summary>
    /// Units sent while no butcher exists ("in holding"). They flow into the first butcher that is built,
    /// which then shows a "+N units received from holding" popup. Pen UI (T08) can read this to show
    /// "No processing station - N units in holding" or to disable its Harvest button when
    /// <see cref="HasAnyStation"/> is false.
    /// </summary>
    public static int UnassignedCount => unassigned.Count;
    /// <summary>True while at least one live, running butcher exists.</summary>
    public static bool HasAnyStation
    {
        get { foreach (var b in activeButchers) if (!b.runEnded) return true; return false; }
    }
    /// <summary>Fired with the new holding count whenever a unit enters or leaves holding.</summary>
    public static event System.Action<int> UnassignedChanged;
    public static int TotalStoredMeat
    {
        get { int sum = 0; foreach (var b in activeButchers) sum += b.storedMeat; return sum; }
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        activeButchers.Clear();
        unassigned.Clear();
        applicationQuitting = false;
        GameEvents.PigSentToButcher -= Route;
        SceneManager.sceneUnloaded -= OnSceneUnloaded;
        UnassignedChanged = null;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Hook()
    {
        GameEvents.PigSentToButcher -= Route;
        GameEvents.PigSentToButcher += Route;
        SceneManager.sceneUnloaded -= OnSceneUnloaded;
        SceneManager.sceneUnloaded += OnSceneUnloaded;
        Application.quitting -= OnQuitting;
        Application.quitting += OnQuitting;
    }

    private static void OnQuitting() => applicationQuitting = true;

    private static void OnSceneUnloaded(Scene _)
    {
        if (unassigned.Count == 0) return;
        unassigned.Clear();
        UnassignedChanged?.Invoke(0);
    }

    private static void Route(LongPigData pig)
    {
        if (pig == null) return;

        // Guard against double sends of the same unit.
        if (unassigned.Contains(pig)) return;
        foreach (var b in activeButchers)
            if (b.current == pig || b.queue.Contains(pig)) return;

        Butcher target = null;
        foreach (var b in activeButchers)
        {
            if (b.runEnded) continue;
            if (target == null || b.Load < target.Load) target = b;
        }

        if (target == null)
        {
            unassigned.Enqueue(pig);
            Debug.LogWarning($"[Butcher] No processing station built - unit {pig.Id} is in holding ({unassigned.Count} in holding).");
            UnassignedChanged?.Invoke(unassigned.Count);
            return;
        }

        target.queue.Enqueue(pig);
    }

    // ------------------------------------------------------------------ instance state

    private readonly Queue<LongPigData> queue = new Queue<LongPigData>();
    private LongPigData current;
    private float timer, duration;
    private int storedMeat;
    private bool isHalted, wasHalted;
    private bool runEnded;
    private bool isLive;          // false when instantiated as a placement preview
    private bool registered;
    private int debugCollectedTotal;
    private int pendingHoldingPopup;  // units absorbed from holding before the indicator existed
    private float meatCarry;          // fractional Meat carried between units, so rounding never favours light units

    private Building building;
    private BuildingSystem buildingSystem;
    private AudioSource audioSource;

    // Runtime-built indicator
    private Transform indicatorRoot;
    private TextMeshPro statusLabel, badgeLabel;
    private Transform barRoot, barFill;
    private SpriteRenderer barFillRenderer;
    private Vector3 anchorOffset;
    private float punch;          // 0..1 squash on collect / complete
    private Vector3 modelBaseScale;

    private struct Popup { public TextMeshPro Text; public float Age; public Vector3 Start; public Color Color; }
    private readonly List<Popup> popups = new List<Popup>();
    private const float PopupLife = 1.3f;

    private static Sprite whiteSprite;

    private static readonly string[] StubNames =
        { "Bertha", "Hamish", "Clover", "Dot", "Percy", "Mabel", "Otto", "Rosie", "Wilbur", "June" };

    // ------------------------------------------------------------------ lifecycle

    private void Awake()
    {
        MinSlaughterWeightKg = minSlaughterWeightKg;
        isLive = GetComponentInParent<BuildingPreview>(true) == null;
        building = GetComponentInParent<Building>();
        modelBaseScale = transform.localScale;
    }

    private void OnEnable()
    {
        if (!isLive) return;
        Register();
        if (indicatorRoot != null) indicatorRoot.gameObject.SetActive(true);
        GameEvents.GameOver += OnRunEnded;
        GameEvents.Promoted += OnRunEnded;
    }

    private void Start()
    {
        // Re-check: parenting under a preview may only be visible now.
        if (GetComponentInParent<BuildingPreview>(true) != null)
        {
            isLive = false;
            Unregister(false);
            GameEvents.GameOver -= OnRunEnded;
            GameEvents.Promoted -= OnRunEnded;
            enabled = false;
            return;
        }

        building = GetComponentInParent<Building>();
        buildingSystem = FindFirstObjectByType<BuildingSystem>();
        if (viewCamera == null) viewCamera = Camera.main;

        if (processedClip != null || collectClip != null || haltedClip != null)
        {
            audioSource = gameObject.AddComponent<AudioSource>();
            audioSource.playOnAwake = false;
            audioSource.spatialBlend = 0f;
        }

        BuildIndicator();
        if (pendingHoldingPopup > 0) { ShowHoldingPopup(pendingHoldingPopup); pendingHoldingPopup = 0; }
        RefreshIndicator();
    }

    private void OnDisable()
    {
        if (!isLive) return;
        GameEvents.GameOver -= OnRunEnded;
        GameEvents.Promoted -= OnRunEnded;

        bool teardown = applicationQuitting || !gameObject.scene.isLoaded;
        Unregister(!teardown);
        transform.localScale = modelBaseScale;
        if (indicatorRoot != null && !teardown) indicatorRoot.gameObject.SetActive(false);
    }

    private void OnDestroy()
    {
        // The indicator is not a child of this model (so the squash punch doesn't shake it): clean it up.
        if (indicatorRoot != null) Destroy(indicatorRoot.gameObject);
        foreach (var p in popups)
            if (p.Text != null) Destroy(p.Text.gameObject);
        popups.Clear();
    }

    private void Register()
    {
        if (registered) return;
        registered = true;
        activeButchers.Add(this);

        // Units sent before any station existed flow in now - and say so, so they don't feel lost.
        if (unassigned.Count == 0) return;
        int absorbed = 0;
        while (unassigned.Count > 0) { queue.Enqueue(unassigned.Dequeue()); absorbed++; }
        UnassignedChanged?.Invoke(0);
        if (indicatorRoot != null) ShowHoldingPopup(absorbed);
        else pendingHoldingPopup += absorbed;
    }

    private void ShowHoldingPopup(int count)
    {
        if (count <= 0) return;
        string noun = GameState.Act <= 1 ? (count == 1 ? "guest" : "guests") : "units";
        SpawnPopup($"+{count} {noun} received from holding", statusColor);
    }

    /// <param name="handOver">true on demolish: pass queued units on and pay out stored Meat.</param>
    private void Unregister(bool handOver)
    {
        if (!registered) return;
        registered = false;
        activeButchers.Remove(this);

        if (!handOver) return;

        // Demolishing must not silently eat units or output: hand units on, pay out storage.
        var leftovers = new List<LongPigData>();
        if (current != null) leftovers.Add(current);
        leftovers.AddRange(queue);
        current = null;
        queue.Clear();
        foreach (var pig in leftovers) Route(pig);

        if (storedMeat > 0) Collect();
    }

    private void OnRunEnded(RunSummary _) => runEnded = true;

    // ------------------------------------------------------------------ update

    private void Update()
    {
        if (!isLive) return;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        if (enableDebugKeys && activeButchers.Count > 0 && activeButchers[0] == this)
            HandleDebugKeys();
#endif

        // World clicks only select (audit A1-1): collecting lives in the inspector (Collect button / C = Collect all).

        if (!runEnded) TickProcessing(Time.deltaTime);
        FlushToBelt();

        if (isHalted && !wasHalted) PlayClip(haltedClip);
        wasHalted = isHalted;

        RefreshIndicator();
    }

    private void TickProcessing(float dt)
    {
        if (current == null)
        {
            isHalted = false;
            if (queue.Count == 0) return;

            LongPigData next = queue.Peek();
            int expected = ComputeMeat(next, out _);
            // A unit that would overflow storage waits; an empty storage always accepts.
            if (storedMeat > 0 && storedMeat + expected > storageCapacity)
            {
                isHalted = true;
                return;
            }

            current = queue.Dequeue();
            timer = 0f;
            duration = ComputeDuration(current);
        }

        timer += dt;
        if (timer >= duration) CompleteCurrent();
    }

    private void CompleteCurrent()
    {
        LongPigData pig = current;
        current = null;
        timer = duration = 0f;

        bool condemned = IsUnderweight(pig);
        int meat = ComputeMeat(pig, out int trimmed, meatCarry, out meatCarry);
        storedMeat += meat;
        pig.Alive = false;

        string text = condemned
            ? $"Condemned: under {minSlaughterWeightKg:0} kg\n<size=65%>0 Meat</size>"
            : $"+{meat} Meat";
        if (!condemned && trimmed > 0) text += $"\n<size=65%>-{trimmed} trimmed</size>";
        SpawnPopup(text, statusColor);
        punch = Mathf.Max(punch, 0.5f);
        PlayClip(processedClip);

        GameEvents.PigProcessed?.Invoke(pig);
    }

    private float ComputeDuration(LongPigData pig)
    {
        float seconds = baseSecondsPerPig + Mathf.Max(0f, pig.Weight) * secondsPerKg;
        int level = building != null ? Mathf.Max(1, building.Level) : 1;
        return seconds / (1f + speedBonusPerLevel * (level - 1));
    }

    /// <summary>True when a living unit is too light to be processed (condemned, 0 Meat).</summary>
    private bool IsUnderweight(LongPigData pig) => pig.Alive && pig.Weight < minSlaughterWeightKg;

    /// <summary>Expected Meat (without the fractional carry) - used for the cold storage check.</summary>
    private int ComputeMeat(LongPigData pig, out int trimmed) => ComputeMeat(pig, out trimmed, 0f, out _);

    private int ComputeMeat(LongPigData pig, out int trimmed, float carry, out float carryOut)
    {
        trimmed = 0;
        carryOut = carry;
        if (IsUnderweight(pig)) return 0;

        float raw = Mathf.Max(0f, pig.Weight - yieldBaseKg) * meatPerKg;
        // Health 0 on a living unit almost certainly means "not set by the sender" -> treat as healthy.
        float health = (pig.Health <= 0f && pig.Alive) ? 1f : Mathf.Clamp01(pig.Health);
        float factor = Mathf.Lerp(yieldAtZeroHealth, 1f, health);

        float total = raw * factor + carry;
        int meat = Mathf.FloorToInt(total);
        carryOut = total - meat;
        if (pig.Alive && meat < minMeatPerPig) { meat = minMeatPerPig; carryOut = 0f; }

        int full = Mathf.FloorToInt(raw + carry);
        // A visibly unwell unit always shows its loss, even at small yields.
        if (factor < trimVisibleBelowFactor && meat >= full && full > minMeatPerPig) { meat = full - 1; carryOut = 0f; }
        trimmed = Mathf.Max(0, full - meat);
        return meat;
    }

    // ------------------------------------------------------------------ automation

    private float lastBeltPush = -10f;

    /// <summary>Input belt: a unit joins this line while the queue is short; crates and a closed line refuse.</summary>
    public bool TryAcceptFromBelt(BeltItem item, ConveyorBelt from)
    {
        if (!isLive || runEnded || item == null || !item.IsUnit) return false;
        if (queue.Count >= beltQueueLimit) return false;
        LongPigData pig = item.Unit;
        if (pig == null || queue.Contains(pig) || current == pig) return true;
        queue.Enqueue(pig);
        // Fired after the enqueue: Route() sees the unit is already in a line and leaves it here.
        GameEvents.PigSentToButcher?.Invoke(pig);
        return true;
    }

    /// <summary>Output belt: cold storage leaves in crates as fast as the belt takes them.</summary>
    private void FlushToBelt()
    {
        if (storedMeat <= 0 || building == null) return;
        int amount = Mathf.Min(storedMeat, Mathf.Max(1, AutomationBalance.MeatPerCrate));
        if (!ConveyorNetwork.TryPushOutput(building, BeltItem.ForCrate(ResourceType.Meat, amount))) return;
        storedMeat -= amount;
        isHalted = false;
        lastBeltPush = Time.time;
    }

    // ------------------------------------------------------------------ collecting

    private void HandleClick()
    {
        Mouse mouse = Mouse.current;
        if (!CameraRig.WorldClickReleased(mouse)) return;
        if (InputGate.BlockingModalOpen) return;
        if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject()) return;
        if (buildingSystem != null && buildingSystem.isPlacing) return;

        Camera cam = viewCamera != null ? viewCamera : Camera.main;
        if (cam == null) return;

        Ray ray = cam.ScreenPointToRay(mouse.position.ReadValue());
        if (!Physics.Raycast(ray, out RaycastHit hit, Mathf.Infinity, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            return;

        if (!IsPartOfThisBuilding(hit.collider.transform)) return;

        if (storedMeat > 0) Collect();
        else punch = Mathf.Max(punch, 0.2f);   // small acknowledgement, status line explains why
    }

    private bool IsPartOfThisBuilding(Transform t)
    {
        if (t.GetComponentInParent<Butcher>() == this) return true;
        // Collider may sit on the Building root rather than the model.
        return building != null && t.GetComponentInParent<Building>() == building;
    }

    /// <summary>Moves all stored Meat into Services.Resources. Returns the amount collected.</summary>
    public int Collect()
    {
        int amount = storedMeat;
        if (amount <= 0) return 0;
        storedMeat = 0;
        isHalted = false;

        if (Services.Resources != null)
        {
            Services.Resources.Add(ResourceType.Meat, amount);
        }
        else
        {
            debugCollectedTotal += amount;
            Debug.Log($"[Butcher] Collected {amount} Meat (no Services.Resources yet, debug total {debugCollectedTotal}).");
        }

        if (isActiveAndEnabled && indicatorRoot != null)
        {
            SpawnPopup($"+{amount} Meat collected", readyColor);
            punch = 1f;
            PlayClip(collectClip);
        }
        return amount;
    }

    // ------------------------------------------------------------------ debug

#if UNITY_EDITOR || DEVELOPMENT_BUILD
    // Shift+F9 / Shift+F10: plain F9/F10 belong to ActManager (T12).
    private void HandleDebugKeys()
    {
        Keyboard kb = Keyboard.current;
        if (kb == null) return;
        if (!kb.shiftKey.isPressed) return;

        if (kb.f9Key.wasPressedThisFrame)
        {
            var pig = new LongPigData
            {
                Id = Random.Range(1, 9999),
                Name = StubNames[Random.Range(0, StubNames.Length)],
                Weight = Random.Range(60f, 140f),
                Health = Random.Range(0.3f, 1f),
                Stress = Random.Range(0f, 1f),
            };
            Debug.Log($"[Butcher][Debug] Sending {pig.Name} #{pig.Id:D4} ({pig.Weight:F0} kg, health {pig.Health:F2}).");
            GameEvents.PigSentToButcher?.Invoke(pig);
        }

        if (kb.f10Key.wasPressedThisFrame)
        {
            int total = 0;
            foreach (var b in activeButchers.ToArray()) total += b.Collect();
            Debug.Log($"[Butcher][Debug] Collected {total} Meat from {activeButchers.Count} station(s).");
        }
    }
#endif

    // ------------------------------------------------------------------ indicator

    private void BuildIndicator()
    {
        anchorOffset = ComputeAnchorOffset();
        indicatorRoot = new GameObject("ButcherIndicator").transform;
        // Parent to the Building root (not this model) so the squash punch on the model never shakes the text.
        // If the Butcher sits on the Building root itself, keep the indicator unparented; it follows AnchorPosition.
        Transform parent = (building != null && building.transform != transform) ? building.transform : null;
        indicatorRoot.SetParent(parent, false);
        indicatorRoot.position = AnchorPosition();
        indicatorRoot.localScale = parent != null
            ? DivideScale(Vector3.one * indicatorScale, parent.lossyScale)
            : Vector3.one * indicatorScale;

        badgeLabel = CreateLabel("ReadyBadge", indicatorRoot, new Vector3(0f, 0.75f, 0f), 6f, readyColor);
        badgeLabel.fontStyle = FontStyles.Bold;

        statusLabel = CreateLabel("Status", indicatorRoot, new Vector3(0f, 0.32f, 0f), 2.6f, statusColor);

        barRoot = new GameObject("ProgressBar").transform;
        barRoot.SetParent(indicatorRoot, false);
        barRoot.localPosition = Vector3.zero;

        var back = CreateQuad("Back", barRoot, barBackColor, 10);
        back.transform.localPosition = new Vector3(-progressBarWidth * 0.5f - 0.03f, 0f, 0.001f);
        back.transform.localScale = new Vector3(progressBarWidth + 0.06f, 0.16f, 1f);

        barFillRenderer = CreateQuad("Fill", barRoot, barFillColor, 11);
        barFill = barFillRenderer.transform;
        barFill.localPosition = new Vector3(-progressBarWidth * 0.5f, 0f, 0f);
        barFill.localScale = new Vector3(0f, 0.1f, 1f);
    }

    /// <summary>Old world text (badge + status line). Off: BuildingBadges and the inspector replace it.</summary>
    private static readonly bool ShowWorldText = false;

    private void RefreshIndicator()
    {
        if (indicatorRoot == null) return;

        Camera cam = viewCamera != null ? viewCamera : Camera.main;
        indicatorRoot.position = AnchorPosition();
        if (cam != null) indicatorRoot.rotation = cam.transform.rotation;

        // With an output belt the Meat leaves by itself: the badge only asks for a click when the belt is backed up.
        bool hasOutput = storedMeat > 0 && (Time.time - lastBeltPush > 1.5f || isHalted);

        // Ready badge: the one thing that asks for a click. Pulses; red and faster when the line is halted.
        // The world status badge (BuildingBadges) shows the count; the old text badge stays hidden (ui-spec 10).
        badgeLabel.gameObject.SetActive(false);
        if (ShowWorldText)
        {
            bool showHint = GameState.Act <= 1;   // Act 1 teaches the click, later acts drop the hint
            badgeLabel.text = showHint
                ? $"{storedMeat} MEAT\n<size=40%>click to collect</size>"
                : $"{storedMeat} MEAT";
            badgeLabel.color = isHalted ? fullColor : readyColor;
            float speed = isHalted ? 9f : 4f;
            float amp = isHalted ? 0.12f : 0.06f;
            badgeLabel.transform.localScale = Vector3.one * (1f + Mathf.Sin(Time.time * speed) * amp);
        }
        if (readyIndicator != null && readyIndicator.activeSelf != hasOutput)
            readyIndicator.SetActive(hasOutput);

        // Status line: only when something is happening (keeps idle farms quiet).
        string status = null;
        string waiting = queue.Count > 0 ? WaitingTag(queue.Count) : "";
        if (runEnded) status = null;
        else if (isHalted) status = "Cold storage full - line halted" + waiting;
        else if (current != null)
            status = (GameState.Act >= 3 ? DisplayName(current) : $"Processing {DisplayName(current)}") + waiting;
        statusLabel.gameObject.SetActive(false); // the inspector and the world badge carry the status line
        if (ShowWorldText)
        {
            statusLabel.text = status;
            statusLabel.color = isHalted ? fullColor : statusColor;
        }

        // Progress bar
        bool showBar = current != null || isHalted;
        barRoot.gameObject.SetActive(showBar);
        if (showBar)
        {
            float p = isHalted ? 1f : Progress01;
            barFill.localScale = new Vector3(progressBarWidth * p, 0.1f, 1f);
            barFillRenderer.color = isHalted ? fullColor : barFillColor;
        }

        // Squash punch on the model (collect / unit finished)
        if (punch > 0f)
        {
            punch = Mathf.Max(0f, punch - Time.deltaTime * 4f);
            float s = Mathf.Sin(punch * Mathf.PI) * 0.12f;
            transform.localScale = new Vector3(modelBaseScale.x * (1f + s), modelBaseScale.y * (1f - s), modelBaseScale.z * (1f + s));
        }
        else if (transform.localScale != modelBaseScale)
        {
            transform.localScale = modelBaseScale;
        }

        UpdatePopups(cam);
    }

    /// <summary>"+N waiting" tag. Act 3 drops the words and lets the count flicker (frantic line).</summary>
    private static string WaitingTag(int count)
    {
        if (GameState.Act >= 3)
        {
            // Irregular flicker: mostly visible, occasionally drops out or flashes bright.
            float n = Mathf.PerlinNoise(Time.time * 6f, 0.37f);
            string alpha = n < 0.3f ? "33" : n > 0.7f ? "FF" : "AA";
            return $"  <alpha=#{alpha}>+{count}";
        }
        return $"  <alpha=#99>(+{count} waiting)";
    }

    private string DisplayName(LongPigData pig)
    {
        // Act 1: names. From Act 2 on the line only sees IDs.
        if (GameState.Act <= 1 && !string.IsNullOrEmpty(pig.Name)) return pig.Name;
        return $"#{pig.Id:D4}";
    }

    private Vector3 AnchorPosition() => transform.position + anchorOffset;

    /// <summary>Top centre of the model's renderers (computed once; buildings never move or rotate).</summary>
    private Vector3 ComputeAnchorOffset()
    {
        Vector3 top = transform.position;
        Renderer[] renderers = GetComponentsInChildren<Renderer>();
        bool found = false;
        Bounds bounds = default;
        foreach (Renderer r in renderers)
        {
            if (indicatorRoot != null && r.transform.IsChildOf(indicatorRoot)) continue;
            if (!found) { bounds = r.bounds; found = true; }
            else bounds.Encapsulate(r.bounds);
        }
        if (found) top = new Vector3(bounds.center.x, bounds.max.y, bounds.center.z);
        return top + Vector3.up * indicatorHeight - transform.position;
    }

    private void SpawnPopup(string text, Color color)
    {
        if (indicatorRoot == null) return;
        var label = CreateLabel("Popup", null, Vector3.zero, 3.2f, color);
        label.text = text;
        label.transform.localScale = Vector3.one * indicatorScale;
        Vector3 start = indicatorRoot.position + Vector3.up * (1.1f * indicatorScale);
        label.transform.position = start;
        popups.Add(new Popup { Text = label, Age = 0f, Start = start, Color = color });
    }

    private void UpdatePopups(Camera cam)
    {
        for (int i = popups.Count - 1; i >= 0; i--)
        {
            Popup p = popups[i];
            p.Age += Time.deltaTime;
            if (p.Text == null || p.Age >= PopupLife)
            {
                if (p.Text != null) Destroy(p.Text.gameObject);
                popups.RemoveAt(i);
                continue;
            }
            float t = p.Age / PopupLife;
            p.Text.transform.position = p.Start + Vector3.up * (0.9f * indicatorScale * t);
            if (cam != null) p.Text.transform.rotation = cam.transform.rotation;
            Color c = p.Color;
            c.a = 1f - t * t;
            p.Text.color = c;
            popups[i] = p;
        }
    }

    // ------------------------------------------------------------------ helpers

    private static TextMeshPro CreateLabel(string name, Transform parent, Vector3 localPos, float fontSize, Color color)
    {
        var go = new GameObject(name);
        if (parent != null) go.transform.SetParent(parent, false);
        go.transform.localPosition = localPos;
        var tmp = go.AddComponent<TextMeshPro>();
        tmp.fontSize = fontSize;
        tmp.alignment = TextAlignmentOptions.Center;
        tmp.textWrappingMode = TextWrappingModes.NoWrap;
        tmp.color = color;
        tmp.outlineWidth = 0.2f;
        tmp.outlineColor = new Color32(20, 24, 32, 255);
        tmp.rectTransform.sizeDelta = new Vector2(8f, 2f);
        tmp.sortingOrder = 20;
        return tmp;
    }

    private static SpriteRenderer CreateQuad(string name, Transform parent, Color color, int order)
    {
        if (whiteSprite == null)
        {
            var tex = new Texture2D(1, 1) { filterMode = FilterMode.Point, name = "ButcherWhite" };
            tex.SetPixel(0, 0, Color.white);
            tex.Apply();
            whiteSprite = Sprite.Create(tex, new Rect(0, 0, 1, 1), new Vector2(0f, 0.5f), 1f);
        }
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        var sr = go.AddComponent<SpriteRenderer>();
        sr.sprite = whiteSprite;
        sr.color = color;
        sr.sortingOrder = order;
        return sr;
    }

    private static Vector3 DivideScale(Vector3 a, Vector3 b)
    {
        return new Vector3(
            Mathf.Approximately(b.x, 0f) ? a.x : a.x / b.x,
            Mathf.Approximately(b.y, 0f) ? a.y : a.y / b.y,
            Mathf.Approximately(b.z, 0f) ? a.z : a.z / b.z);
    }

    private void PlayClip(AudioClip clip)
    {
        if (clip != null && audioSource != null) audioSource.PlayOneShot(clip, volume);
    }
}
