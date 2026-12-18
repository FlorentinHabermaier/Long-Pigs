using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Butchery (class name kept: ProcessingPlant). Lives on the MODEL of the Butchery building.
///
/// UI 1.0 (plan 2.5): a manual production queue. The player adds single items (Mince, Sausage, Steak) in the Butchery
/// panel ("clicking a product adds to due production"); the line works them off first in, first out:
///   - when idle and the queue is not empty, the head item's Fresh Cut is paid from farm stock (TrySpendSilent);
///     if stock is short the line waits for it (no reservation, no skipping),
///   - after the item's time the finished unit goes straight into the inventory (Services.Resources.Add(product, 1))
///     and LPGameEvents.RaiseProductMade(product) is raised.
///
/// Recipes (Fresh Cut cost, seconds at level 1), speed bonus and queue cap come from GameConfig.Butchery.
///
/// No product choice, no Auto, no line switch, no cold store, no input hopper, no output belt: the Butchery takes no
/// conveyors. Demolishing it mid-item refunds that item's Fresh Cut. Speed bonus per building level stays.
/// Debug (editor / development builds only, enableDebugKeys, Ctrl+Alt): F3 = +10 Fresh Cut, F4 = finish the running item.
/// </summary>
public class ProcessingPlant : MonoBehaviour, IBeltConsumer
{
    public enum PlantState { AwaitingInput, Processing, StorageFull, Off, Reserved }

    // ------------------------------------------------------------------ registry

    private static readonly List<ProcessingPlant> all = new List<ProcessingPlant>();

    /// <summary>All live (non-preview) Butcheries.</summary>
    public static IReadOnlyList<ProcessingPlant> All => all;

    /// <summary>True when at least one Butchery exists (processed products can be ordered).</summary>
    public static bool AnyExists => all.Count > 0;

    /// <summary>Every Butchery can make every processed product: true when one exists and the product is processed.</summary>
    public static bool AnyProduces(ResourceType product) => AnyExists && IsProduct(product);

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => all.Clear();

    // ------------------------------------------------------------------ recipes (GameConfig.Butchery)

    private static ButcheryConfig Cfg => GameConfig.Instance.Butchery;

    /// <summary>Fresh Cut one unit of a processed product costs (0 for anything else).</summary>
    public static int CostOf(ResourceType product) => Cfg.CostOf(product);

    /// <summary>Seconds one unit takes at level 1 (0 for anything else).</summary>
    public static float BaseSecondsOf(ResourceType product) => Cfg.BaseSecondsOf(product);

    private static bool IsProduct(ResourceType t) => Cfg.IsProcessed(t);

    // ------------------------------------------------------------------ tunables

    [Header("Feedback (optional)")]
    [SerializeField] private Vector3 popupOffset = new Vector3(0f, 1.6f, 0f);
    [SerializeField, Min(0.1f)] private float popupFontSize = 3.3f;
    [SerializeField] private Color popupColor = new Color(1.00f, 0.86f, 0.45f);
    [SerializeField] private AudioClip itemDoneClip;
    [SerializeField, Range(0f, 1f)] private float volume = 0.7f;

    [Header("Debug")]
    [SerializeField] private bool enableDebugKeys = false;
    [SerializeField, Min(1)] private int debugMeatAmount = 10;

    // ------------------------------------------------------------------ public API

    /// <summary>Any change the panel shows: queue added / removed, item started, item finished.</summary>
    public event Action Changed;
    /// <summary>Raised with the product whenever one unit is finished (already added to the inventory).</summary>
    public event Action<ResourceType> ItemFinished;

    /// <summary>Seconds one unit of <paramref name="product"/> takes at this Butchery (level bonus included).</summary>
    public float SecondsFor(ResourceType product) => BaseSecondsOf(product) / SpeedMultiplier;

    /// <summary>Adds n items of a processed product to the end of the queue (capped at maxDue items due).</summary>
    public void Enqueue(ResourceType product, int n = 1)
    {
        if (!IsProduct(product) || n <= 0) return;
        int room = Mathf.Max(0, Cfg.maxDue - DueTotal);
        n = Mathf.Min(n, room);
        if (n <= 0) return;
        for (int i = 0; i < n; i++) queue.Add(product);
        RaiseChanged();
    }

    /// <summary>Removes the newest not-yet-started item of that product. False when there is none.</summary>
    public bool DequeueOne(ResourceType product)
    {
        for (int i = queue.Count - 1; i >= 0; i--)
        {
            if (queue[i] != product) continue;
            queue.RemoveAt(i);
            RaiseChanged();
            return true;
        }
        return false;
    }

    /// <summary>Items of a product still to make (queued + the running one).</summary>
    public int Due(ResourceType product)
    {
        int n = running && runningItem == product ? 1 : 0;
        foreach (ResourceType t in queue) if (t == product) n++;
        return n;
    }

    /// <summary>All items still to make (queued + running).</summary>
    public int DueTotal => queue.Count + (running ? 1 : 0);

    /// <summary>Items waiting, not started yet.</summary>
    public int QueuedCount => queue.Count;

    /// <summary>The item in production right now (null when idle or waiting for Fresh Cut).</summary>
    public ResourceType? CurrentItem => running ? runningItem : (ResourceType?)null;

    /// <summary>The next item that will start (null when the queue is empty).</summary>
    public ResourceType? HeadItem => queue.Count > 0 ? queue[0] : (ResourceType?)null;

    /// <summary>0..1 progress of the running item (0 when idle).</summary>
    public float Progress01 => running && duration > 0f ? Mathf.Clamp01(timer / duration) : 0f;

    /// <summary>True while an item is being made.</summary>
    public bool IsBatchRunning => running;

    /// <summary>Seconds left on the running item (0 when idle).</summary>
    public float SecondsLeft => running ? Mathf.Max(0f, duration - timer) : 0f;

    /// <summary>True when the line is idle because the head item's Fresh Cut is not in stock.</summary>
    public bool WaitingForInput => !running && queue.Count > 0 && MissingForHead > 0;

    /// <summary>Fresh Cut still missing to start the head item (0 when it can start or nothing is queued).</summary>
    public int MissingForHead
    {
        get
        {
            if (running || queue.Count == 0) return 0;
            int have = Services.Resources != null ? Services.Resources.Get(ResourceType.Meat) : 0;
            return Mathf.Max(0, CostOf(queue[0]) - have);
        }
    }

    /// <summary>Fresh Cut all queued (not started) items will still need.</summary>
    public int FreshCutNeededForQueue
    {
        get { int n = 0; foreach (ResourceType t in queue) n += CostOf(t); return n; }
    }

    public bool HasOutputBelt => building != null && ConveyorNetwork.HasOutput(building);
    public bool HasInputBelt => building != null && ConveyorNetwork.HasInput(building);

    /// <summary>Processing while an item runs, otherwise AwaitingInput.</summary>
    public PlantState State => running ? PlantState.Processing : PlantState.AwaitingInput;

    /// <summary>The three processed products in panel order (Mince, Sausage, Steak).</summary>
    public static readonly ResourceType[] ProductOrder = { ResourceType.Mince, ResourceType.Sausage, ResourceType.Fillet };

    // ------------------------------------------------------------------ runtime

    private readonly List<ResourceType> queue = new List<ResourceType>();
    private bool running;
    private ResourceType runningItem = ResourceType.Mince;
    private ResourceType lastItem = ResourceType.Mince;
    private int runningPaid;            // Fresh Cut paid for the running item (refunded on demolish)
    private float timer, duration;
    private bool registered;
    private bool warnedNoResources;

    private Building building;
    private Camera cam;
    private AudioSource audioSource;
    private static int lastDebugFrame = -1;

    private float SpeedMultiplier
    {
        get
        {
            int level = building != null ? building.Level : 1;
            return 1f + Cfg.speedBonusPerLevel * Mathf.Max(0, level - 1);
        }
    }

    // ================================================================== lifecycle

    private void Start()
    {
        building = GetComponentInParent<Building>();

        // The placement ghost (BuildingPreview) instantiates the same model: stay inert there.
        if (building == null && GetComponentInParent<BuildingPreview>() != null)
        {
            enabled = false;
            return;
        }

        if (!registered) { all.Add(this); registered = true; }
        cam = Camera.main;
    }

    private void OnDestroy()
    {
        if (registered) { all.Remove(this); registered = false; }
        // Demolished mid-item: give that item's Fresh Cut back so nothing silently vanishes.
        if (running && runningPaid > 0 && Services.Resources != null && gameObject.scene.isLoaded)
            Services.Resources.Add(ResourceType.Meat, runningPaid);
        running = false;
        runningPaid = 0;
        queue.Clear();
    }

    private void Update()
    {
        HandleDebugKeys();
        Tick(Time.deltaTime);
    }

    private void RaiseChanged()
    {
        try { Changed?.Invoke(); }
        catch (Exception e) { Debug.LogException(e, this); }
    }

    // ================================================================== belts

    /// <summary>The Butchery takes no conveyors.</summary>
    public bool TryAcceptFromBelt(BeltItem item, ConveyorBelt from) => false;

    // ================================================================== production

    private void Tick(float dt)
    {
        if (!running)
        {
            if (queue.Count == 0 || !TryStartHead()) return;
        }

        timer += dt;
        if (timer >= duration) CompleteItem();
    }

    private bool TryStartHead()
    {
        IResources res = Services.Resources;
        if (res == null)
        {
            if (!warnedNoResources)
            {
                warnedNoResources = true;
                Debug.LogWarning("[ProcessingPlant] Services.Resources is null - the Butchery idles.", this);
            }
            return false;
        }

        ResourceType head = queue[0];
        int cost = CostOf(head);
        if (cost > 0)
        {
            if (res.Get(ResourceType.Meat) < cost) return false;
            // Silent: a waiting line must not shake the Fresh Cut counter every frame.
            bool spent = res is ResourceManager rm
                ? rm.TrySpendSilent(ResourceType.Meat, cost)
                : res.TrySpend(ResourceType.Meat, cost);
            if (!spent) return false;
        }

        queue.RemoveAt(0);
        running = true;
        runningItem = head;
        lastItem = head;
        runningPaid = cost;
        timer = 0f;
        duration = Mathf.Max(0.1f, SecondsFor(head));
        RaiseChanged();
        return true;
    }

    private void CompleteItem()
    {
        ResourceType product = runningItem;
        running = false;
        runningPaid = 0;
        timer = duration = 0f;

        if (Services.Resources != null) Services.Resources.Add(product, 1);
        SpawnPopup("+1 " + LPNames.ProductName(product));
        PlayClip(itemDoneClip);

        LPGameEvents.RaiseProductMade(product);
        try { ItemFinished?.Invoke(product); }
        catch (Exception e) { Debug.LogException(e, this); }
        RaiseChanged();
    }

    // ================================================================== debug

    private void HandleDebugKeys()
    {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        if (!enableDebugKeys) return;
        Keyboard kb = Keyboard.current;
        if (kb == null || !kb.ctrlKey.isPressed || !kb.altKey.isPressed) return;   // Ctrl+Alt: plain F3 is a speed key
        if (kb.f3Key.wasPressedThisFrame && lastDebugFrame != Time.frameCount && Services.Resources != null)
        {
            lastDebugFrame = Time.frameCount;   // only one Butchery handles it per frame
            Services.Resources.Add(ResourceType.Meat, debugMeatAmount);
            Debug.Log($"[ProcessingPlant] DEBUG +{debugMeatAmount} Fresh Cut.");
        }
        if (kb.f4Key.wasPressedThisFrame && running) timer = duration;
#endif
    }

    // ================================================================== feedback

    private void SpawnPopup(string text)
    {
        if (!isActiveAndEnabled) return;
        if (cam == null) cam = Camera.main;
        Vector3 basePos = building != null ? building.GetUIAnchorPosition() : transform.position;
        var go = new GameObject("ButcheryPopup");
        go.transform.position = basePos + popupOffset;
        var tmp = go.AddComponent<TextMeshPro>();
        tmp.text = text;
        tmp.fontSize = popupFontSize;
        tmp.alignment = TextAlignmentOptions.Center;
        tmp.textWrappingMode = TextWrappingModes.NoWrap;
        tmp.color = popupColor;
        tmp.outlineWidth = 0.2f;
        tmp.outlineColor = new Color32(20, 24, 32, 255);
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
}
