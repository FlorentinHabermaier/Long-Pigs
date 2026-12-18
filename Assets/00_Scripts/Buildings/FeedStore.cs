using System;
using System.Collections;
using UnityEngine;

/// <summary>
/// Feed Store (UI 1.0, plan 2.4). Lives on the Feed Store building's MODEL. Sells the feeds marked "sold in store" in the
/// <see cref="FeedCatalog"/> (GameConfig.Feeds: names, sack prices, sack sizes, per-act price multiplier) for money through
/// Services.Resources. <see cref="TryBuy(FeedType,int)"/> buys n sacks (panel buttons 1x / 5x / 10x).
/// Feed is NEVER bought automatically: the player buys it in the Feed Store panel (<see cref="LPFeedStorePanel"/>);
/// pens then eat it from stock.
///
/// The store has no UI and no keys of its own: selection opens the panel through <see cref="LPPanelHost"/>.
/// </summary>
public class FeedStore : MonoBehaviour
{
    [Header("Feedback")]
    [SerializeField] private AudioClip purchaseClip;
    [SerializeField] private AudioClip deniedClip;
    [SerializeField, Range(0f, 1f)] private float sfxVolume = 0.8f;
    [Tooltip("Scale punch of the building model on a successful purchase.")]
    [SerializeField, Range(0f, 0.5f)] private float punchStrength = 0.12f;

    [Header("Isolation")]
    [Tooltip("If Services.Resources is null, use a local stub budget so the store stays testable.")]
    [SerializeField] private bool useStubWhenNoResources = true;

    /// <summary>All stores in the scene.</summary>
    private static readonly System.Collections.Generic.List<FeedStore> stores =
        new System.Collections.Generic.List<FeedStore>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => stores.Clear();

    private Building ownerBuilding;
    private AudioSource audioSource;
    private bool isPreview;
    private Vector3 baseScale;
    private Coroutine punchRoutine;

    /// <summary>All live (non-preview) stores.</summary>
    public static System.Collections.Generic.IReadOnlyList<FeedStore> All => stores;

    /// <summary>The store other UIs buy through, or null when none is built.</summary>
    public static FeedStore Primary => stores.Count > 0 ? stores[0] : null;

    /// <summary>The building this store belongs to.</summary>
    public Building OwnerBuilding => ownerBuilding;

    /// <summary>True while the UI 1.0 building panel shows this store.</summary>
    public bool IsOpen => ownerBuilding != null && LPUI.OpenPanelBuilding == ownerBuilding;

    public bool UsingStub => Services.Resources == null && useStubWhenNoResources;

    public static int CurrentAct => Mathf.Clamp(GameState.Act, 1, 3);

    private static FeedCatalog Catalog => GameConfig.Instance.Feeds;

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
    }

    private void OnDisable()
    {
        stores.Remove(this);
        if (punchRoutine != null)
        {
            StopCoroutine(punchRoutine);
            punchRoutine = null;
            transform.localScale = baseScale;
        }
    }

    // ------------------------------------------------------------------ data for the UI

    /// <summary>The store offer for a feed, or null when the feed is not sold (Filler).</summary>
    public static FeedDefinition GetOffer(FeedType type)
    {
        FeedDefinition d = Catalog.Get(type);
        return d.soldInStore ? d : null;
    }

    public static float PriceMultiplier => Mathf.Max(0f, Catalog.PriceMultiplier(CurrentAct));

    /// <summary>Price of one sack of a feed in the current act (0 when not sold).</summary>
    public int GetSackPrice(FeedType type)
    {
        FeedDefinition offer = GetOffer(type);
        return offer == null ? 0 : Mathf.CeilToInt(offer.pricePerSack * PriceMultiplier);
    }

    /// <summary>Price of ONE unit of a feed (what the panel shows: "$5"). 0 when the feed is not sold.</summary>
    public int UnitPrice(FeedType type)
    {
        FeedDefinition offer = GetOffer(type);
        if (offer == null) return 0;
        return Mathf.CeilToInt(GetSackPrice(type) / (float)Mathf.Max(1, offer.sackSize));
    }

    public string GetDescription(FeedType type)
    {
        FeedDefinition offer = GetOffer(type);
        return offer == null ? "" : offer.description;
    }

    public static ResourceType ToResource(FeedType type) => Catalog.Get(type).resource;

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
        public FeedType Feed;
        public int Sacks;        // sacks actually bought
        public int Units;        // feed units added
        public int Spent;        // money spent
        public int Shortfall;    // money missing for one sack (TooPoor) or for the full order
    }

    /// <summary>Fired after every purchase attempt (the UI and the tutorial listen).</summary>
    public event Action<PurchaseResult> PurchaseAttempted;

    /// <summary>
    /// Buys up to <paramref name="sacks"/> sacks of a feed (one sack = one unit by default). If the full amount is
    /// unaffordable, buys as many as the budget allows (at least one); with not even one affordable it reports the
    /// shortfall (the HUD shakes the coin counter and shows "NOT ENOUGH MONEY" through <see cref="ResourceManager.SpendFailed"/>).
    /// </summary>
    public PurchaseResult TryBuy(FeedType type, int sacks)
    {
        var result = new PurchaseResult { Feed = type };
        FeedDefinition offer = GetOffer(type);
        IResources res = GetResources();

        if (offer == null)
        {
            result.Status = PurchaseStatus.InvalidOffer;
            return Report(result, offer);
        }
        if (res == null)
        {
            result.Status = PurchaseStatus.NoAccounts;
            return Report(result, offer);
        }

        sacks = Mathf.Max(1, sacks);
        int price = GetSackPrice(type);
        int money = res.Get(ResourceType.Money);
        int affordable = price <= 0 ? sacks : Mathf.Min(sacks, money / price);

        if (affordable <= 0)
        {
            result.Status = PurchaseStatus.TooPoor;
            result.Shortfall = price - money;
            // Player action: the HUD (M1) owns the "NOT ENOUGH MONEY" feedback via SpendFailed.
            if (res is ResourceManager rm) rm.ReportShortfall(ResourceType.Money, Mathf.Max(1, result.Shortfall));
            return Report(result, offer);
        }

        int cost = affordable * price;
        if (!res.TrySpend(ResourceType.Money, cost))
        {
            // Budget changed underneath us (should not happen in one frame).
            result.Status = PurchaseStatus.TooPoor;
            result.Shortfall = Mathf.Max(1, cost - res.Get(ResourceType.Money));
            return Report(result, offer);
        }

        res.Add(offer.resource, affordable * offer.sackSize);

        result.Status = affordable < sacks ? PurchaseStatus.PartiallyBought : PurchaseStatus.Bought;
        result.Sacks = affordable;
        result.Units = affordable * offer.sackSize;
        result.Spent = cost;
        result.Shortfall = affordable < sacks ? (sacks * price) - (cost + res.Get(ResourceType.Money)) : 0;
        return Report(result, offer);
    }

    private PurchaseResult Report(PurchaseResult result, FeedDefinition offer)
    {
        bool ok = result.Status == PurchaseStatus.Bought || result.Status == PurchaseStatus.PartiallyBought;
        PlaySfx(ok ? purchaseClip : deniedClip);
        if (ok)
            Punch();
        try { PurchaseAttempted?.Invoke(result); }
        catch (Exception e) { Debug.LogException(e, this); }
        if (ok && offer != null)
            LPGameEvents.RaiseFeedBought(offer.feedType, result.Units, result.Spent);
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
