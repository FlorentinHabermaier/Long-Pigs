using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

/// <summary>
/// Harvestry (class name kept: Butcher). Lives on the Harvestry building's MODEL.
///
/// Flow (UI 1.0, plan 2.3):
///   GameEvents.PigSentToButcher -> static router -> queue of the least busy Harvestry
///   -> per-long-pig timer (heavier ones take longer) -> the weight becomes Fresh Cut (ResourceType.Meat), which goes
///      STRAIGHT into Services.Resources (no cold storage, no halt, no click-to-collect, no output crates)
///   -> GameEvents.PigProcessed is fired.
///
/// Automation: long pigs arriving on an INPUT conveyor join this line directly (GameEvents.PigSentToButcher is fired on
/// arrival, so tallies see them like a manual send). Nothing leaves the Harvestry by conveyor.
/// World feedback: progress bar and "+5 Fresh Cut" popups. There is deliberately no welfare readout - a sick long pig
/// just yields visibly less ("trimmed").
/// </summary>
[DisallowMultipleComponent]
public class Butcher : MonoBehaviour, IBeltConsumer
{
    // ------------------------------------------------------------------ tunables

    // Processing, yield and belt queue values come from GameConfig.Harvestry; the slaughter minimum from GameConfig.PigBalance.
    private HarvestryConfig cfg;
    private HarvestryConfig Cfg => cfg != null ? cfg : (cfg = GameConfig.Instance.Harvestry);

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
    [Tooltip("Editor / development builds only: Shift+F9 = send a stub long pig to the Harvestry, Shift+F10 = finish the running one.")]
    [SerializeField] private bool enableDebugKeys = false;

    // ------------------------------------------------------------------ public read-only state

    /// <summary>Living units lighter than this are not accepted for processing (shared with PenPanelUI).</summary>
    public static float MinSlaughterWeightKg => GameConfig.Instance.PigBalance.minSlaughterKg;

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
    /// <summary>True when a conveyor leaves this Harvestry (unused: nothing leaves by conveyor any more).</summary>
    public bool HasOutputBelt => building != null && ConveyorNetwork.HasOutput(building);
    /// <summary>True when a belt brings units into this butcher.</summary>
    public bool HasInputBelt => building != null && ConveyorNetwork.HasInput(building);

    /// <summary>Short status line for info panels (euphemistic, no welfare data).</summary>
    public string StatusText
    {
        get
        {
            if (runEnded) return "Line closed";
            if (current != null) return $"Harvesting {DisplayName(current)}" + (queue.Count > 0 ? $" (+{queue.Count} waiting)" : "");
            return queue.Count > 0 ? $"{queue.Count} {LPNames.LongPigs(queue.Count)} waiting" : "Waiting for long pigs";
        }
    }

    /// <summary>Player-facing name of a long pig ("Edna", or "#0042" when it has no name).</summary>
    public static string NameOf(LongPigData pig) => DisplayName(pig);

    /// <summary>Total Fresh Cut this Harvestry has put into stock this run.</summary>
    public int TotalFreshCut => totalFreshCut;

    /// <summary>Fresh Cut from the last finished long pig (0 before the first).</summary>
    public int LastYield => lastYield;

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
    private int totalFreshCut, lastYield;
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
        cfg = GameConfig.Instance.Harvestry;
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
        SpawnPopup($"+{count} {LPNames.LongPigs(count)} received from holding", statusColor);
    }

    /// <param name="handOver">true on demolish: pass queued long pigs on to another Harvestry (or holding).</param>
    private void Unregister(bool handOver)
    {
        if (!registered) return;
        registered = false;
        activeButchers.Remove(this);

        if (!handOver) return;

        // Demolishing must not silently eat long pigs: hand them on.
        var leftovers = new List<LongPigData>();
        if (current != null) leftovers.Add(current);
        leftovers.AddRange(queue);
        current = null;
        queue.Clear();
        foreach (var pig in leftovers) Route(pig);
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

        // World clicks only select; Fresh Cut goes to stock by itself.
        if (!runEnded) TickProcessing(Time.deltaTime);
        RefreshIndicator();
    }

    private void TickProcessing(float dt)
    {
        if (current == null)
        {
            if (queue.Count == 0) return;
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
        pig.Alive = false;
        lastYield = meat;
        totalFreshCut += meat;

        // Plan 2.3: Fresh Cut goes straight into the inventory.
        if (meat > 0)
        {
            if (Services.Resources != null) Services.Resources.Add(ResourceType.Meat, meat);
            else
            {
                debugCollectedTotal += meat;
                Debug.Log($"[Butcher] +{meat} Fresh Cut (no Services.Resources yet, debug total {debugCollectedTotal}).");
            }
        }

        string text = condemned
            ? $"Condemned: under {MinSlaughterWeightKg:0} kg\n<size=65%>0 Fresh Cut</size>"
            : $"+{meat} Fresh Cut";
        if (!condemned && trimmed > 0) text += $"\n<size=65%>-{trimmed} trimmed</size>";
        SpawnPopup(text, statusColor);
        punch = Mathf.Max(punch, 0.5f);
        PlayClip(processedClip);

        GameEvents.PigProcessed?.Invoke(pig);
    }

    private float ComputeDuration(LongPigData pig)
    {
        HarvestryConfig c = Cfg;
        float seconds = c.baseSecondsPerPig + Mathf.Max(0f, pig.Weight) * c.secondsPerKg;
        int level = building != null ? Mathf.Max(1, building.Level) : 1;
        return seconds / (1f + c.speedBonusPerLevel * (level - 1));
    }

    /// <summary>True when a living unit is too light to be processed (condemned, 0 Meat).</summary>
    private bool IsUnderweight(LongPigData pig) => pig.Alive && pig.Weight < MinSlaughterWeightKg;

    /// <summary>Expected Fresh Cut (without the fractional carry).</summary>
    private int ComputeMeat(LongPigData pig, out int trimmed) => ComputeMeat(pig, out trimmed, 0f, out _);

    private int ComputeMeat(LongPigData pig, out int trimmed, float carry, out float carryOut)
    {
        trimmed = 0;
        carryOut = carry;
        if (IsUnderweight(pig)) return 0;

        HarvestryConfig c = Cfg;
        float raw = Mathf.Max(0f, pig.Weight - c.yieldBaseKg) * c.meatPerKg;
        // Health 0 on a living unit almost certainly means "not set by the sender" -> treat as healthy.
        float health = (pig.Health <= 0f && pig.Alive) ? 1f : Mathf.Clamp01(pig.Health);
        float factor = Mathf.Lerp(c.yieldAtZeroHealth, 1f, health);

        float total = raw * factor + carry;
        int meat = Mathf.FloorToInt(total);
        carryOut = total - meat;
        if (pig.Alive && meat < c.minMeatPerPig) { meat = c.minMeatPerPig; carryOut = 0f; }

        int full = Mathf.FloorToInt(raw + carry);
        // A visibly unwell unit always shows its loss, even at small yields.
        if (factor < c.trimVisibleBelowFactor && meat >= full && full > c.minMeatPerPig) { meat = full - 1; carryOut = 0f; }
        trimmed = Mathf.Max(0, full - meat);
        return meat;
    }

    // ------------------------------------------------------------------ automation

    /// <summary>Input conveyor: a long pig joins this line while the queue is short; crates and a closed line refuse.</summary>
    public bool TryAcceptFromBelt(BeltItem item, ConveyorBelt from)
    {
        if (!isLive || runEnded || item == null || !item.IsUnit) return false;
        if (queue.Count >= Cfg.beltQueueLimit) return false;
        LongPigData pig = item.Unit;
        if (pig == null || queue.Contains(pig) || current == pig) return true;
        queue.Enqueue(pig);
        // Fired after the enqueue: Route() sees the long pig is already in a line and leaves it here.
        GameEvents.PigSentToButcher?.Invoke(pig);
        return true;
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
            foreach (var b in activeButchers.ToArray()) if (b.current != null) b.timer = b.duration;
            Debug.Log($"[Butcher][Debug] Finished the running long pig at {activeButchers.Count} Harvestry(s).");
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

    private void RefreshIndicator()
    {
        if (indicatorRoot == null) return;

        Camera cam = viewCamera != null ? viewCamera : Camera.main;
        indicatorRoot.position = AnchorPosition();
        if (cam != null) indicatorRoot.rotation = cam.transform.rotation;

        // Old world text badge / status line stay hidden: the Harvestry panel carries the details.
        badgeLabel.gameObject.SetActive(false);
        statusLabel.gameObject.SetActive(false);

        // Progress bar
        bool showBar = current != null;
        barRoot.gameObject.SetActive(showBar);
        if (showBar)
        {
            barFill.localScale = new Vector3(progressBarWidth * Progress01, 0.1f, 1f);
            barFillRenderer.color = barFillColor;
        }

        // Squash punch on the model (long pig finished)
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

    private static string DisplayName(LongPigData pig)
    {
        if (pig == null) return "";
        if (!string.IsNullOrEmpty(pig.Name)) return pig.Name;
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
