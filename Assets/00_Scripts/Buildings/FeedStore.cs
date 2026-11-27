using System;
using System.Collections;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

/// <summary>
/// T03 - Feed Store.
/// Lives on the Feed Store building's MODEL prefab. While the building is selected
/// (BuildingSelection.SelectedBuilding) a shop panel opens where the player buys
/// Filler Mix (cheap), Harvest Blend (standard) or GrowMax(TM) for money through
/// Services.Resources. Feed is bought in sacks; one sack adds <see cref="FeedOffer.sackSize"/>
/// units of the matching ResourceType (FeedCheap / FeedStandard / FeedGrowMax).
///
/// Input: click a card or press 1/2/3 to buy one sack, hold Shift to buy up to 5,
/// Esc / close button hides the panel. Prices follow a supplier adjustment per act
/// (part of the ratchet) and are always shown before buying.
///
/// No welfare values are shown or computed here: the store only sells feed.
/// </summary>
public class FeedStore : MonoBehaviour
{
    [Serializable]
    public class FeedOffer
    {
        public FeedType type = FeedType.Standard;
        [Tooltip("Brand name shown on the card.")]
        public string displayName = "Harvest Blend";
        [Tooltip("Card text in Marbles' voice. {them} becomes 'them' (Act 1), 'units' (Act 2), 'UNITS' (Act 3).")]
        [TextArea(2, 3)] public string description = "";
        [Tooltip("Base price of one sack in Act 1.")]
        [Min(0)] public int pricePerSack = 50;
        [Tooltip("Feed units one sack adds to the matching ResourceType.")]
        [Min(1)] public int sackSize = 10;
    }

    [Header("Offers (order = hotkeys 1, 2, 3)")]
    [SerializeField] private FeedOffer[] offers =
    {
        new FeedOffer
        {
            type = FeedType.Cheap, displayName = "Filler Mix", pricePerSack = 10, sackSize = 10,
            description = "Keeps {them} quiet and full. Sawdust content within regulatory tolerance."
        },
        new FeedOffer
        {
            type = FeedType.Standard, displayName = "Harvest Blend", pricePerSack = 70, sackSize = 10, // ECO: 40 -> 70 (sim_v4.py)
            description = "Balanced nutrition for balanced margins. The responsible choice, while it lasts."
        },
        new FeedOffer
        {
            type = FeedType.GrowMax, displayName = "GrowMax™", pricePerSack = 44, sackSize = 10, // ECO: 45 -> 51; FE2: 51 -> 40; BAL1: 40 -> 48 (sim_v5.py: manual / first-timer GrowMax lines were too safe); BAL3: 48 -> 44 ($51 in Act 2, $58 in Act 3): the first-timer's cash-starved Act 1 was the main reason it was almost never promoted; Act 3 x3.9 takes it back from the best lines (SIMP2: Q3 x4.6 with Fillet 10 s; SIMPB2: Fillet 9 s, plant growth 2.2)
            description = "Rapid weight gain. Mobility issues resolve themselves at harvest weight."
        },
    };

    [Header("Supplier ratchet")]
    [Tooltip("Price multiplier per act (index 0 = Act 1). Shown to the player as 'supplier adjustment'.")]
    [SerializeField] private float[] priceMultiplierByAct = { 1f, 1.15f, 1.3f };

    [Header("Bulk buying")]
    [Tooltip("Sacks bought with Shift held (buys as many as the budget allows, up to this number).")]
    [SerializeField, Min(1)] private int bulkSacks = 5;

    [Header("Marbles (footer line per act)")]
    [SerializeField] private string[] marblesLineByAct =
    {
        "Marbles says: \"A well-fed friend is a happy friend!\"",
        "Marbles says: \"Fed units are compliant units. Feed efficiently!\"",
        "MARBLES SAYS: \"FEED. THEM. FASTER. MARGINS ARE A FEELING.\"",
    };

    [Header("Feedback")]
    [SerializeField] private AudioClip purchaseClip;
    [SerializeField] private AudioClip deniedClip;
    [SerializeField, Range(0f, 1f)] private float sfxVolume = 0.8f;
    [Tooltip("Scale punch of the building model on a successful purchase.")]
    [SerializeField, Range(0f, 0.5f)] private float punchStrength = 0.12f;

    [Header("Isolation / debug")]
    [Tooltip("If Services.Resources is null, use a local stub budget so the store stays testable.")]
    [SerializeField] private bool useStubWhenNoResources = true;
    [SerializeField] private bool enableDebugKeys = false;
    [Tooltip("Debug: toggle this store's panel without selecting the building.")]
    [SerializeField] private Key debugToggleKey = Key.F3;
    [Tooltip("Debug: add money (to Services.Resources or the stub).")]
    [SerializeField] private Key debugMoneyKey = Key.F4;
    [SerializeField] private int debugMoneyAmount = 200;

    /// <summary>All stores in the scene; the first one answers the debug keys.</summary>
    private static readonly System.Collections.Generic.List<FeedStore> stores =
        new System.Collections.Generic.List<FeedStore>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => stores.Clear();

    private Building ownerBuilding;
    private BuildingSelection selection;
    private bool selectionSearched;
    private AudioSource audioSource;

    private bool openBySelection;   // the building is currently selected
    private bool openByDebug;       // forced open with the debug key / own click
    private bool dismissed;         // closed with Esc / X while still selected
    private bool runEnded;          // game over or promoted: store closed for good
    private Building lastSelected;

    private Vector3 baseScale;
    private Coroutine punchRoutine;

    /// <summary>All live (non-preview) stores.</summary>
    public static System.Collections.Generic.IReadOnlyList<FeedStore> All => stores;

    /// <summary>The store other UIs (pen panel "Buy feed" row) buy through, or null when none is built.</summary>
    public static FeedStore Primary => stores.Count > 0 ? stores[0] : null;

    /// <summary>Offer index selling this feed type, or -1.</summary>
    public int IndexOf(FeedType type)
    {
        for (int i = 0; i < offers.Length; i++)
            if (offers[i] != null && offers[i].type == type) return i;
        return -1;
    }

    /// <summary>Buys sacks of a feed type (pen panel API). Same rules and feedback as a card click.</summary>
    public PurchaseResult TryBuy(FeedType type, int sacks)
    {
        int index = IndexOf(type);
        return TryBuy(index, sacks);
    }

    private bool isPreview;

    public int OfferCount => offers.Length;
    public bool IsOpen => FeedStoreUI.Current == this;
    public bool UsingStub => Services.Resources == null && useStubWhenNoResources;

    public static int CurrentAct => Mathf.Clamp(GameState.Act, 1, 3);

    // ------------------------------------------------------------------ lifecycle

    private void Awake()
    {
        ownerBuilding = GetComponentInParent<Building>();
        baseScale = transform.localScale;
        isPreview = GetComponentInParent<BuildingPreview>(true) != null;
        if (isPreview) enabled = false;   // placement ghost: no shop, no registry
    }

    private void OnEnable()
    {
        if (isPreview) { enabled = false; return; }
        if (!stores.Contains(this)) stores.Add(this);
        GameEvents.GameOver += OnRunEnded;
        GameEvents.Promoted += OnRunEnded;
        GameEvents.CrisisStarted += OnCrisisStarted;
    }

    private void OnDisable()
    {
        stores.Remove(this);
        GameEvents.GameOver -= OnRunEnded;
        GameEvents.Promoted -= OnRunEnded;
        GameEvents.CrisisStarted -= OnCrisisStarted;
        FeedStoreUI.Hide(this);
        if (punchRoutine != null)
        {
            StopCoroutine(punchRoutine);
            punchRoutine = null;
            transform.localScale = baseScale;
        }
    }

    private void OnRunEnded(RunSummary _)
    {
        runEnded = true;
        FeedStoreUI.Hide(this);
    }

    // A crisis memo owns the digit keys. Close the shop when one fires so one key press can never
    // pick a crisis option AND buy feed at the same time.
    private void OnCrisisStarted(CrisisInfo _)
    {
        if (IsOpen) Dismiss();
        lastBlockedFrame = Time.frameCount;
    }

    private int lastBlockedFrame = -10;

    /// <summary>True while a blocking modal (crisis memo, end screen) is open (a player pause does not block),
    /// or one was open on the previous frame (the key that closed it must not reach the shop).</summary>
    private bool InputBlocked
    {
        get
        {
            if (InputGate.BlockingModalOpen)
                lastBlockedFrame = Time.frameCount;
            return Time.frameCount - lastBlockedFrame <= 1;
        }
    }

    private void Update()
    {
        if (runEnded)
            return;

        if (stores.Count > 0 && stores[0] == this)
            FeedStandingOrder.Tick(this, Time.deltaTime);

        bool blocked = InputBlocked;
        if (!blocked)
            HandleDebugKeys();
        UpdateOpenState();

        if (IsOpen && !blocked)
            HandleShopKeys();
    }

    // ------------------------------------------------------------------ open / close

    private BuildingSelection Selection
    {
        get
        {
            if (selection == null && !selectionSearched)
            {
                selection = FindFirstObjectByType<BuildingSelection>();
                selectionSearched = true;
            }
            return selection;
        }
    }

    private void UpdateOpenState()
    {
        BuildingSelection sel = Selection;

        if (sel != null && ownerBuilding != null)
        {
            Building current = sel.SelectedBuilding;
            if (current != lastSelected)
            {
                // A fresh selection of this building re-opens the panel after Esc.
                if (current == ownerBuilding)
                    dismissed = false;
                // Selecting anything else (or nothing) closes a debug-opened panel too.
                else if (lastSelected == ownerBuilding || current != null)
                    openByDebug = false;
                lastSelected = current;
            }
            openBySelection = current == ownerBuilding;
        }
        else
        {
            // No selection system (isolated test): handle clicks on our own collider.
            HandleOwnClick();
            openBySelection = false;
        }

        bool shouldOpen = (openBySelection && !dismissed) || openByDebug;

        if (shouldOpen && !IsOpen)
            FeedStoreUI.Show(this);
        else if (!shouldOpen && IsOpen)
            FeedStoreUI.Hide(this);
    }

    private void HandleOwnClick()
    {
        Mouse mouse = Mouse.current;
        if (!CameraRig.WorldClickReleased(mouse))
            return;
        if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject())
            return;

        Camera cam = Camera.main;
        if (cam == null)
            return;

        Ray ray = cam.ScreenPointToRay(mouse.position.ReadValue());
        bool hitSelf = Physics.Raycast(ray, out RaycastHit hit, Mathf.Infinity,
                           Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
                       && hit.collider.transform.IsChildOf(transform);
        openByDebug = hitSelf;
        if (hitSelf)
            dismissed = false;
    }

    /// <summary>Called by the close button / Esc.</summary>
    public void Dismiss()
    {
        dismissed = true;
        openByDebug = false;
        FeedStoreUI.Hide(this);
    }

    private void HandleDebugKeys()
    {
        if (!enableDebugKeys || stores.Count == 0 || stores[0] != this)
            return;

        Keyboard kb = Keyboard.current;
        if (kb == null)
            return;
        // Ctrl+Alt: plain F3 is the 3x game-speed key.
        if (!(kb.leftCtrlKey.isPressed || kb.rightCtrlKey.isPressed) || !(kb.leftAltKey.isPressed || kb.rightAltKey.isPressed))
            return;

        if (debugToggleKey != Key.None && kb[debugToggleKey].wasPressedThisFrame)
        {
            openByDebug = !IsOpen;
            if (openByDebug)
                dismissed = false;
            else
                Dismiss();
        }

        if (debugMoneyKey != Key.None && kb[debugMoneyKey].wasPressedThisFrame)
        {
            IResources res = GetResources();
            if (res != null)
            {
                res.Add(ResourceType.Money, debugMoneyAmount);
                Debug.Log($"[FeedStore] Debug: +${debugMoneyAmount} (budget now ${res.Get(ResourceType.Money)})", this);
            }
        }
    }

    private void HandleShopKeys()
    {
        Keyboard kb = Keyboard.current;
        if (kb == null)
            return;

        if (kb.escapeKey.wasPressedThisFrame)
        {
            Dismiss();
            return;
        }

        if (kb.digit1Key.wasPressedThisFrame || kb.numpad1Key.wasPressedThisFrame) BuyFromInput(0);
        if (kb.digit2Key.wasPressedThisFrame || kb.numpad2Key.wasPressedThisFrame) BuyFromInput(1);
        if (kb.digit3Key.wasPressedThisFrame || kb.numpad3Key.wasPressedThisFrame) BuyFromInput(2);
    }

    // ------------------------------------------------------------------ data for the UI

    public FeedOffer GetOffer(int index) =>
        index >= 0 && index < offers.Length ? offers[index] : null;

    public float PriceMultiplier
    {
        get
        {
            if (priceMultiplierByAct == null || priceMultiplierByAct.Length == 0)
                return 1f;
            int i = Mathf.Clamp(CurrentAct - 1, 0, priceMultiplierByAct.Length - 1);
            return Mathf.Max(0f, priceMultiplierByAct[i]);
        }
    }

    public int GetSackPrice(int index)
    {
        FeedOffer offer = GetOffer(index);
        return offer == null ? 0 : Mathf.CeilToInt(offer.pricePerSack * PriceMultiplier);
    }

    public int BulkSacks => bulkSacks;

    public string GetDescription(int index)
    {
        FeedOffer offer = GetOffer(index);
        if (offer == null)
            return "";
        string them = CurrentAct switch { 1 => "them", 2 => "units", _ => "UNITS" };
        return offer.description.Replace("{them}", them);
    }

    public string MarblesLine
    {
        get
        {
            if (marblesLineByAct == null || marblesLineByAct.Length == 0)
                return "";
            return marblesLineByAct[Mathf.Clamp(CurrentAct - 1, 0, marblesLineByAct.Length - 1)];
        }
    }

    public static ResourceType ToResource(FeedType type) => type switch
    {
        FeedType.Cheap => ResourceType.FeedCheap,
        FeedType.GrowMax => ResourceType.FeedGrowMax,
        _ => ResourceType.FeedStandard,
    };

    /// <summary>Services.Resources, or the local stub when allowed. May return null.</summary>
    public IResources GetResources()
    {
        if (Services.Resources != null)
            return Services.Resources;
        return useStubWhenNoResources ? FeedStoreStubResources.Instance : null;
    }

    // ------------------------------------------------------------------ buying

    public enum PurchaseStatus { Bought, PartiallyBought, TooPoor, NoAccounts, InvalidOffer }

    public struct PurchaseResult
    {
        public PurchaseStatus Status;
        public int OfferIndex;
        public int Sacks;        // sacks actually bought
        public int Units;        // feed units added
        public int Spent;        // money spent
        public int Shortfall;    // money missing for one sack (TooPoor) or for the full bulk order
    }

    /// <summary>Fired after every purchase attempt (the UI listens to show feedback).</summary>
    public event Action<PurchaseResult> PurchaseAttempted;

    private void BuyFromInput(int index)
    {
        if (InputBlocked)
            return;
        Keyboard kb = Keyboard.current;
        bool bulk = kb != null && kb.shiftKey.isPressed;
        TryBuy(index, bulk ? bulkSacks : 1);
    }

    /// <summary>UI entry point (card click). Shift = bulk.</summary>
    public void OnCardClicked(int index) => BuyFromInput(index);

    /// <summary>
    /// Buys up to <paramref name="sacks"/> sacks. If the full amount is unaffordable,
    /// buys as many as the budget allows (at least one), otherwise reports the shortfall.
    /// </summary>
    public PurchaseResult TryBuy(int index, int sacks)
    {
        var result = new PurchaseResult { OfferIndex = index };
        FeedOffer offer = GetOffer(index);
        IResources res = GetResources();

        if (offer == null)
        {
            result.Status = PurchaseStatus.InvalidOffer;
            return Report(result);
        }
        if (res == null)
        {
            result.Status = PurchaseStatus.NoAccounts;
            return Report(result);
        }

        sacks = Mathf.Max(1, sacks);
        int price = GetSackPrice(index);
        int money = res.Get(ResourceType.Money);
        int affordable = price <= 0 ? sacks : Mathf.Min(sacks, money / price);

        if (affordable <= 0)
        {
            result.Status = PurchaseStatus.TooPoor;
            result.Shortfall = price - money;
            return Report(result);
        }

        int cost = affordable * price;
        if (!res.TrySpend(ResourceType.Money, cost))
        {
            // Budget changed underneath us (should not happen in one frame).
            result.Status = PurchaseStatus.TooPoor;
            result.Shortfall = Mathf.Max(1, cost - res.Get(ResourceType.Money));
            return Report(result);
        }

        res.Add(ToResource(offer.type), affordable * offer.sackSize);

        result.Status = affordable < sacks ? PurchaseStatus.PartiallyBought : PurchaseStatus.Bought;
        result.Sacks = affordable;
        result.Units = affordable * offer.sackSize;
        result.Spent = cost;
        result.Shortfall = affordable < sacks ? (sacks * price) - (cost + res.Get(ResourceType.Money)) : 0;
        return Report(result);
    }

    private PurchaseResult Report(PurchaseResult result)
    {
        bool ok = result.Status == PurchaseStatus.Bought || result.Status == PurchaseStatus.PartiallyBought;
        PlaySfx(ok ? purchaseClip : deniedClip);
        if (ok)
            Punch();
        PurchaseAttempted?.Invoke(result);
        return result;
    }

    // ------------------------------------------------------------------ juice

    private void PlaySfx(AudioClip clip)
    {
        if (clip == null)
            return;
        if (audioSource == null)
        {
            audioSource = gameObject.AddComponent<AudioSource>();
            audioSource.playOnAwake = false;
            audioSource.spatialBlend = 0f;
        }
        audioSource.PlayOneShot(clip, sfxVolume);
    }

    private void Punch()
    {
        if (punchStrength <= 0f || !isActiveAndEnabled)
            return;
        if (punchRoutine != null)
            StopCoroutine(punchRoutine);
        punchRoutine = StartCoroutine(PunchRoutine());
    }

    private IEnumerator PunchRoutine()
    {
        const float duration = 0.25f;
        float t = 0f;
        while (t < duration)
        {
            t += Time.unscaledDeltaTime;
            float k = Mathf.Sin(Mathf.Clamp01(t / duration) * Mathf.PI);
            transform.localScale = baseScale * (1f + punchStrength * k);
            yield return null;
        }
        transform.localScale = baseScale;
        punchRoutine = null;
    }
}
