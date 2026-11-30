using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Generates and tracks purchase orders. There are always (up to) two order slots:
/// when a slot frees up, a new offer arrives after a short, visible delay.
/// Flow per order: Offered (decline window) -> (Decline | Accept | window ends = accepted) -> Accepted -> (Deliver until complete | Missed).
/// One clock per order, running from arrival (rule 3). With no declines left, offers arrive accepted (rule 4).
/// Amounts scale with GameState.TargetMultiplier (the ratchet); pay per unit does not keep up.
/// Talks to the rest of the game only via GameTypes.cs (Services.Resources, GameState, GameEvents).
/// </summary>
public class OrderManager : MonoBehaviour
{
    public static OrderManager Instance { get; private set; }

    [Serializable]
    public class ProductSpec
    {
        public ResourceType product = ResourceType.Meat;
        [Min(1)] public int baseAmount = 4;
        [Min(1)] public int pricePerUnit = 25;
        [Tooltip("Spawn weight in act 1 / 2 / 3. 0 = not ordered in that act.")]
        public Vector3 actWeights = new Vector3(1f, 1f, 1f);
    }

    [Header("Slots & timing (seconds)")]
    [SerializeField, Range(1, 4)] private int slotCount = 2;
    [SerializeField] private float firstOrderDelay = 12f;
    [Tooltip("Delay between the first and second order of a run, so the player learns one order before juggling two.")]
    [SerializeField] private float initialStagger = 40f;
    [Tooltip("Seconds until a freed slot gets its next offer (same after completion, decline and miss).")]
    [SerializeField] private float refillDelay = 8f;
    [Tooltip("Decline window: an offer not declined within this many seconds is accepted (rule 3). Its delivery clock runs from arrival either way.")]
    [SerializeField] private float offerWindow = 25f;
    [Tooltip("Time to deliver per act 1 / 2 / 3, counted from the order's arrival (rule 3).")]
    [SerializeField] private Vector3 deadlinePerAct = new Vector3(180f, 165f, 115f); // FIX3: Act 3 110 -> 115 s so the worst two-plant pair (~99 s) keeps ~6 s slack instead of ~1 s (dearer 2nd plant compensates, GameBootstrap.PlantCostGrowthPerPlant). Older: Act 3 squeezes (ratchet). FE2: 100 -> 115; BAL1: 115 -> 110 with x3.8; BAL3: Act 2 150 -> 165 s (first-timers restock the whole farm at the start of Act 2; new units need ~2.5 min to market weight). SIMPB2 (x4.6, Fillet 9 s): every single Q3 order fits two belt-fed plants (largest Fillet 11 = 50 s); the extreme pair Fillet 11 + Sausage 32 needs ~99 s on two plants (split work) against 100-120 s, a typical pair (Fillet 10 + Sausage 28) ~90 s. A shorter deadline would break that, so the deadline stays
    [Tooltip("Extra time for the first order of a run that has a deadline (the mandatory first order has none), so the player can learn the loop.")]
    [SerializeField] private float firstOrderBonusTime = 90f;
    [Tooltip("Decline window of the first timed offer (the opening screen is busy with greetings and the tutorial). " +
             "The mandatory first contract itself has no timer at all.")]
    [SerializeField] private float firstOfferWindow = 45f;
    [Header("Mandatory first contract (predefined, no timer)")]
    [SerializeField] private string firstContractClient = "Sunny Acres Staff Canteen";
    [SerializeField] private string firstContractMemo = "Our own team gets the first taste. Make us proud!";
    [SerializeField] private ResourceType firstContractProduct = ResourceType.Meat;
    [SerializeField, Min(1)] private int firstContractAmount = 4;
    [SerializeField, Min(5)] private int firstContractReward = 160;
    [Tooltip("+/- fraction of random variation on amount and deadline.")]
    [SerializeField, Range(0f, 0.5f)] private float variation = 0.15f;

    [Header("Ratchet (rule 5: the one screw, announced in the act memo)")]
    [Tooltip("Pay per unit is multiplied by this per act 1 / 2 / 3 (margin compression).")]
    [SerializeField] private Vector3 payFactorPerAct = new Vector3(1f, 0.85f, 0.7f);
    [Tooltip("Declines allowed per act 1 / 2 / 3 (rule 4). Refilled when a new act starts. With none left, offers arrive accepted.")]
    [SerializeField] private Vector3 declineQuotaPerAct = new Vector3(3f, 2f, 0f);
    [Tooltip("The first N offers of a run are always the simplest product (Fresh Cuts), so the loop is learnable.")]
    [SerializeField, Min(0)] private int tutorialMeatOffers = 2;
    [Tooltip("How many offers at the start of a run show the 'Paid on completion' stakes hint instead of a memo.")]
    [SerializeField, Min(0)] private int stakesHintOffers = 2;
    [Tooltip("Shown as strikes in the UI. The actual game over is handled by the run manager.")]
    [SerializeField, Min(1)] private int strikeLimit = 3;

    [Header("Products")]
    [SerializeField] private List<ProductSpec> products = new List<ProductSpec>
    {
        // Per Meat used (plant recipes Mince 1->2, Sausage 2->3, Fillet 3->1): Meat $40, Mince $48, Sausage $51, Fillet $53.
        // Processed goods always earn more per Meat, so the plant pays for itself. Values from sim_runtime.py.
        new ProductSpec { product = ResourceType.Meat,    baseAmount = 4, pricePerUnit = 40,  actWeights = new Vector3(3f, 1f, 1f) },
        new ProductSpec { product = ResourceType.Mince,   baseAmount = 6, pricePerUnit = 24,  actWeights = new Vector3(1f, 2f, 2f) },
        new ProductSpec { product = ResourceType.Sausage, baseAmount = 6, pricePerUnit = 34,  actWeights = new Vector3(0f, 2f, 2f) },
        new ProductSpec { product = ResourceType.Fillet,  baseAmount = 2, pricePerUnit = 160, actWeights = new Vector3(0f, 1f, 3f) },
    };

    [Header("Debug (isolated testing)")]
    [SerializeField] private bool debugKeys = false;
    [SerializeField] private Key debugSpawnOfferKey = Key.F5;
    [SerializeField] private Key debugStockKey = Key.F6;
    [SerializeField] private Key debugNextActKey = Key.F7;
    [SerializeField] private Key debugFastForwardKey = Key.F8;
    [Tooltip("If Services.Resources is null, use a local stub inventory so orders can be tested alone.")]
    [SerializeField] private bool useStubResourcesIfMissing = true;

    // ---- public read API -------------------------------------------------

    /// <summary>Open orders (offered or accepted), at most slotCount.</summary>
    public IReadOnlyList<Order> Orders => orders;
    public int SlotCount => slotCount;
    /// <summary>Seconds until the next offer arrives in a free slot (0 if none pending).</summary>
    public float NextOfferIn => pendingRefills.Count > 0 ? Mathf.Max(0f, pendingRefills[0]) : 0f;
    public int FreeSlotsPending => pendingRefills.Count;
    /// <summary>Seconds until the n-th pending refill (sorted, earliest first); -1 if none.</summary>
    public float RefillIn(int index) => index >= 0 && index < pendingRefills.Count ? Mathf.Max(0f, pendingRefills[index]) : -1f;
    public int MissedCount { get; private set; }
    public int CompletedCount { get; private set; }
    public int StrikeLimit => strikeLimit;
    public bool Running { get; private set; } = true;
    /// <summary>False once time is up or the run ended: no new offers will arrive.</summary>
    public bool AcceptingOrders => spawning;
    /// <summary>Declines left in the current act; -1 = unlimited.</summary>
    public int DeclinesRemaining => declinesLeft;

    /// <summary>
    /// Meat still owed to ACCEPTED Fresh Cuts orders. Processing plants never consume it, so the Meat for a Fresh Cuts
    /// order does not quietly turn into Mince. FE2: offers on the table no longer reserve (14-18 Meat sat idle for an
    /// offer while a processed order missed).
    /// </summary>
    public int ReservedMeat
    {
        get
        {
            int sum = 0;
            foreach (var o in orders)
                if (o.State == OrderState.Accepted && o.Product == ResourceType.Meat)
                    sum += o.Remaining;
            return sum;
        }
    }

    /// <summary>
    /// Rule 6: in Q1 Corporate only orders what the farm can make (Fresh Cuts, processed goods once a plant exists);
    /// from Q2 on it orders every product, plant or not.
    /// </summary>
    public static bool HasProducer(ResourceType product) =>
        product == ResourceType.Meat || ProcessingPlant.AnyExists || GameState.Act >= 2;

    /// <summary>Base deadline (seconds) of an order in the given act (before variation and bonuses).</summary>
    public float BaseDeadline(int act) => ActValue(deadlinePerAct, Mathf.Clamp(act, 1, 3));
    /// <summary>Declines allowed in the given act (rule 4).</summary>
    public int DeclineQuota(int act) => QuotaFor(act);
    /// <summary>Pay-per-unit factor of the given act (rule 5).</summary>
    public float PayFactor(int act) => ActValue(payFactorPerAct, Mathf.Clamp(act, 1, 3));
    /// <summary>Decline window of a regular offer in seconds (rule 3).</summary>
    public float DeclineWindow => offerWindow;
    /// <summary>Client of the mandatory first contract (rule 8).</summary>
    public string FirstContractClient => firstContractClient;
    /// <summary>Share of the order price a surplus unit earns at a Shipping Dock (rule 7).</summary>
    public float SpotShare => spotPriceFactor;

    /// <summary>True for products that need a Processing Plant (everything except Fresh Cuts).</summary>
    public static bool IsProcessed(ResourceType product) =>
        product == ResourceType.Mince || product == ResourceType.Sausage || product == ResourceType.Fillet;

    /// <summary>True if a Decline click on this offer would go through right now.</summary>
    public bool DeclineAllowed(Order order) =>
        order != null && order.State == OrderState.Offered && !order.Mandatory && declinesLeft != 0;

    /// <summary>Any list / state change (new, accepted, declined, completed, missed, partial delivery).</summary>
    public event Action Changed;
    /// <summary>Single-order feedback hooks for UI / audio.</summary>
    public event Action<Order> OrderArrived, OrderAccepted, OrderDeclined, OrderDelivered, OrderFulfilled, OrderFailed;
    /// <summary>Player clicked Decline but declining is not possible (tier / quota).</summary>
    public event Action<Order> DeclineRefused;
    /// <summary>Short status line for a toast (e.g. "Order fulfilled. +$240").</summary>
    public event Action<string, bool> Notice; // message, isBad

    // ---- internals --------------------------------------------------------

    private readonly List<Order> orders = new List<Order>();
    private readonly List<float> pendingRefills = new List<float>(); // countdowns, one per free slot
    private int nextId = 1;
    private bool firstOrderGiven;
    private bool firstTimedGiven;   // F08: the first offer WITH a deadline gets the learning help (bonus time, long window)
    private int timedOffersSpawned; // F08: stakes hint goes to the first timed offers (the mandatory one has no deadline)
    private bool spawning = true;   // false once time is up (act 4) or the run ended
    private StubResources stub;
    private int declinesLeft = -1;      // -1 = unlimited
    private int offersSpawned;

    private static readonly string[][] ClientsPerAct =
    {
        new[] { "Happy Table Diners", "Golden Years Catering", "Little Sprouts School Lunch", "Corner Butcher Co.", "Sunday Roast Club" },
        new[] { "MegaMart Regional", "QuickBite Franchise #12", "Hospital Food Services", "Military Supply Contract", "Budget Burger Inc." },
        new[] { "EXPORT - Bulk Lot", "MegaMart National", "Sunny Acres Gala (Board)", "QuickBite Group (All)", "Undisclosed Buyer" },
    };

    private static readonly string[][] MemosPerAct =
    {
        new[] { "Fresh from our family to theirs!", "From our pasture to your plate!", "A happy farm makes happy food!", "Lovingly raised, gently processed!" },
        new[] { "Units required. Smile while you process!", "Volume is love. Corporate loves volume.", "Quality assurance pre-approved.", "Shrinkage is not an excuse." },
        new[] { "NEEDED YESTERDAY.", "Corporate has already promised this.", "Targets are not suggestions.", "Do not think. Deliver." },
    };

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(this);
            return;
        }
        Instance = this;
    }

    private void OnEnable()
    {
        GameEvents.ActChanged += HandleActChanged;
        GameEvents.GameOver += HandleRunEnded;
        GameEvents.Promoted += HandleRunEnded;
    }

    private void OnDisable()
    {
        GameEvents.ActChanged -= HandleActChanged;
        GameEvents.GameOver -= HandleRunEnded;
        GameEvents.Promoted -= HandleRunEnded;
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    private void Start()
    {
        // Fill both slots, staggered so the player reads one order at a time.
        for (int i = 0; i < slotCount; i++)
            pendingRefills.Add(firstOrderDelay + i * initialStagger);
        declinesLeft = QuotaFor(GameState.Act);
    }

    private int QuotaFor(int act)
    {
        float q = ActValue(declineQuotaPerAct, Mathf.Clamp(act, 1, 3));
        return q < 0f ? -1 : Mathf.RoundToInt(q);
    }

    private void Update()
    {
        if (debugKeys && (Application.isEditor || Debug.isDebugBuild)) HandleDebugKeys();
        if (!Running) return;
        Tick(Time.deltaTime);
    }

    private void Tick(float dt)
    {
        bool changed = false;

        // Safety net: every free slot always has a visible refill countdown.
        while (spawning && SlotsUsed + pendingRefills.Count < slotCount)
            pendingRefills.Add(refillDelay);

        // Refill free slots.
        for (int i = pendingRefills.Count - 1; i >= 0; i--)
        {
            pendingRefills[i] -= dt;
            if (pendingRefills[i] <= 0f && SlotsUsed < slotCount)
            {
                pendingRefills.RemoveAt(i);
                SpawnOffer();
                changed = true;
            }
        }
        pendingRefills.Sort();

        // Rule 3: one clock per order, running from arrival (offered and accepted alike). The decline window runs
        // beside it; when it ends, the order is the player's. Iterate backwards: closed orders are removed.
        for (int i = orders.Count - 1; i >= 0; i--)
        {
            Order o = orders[i];
            // The predefined first contract has no timer at all: it never runs out and is never closed by Corporate.
            // From Act 2 on it no longer takes an order slot (SlotsUsed), so leaving it open cannot slow down the ratchet.
            if (o.Mandatory) continue;
            if (o.State != OrderState.Offered && o.State != OrderState.Accepted) continue;
            o.TimeLeft -= dt;
            if (o.State == OrderState.Offered)
            {
                o.OfferTimeLeft -= dt;
                if (o.OfferTimeLeft <= 0f)
                {
                    Accept(o);
                    RaiseNotice($"Not declined in time: \"{o.Client}\" is yours. {Order.FormatTime(o.TimeLeft)} left.", true);
                    changed = true;
                }
            }
            // An offer cannot run out inside its window (shortest deadline ~100 s > 45 s window); the guard keeps it safe.
            if (o.TimeLeft <= 0f)
            {
                if (o.State == OrderState.Offered) Accept(o);
                Miss(o);
                changed = true;
            }
        }

        if (changed) Changed?.Invoke();
    }

    // ---- player actions ----------------------------------------------------

    /// <summary>Takes the order on. The clock already runs since arrival, so accepting changes no time - it only
    /// lets docks and plants work for the order at once.</summary>
    public bool Accept(Order order)
    {
        if (order == null || order.State != OrderState.Offered) return false;
        order.State = OrderState.Accepted;
        if (order.Mandatory) order.TimeLeft = Order.NoDeadline;
        OrderAccepted?.Invoke(order);
        Changed?.Invoke();
        return true;
    }

    public bool Decline(Order order)
    {
        if (order == null || order.State != OrderState.Offered) return false;
        if (order.Mandatory)
        {
            RaiseNotice("Your first contract cannot be declined.", true);
            DeclineRefused?.Invoke(order);
            return false;
        }
        if (declinesLeft == 0)
        {
            RaiseNotice("No declines left this quarter.", true);
            DeclineRefused?.Invoke(order);
            return false;
        }
        if (declinesLeft > 0) declinesLeft--;
        CloseOrder(order, OrderState.Declined);
        OrderDeclined?.Invoke(order);
        if (declinesLeft == 0) AcceptOpenOffers();
        RaiseNotice(declinesLeft == 0 ? "Declined. No declines left this quarter." : $"Declined. Declines left this quarter: {declinesLeft}.", false);
        Changed?.Invoke();
        return true;
    }

    /// <summary>How many units of this order's product are in stock right now.</summary>
    public int Stock(ResourceType product)
    {
        IResources res = Res;
        return res != null ? res.Get(product) : 0;
    }

    /// <summary>Units a Deliver click would hand over right now.</summary>
    public int Deliverable(Order order)
    {
        if (order == null || order.State != OrderState.Accepted) return 0;
        return Mathf.Min(order.Remaining, Stock(order.Product));
    }

    /// <summary>
    /// Delivers as many units as are in stock (partial delivery allowed).
    /// Reward is paid when the order is complete. Returns units delivered.
    /// </summary>
    public int TryDeliver(Order order)
    {
        IResources res = Res;
        int units = Deliverable(order);
        if (res == null || units <= 0)
        {
            if (order != null && order.State == OrderState.Accepted)
                RaiseNotice($"No {Order.ProductName(order.Product)} in stock.", true);
            return 0;
        }
        if (!res.TrySpend(order.Product, units)) return 0;
        ApplyDelivery(order, units, null);
        return units;
    }

    /// <summary>
    /// Delivers goods that are NOT in farm stock (e.g. crates in a Shipping Dock's loading bay) to an accepted order.
    /// Hands over at most the order's remaining amount; returns the units taken (the caller removes them from its
    /// own store). Completion pays the reward exactly like a Deliver click.
    /// </summary>
    public int DeliverFrom(Order order, int available, string source = null)
    {
        if (order == null || order.State != OrderState.Accepted || !Running) return 0;
        int units = Mathf.Min(order.Remaining, Mathf.Max(0, available));
        if (units <= 0) return 0;
        ApplyDelivery(order, units, source);
        return units;
    }

    private void ApplyDelivery(Order order, int units, string source)
    {
        IResources res = Res;
        order.Delivered += units;
        OrderDelivered?.Invoke(order);

        if (order.Remaining <= 0)
        {
            if (res != null) res.Add(ResourceType.Money, order.Reward);
            CompletedCount++;
            CloseOrder(order, OrderState.Completed);
            OrderFulfilled?.Invoke(order);
            RaiseNotice($"Order fulfilled. +${order.Reward}", false);
            GameEvents.OrderCompleted?.Invoke();
        }
        else if (string.IsNullOrEmpty(source))
        {
            // Automated partial deliveries (dock crates) show in the world instead of flooding the toast line.
            RaiseNotice($"Delivered {units} {Order.ProductName(order.Product)}. {order.Remaining} to go.", false);
        }

        Changed?.Invoke();
    }

    // ---- automation queries (Shipping Dock, Processing Plant "follow open orders") -----------------

    /// <summary>The accepted order of this product with units still owed and the least time left, or null.</summary>
    public Order EarliestOpenOrder(ResourceType product)
    {
        Order best = null;
        foreach (var o in orders)
        {
            if (o.State != OrderState.Accepted || o.Product != product || o.Remaining <= 0) continue;
            if (best == null || o.TimeLeft < best.TimeLeft) best = o;
        }
        return best;
    }

    /// <summary>True when an accepted (or, with <paramref name="includeOffered"/>, offered) order still wants this product.</summary>
    public bool HasOpenOrderFor(ResourceType product, bool includeOffered)
    {
        foreach (var o in orders)
        {
            if (o.Product != product || o.Remaining <= 0) continue;
            if (o.State == OrderState.Accepted || (includeOffered && o.State == OrderState.Offered)) return true;
        }
        return false;
    }

    /// <summary>Units still owed to accepted orders of this product (offered ones too if asked).</summary>
    public int OpenDemand(ResourceType product, bool includeOffered)
    {
        int sum = 0;
        foreach (var o in orders)
        {
            if (o.Product != product) continue;
            if (o.State == OrderState.Accepted || (includeOffered && o.State == OrderState.Offered)) sum += o.Remaining;
        }
        return sum;
    }

    [Header("Spot market (Shipping Dock surplus)")]
    [Tooltip("Surplus sold at the dock earns this share of the act's order price per unit.")]
    [SerializeField, Range(0f, 1f)] private float spotPriceFactor = AutomationBalance.SpotPriceFactor;

    /// <summary>What one surplus unit earns at a Shipping Dock right now (order price x pay factor of the act x spot share).</summary>
    public int SpotPricePerUnit(ResourceType product)
    {
        ProductSpec spec = FindSpec(product);
        if (spec == null) return 0;
        float pay = ActValue(payFactorPerAct, Mathf.Clamp(GameState.Act, 1, 3));
        return Mathf.Max(1, Mathf.FloorToInt(spec.pricePerUnit * pay * spotPriceFactor));
    }

    /// <summary>Order price per unit before the act's pay factor (UI: "spot $x of $y").</summary>
    public int BasePricePerUnit(ResourceType product)
    {
        ProductSpec spec = FindSpec(product);
        return spec != null ? spec.pricePerUnit : 0;
    }

    // ---- generation ----------------------------------------------------------

    private void SpawnOffer()
    {
        if (!spawning) return;
        int act = Mathf.Clamp(GameState.Act, 1, 3);
        bool first = !firstOrderGiven;
        bool firstTimed = !first && !firstTimedGiven;   // F08: the first order that can actually be missed
        // The first offers of a run are always the simplest product, so the loop is learnable.
        bool tutorial = offersSpawned < tutorialMeatOffers;
        ProductSpec spec = tutorial ? (FindSpec(ResourceType.Meat) ?? PickProduct(act)) : PickProduct(act);
        if (spec == null) return;
        firstOrderGiven = true;
        if (!first) firstTimedGiven = true;

        float mult = Mathf.Max(0.1f, GameState.TargetMultiplier);
        float vary = 1f + UnityEngine.Random.Range(-variation, variation);

        int amount = Mathf.Max(1, Mathf.CeilToInt(spec.baseAmount * mult * vary));
        if (first) amount = Mathf.Max(1, Mathf.Min(amount, spec.baseAmount)); // never scale the tutorial order

        float payFactor = ActValue(payFactorPerAct, act);
        int reward = Mathf.Max(5, Mathf.RoundToInt(amount * spec.pricePerUnit * payFactor / 5f) * 5);
        // F08: the stakes line ("miss the deadline = strike") only makes sense on orders that have a deadline.
        bool stakesHint = !first && timedOffersSpawned < stakesHintOffers;
        if (!first) timedOffersSpawned++;
        offersSpawned++;

        float deadline = ActValue(deadlinePerAct, act) * (1f + UnityEngine.Random.Range(-variation, variation) * 0.5f);
        if (firstTimed) deadline += firstOrderBonusTime;
        deadline = Mathf.Round(deadline / 5f) * 5f;

        string[] clients = ClientsPerAct[act - 1];
        string[] memos = MemosPerAct[act - 1];
        // Rule 3: the decline window (longer for the first timed offer, a learning aid). Rule 4: with no declines left
        // the order arrives already accepted - there is nothing to answer.
        float window = firstTimed ? Mathf.Max(offerWindow, firstOfferWindow) : offerWindow;
        bool arrivesAccepted = !first && declinesLeft == 0;

        if (first)
        {
            // Predefined first contract: always the same client, product, amount and pay, no timer, no decline.
            spec = FindSpec(firstContractProduct) ?? spec;
            amount = firstContractAmount;
            reward = firstContractReward;
        }

        var order = new Order
        {
            Id = nextId++,
            Client = first ? firstContractClient : clients[UnityEngine.Random.Range(0, clients.Length)],
            Memo = first ? firstContractMemo : memos[UnityEngine.Random.Range(0, memos.Length)],
            Product = spec.product,
            Amount = amount,
            Reward = reward,
            Deadline = first ? Order.NoDeadline : deadline,
            TimeLeft = first ? Order.NoDeadline : deadline,   // rule 3: the clock starts on arrival
            OfferWindow = first || arrivesAccepted ? 0f : window,
            OfferTimeLeft = first || arrivesAccepted ? 0f : window,
            ShowStakesHint = stakesHint,
            Mandatory = first,
            State = arrivesAccepted ? OrderState.Accepted : OrderState.Offered,
        };

        orders.Add(order);
        OrderArrived?.Invoke(order);
        GameEvents.OrderReceived?.Invoke();
        if (arrivesAccepted)
        {
            OrderAccepted?.Invoke(order);
            RaiseNotice($"New order: {order.Client}. No declines left, it is yours.", true);
        }
    }

    private ProductSpec PickProduct(int act)
    {
        // Prefer a product not already on the board so the two slots ask for different things.
        float total = 0f;
        for (int pass = 0; pass < 2; pass++)
        {
            total = 0f;
            foreach (var p in products)
                total += Weight(p, act, pass == 0);
            if (total > 0f)
            {
                float r = UnityEngine.Random.value * total;
                foreach (var p in products)
                {
                    r -= Weight(p, act, pass == 0);
                    if (r <= 0f) return p;
                }
                return products[products.Count - 1];
            }
        }
        return FindSpec(ResourceType.Meat) ?? (products.Count > 0 ? products[0] : null);
    }

    private float Weight(ProductSpec p, int act, bool avoidDuplicates)
    {
        float w = Mathf.Max(0f, ActValue(p.actWeights, act));
        // Never order what the farm cannot make yet (no plant -> only Fresh Cuts).
        if (!HasProducer(p.product)) return 0f;
        if (avoidDuplicates)
            foreach (var o in orders)
                if (o.Product == p.product) return 0f;
        return w;
    }

    private ProductSpec FindSpec(ResourceType type)
    {
        foreach (var p in products) if (p.product == type) return p;
        return null;
    }

    private static float ActValue(Vector3 v, int act) => act <= 1 ? v.x : act == 2 ? v.y : v.z;

    // ---- closing ----------------------------------------------------------------

    private void Miss(Order o)
    {
        MissedCount++;
        CloseOrder(o, OrderState.Missed);
        OrderFailed?.Invoke(o);
        string lost = o.Delivered > 0 ? $" {o.Delivered} units written off." : "";
        RaiseNotice($"Contract breach: {o.Client}.{lost} Strike {MissedCount}/{strikeLimit}.", true);
        GameEvents.OrderMissed?.Invoke();
    }

    /// <summary>Order slots in use. The mandatory first contract counts only in Act 1 (it never expires, so it must not
    /// hold a slot for the rest of the run).</summary>
    private int SlotsUsed
    {
        get
        {
            int n = 0;
            foreach (var o in orders) if (!(o.Mandatory && GameState.Act >= 2)) n++;
            return n;
        }
    }

    private void CloseOrder(Order o, OrderState state)
    {
        o.State = state;
        orders.Remove(o);
        if (spawning && SlotsUsed + pendingRefills.Count < slotCount)
        {
            pendingRefills.Add(refillDelay);
            pendingRefills.Sort();
        }
    }

    private void RaiseNotice(string msg, bool bad) => Notice?.Invoke(msg, bad);

    /// <summary>Lets other Corporate systems (levies, mandates) use the order board's toast line.</summary>
    public void PostNotice(string msg, bool bad) => RaiseNotice(msg, bad);

    // ---- game events --------------------------------------------------------------

    private void HandleActChanged(int act)
    {
        if (act >= 4)
        {
            // Time is up: no new orders, open offers are withdrawn quietly.
            // Accepted orders keep counting down until the run manager ends the run.
            spawning = false;
            pendingRefills.Clear();
            for (int i = orders.Count - 1; i >= 0; i--)
                if (orders[i].State == OrderState.Offered)
                    CloseOrder(orders[i], OrderState.Declined);
            Changed?.Invoke();
            return;
        }
        declinesLeft = QuotaFor(act);
        // Rule 5: one notice with the same numbers as the act memo. The first contract stays open until delivered;
        // from Act 2 it simply stops taking a slot (SlotsUsed).
        if (act >= 2) RaiseNotice($"Q{act} targets in effect: {RatchetSummary(act, GameState.TargetMultiplier)}.", true);
        // Rule 4: with no declines left, offers still on the table are the player's.
        if (declinesLeft == 0) AcceptOpenOffers();
        Changed?.Invoke();
    }

    /// <summary>
    /// Rule 5 in numbers, shared by the act memo, the act-change notice and the help overlay:
    /// "order volume x1.5, deadlines 2:45, pay per unit -15%, 2 declines".
    /// </summary>
    public string RatchetSummary(int act, float multiplier)
    {
        act = Mathf.Clamp(act, 1, 3);
        int cut = Mathf.RoundToInt((1f - PayFactor(act)) * 100f);
        int q = QuotaFor(act);
        string declines = q < 0 ? "unlimited declines" : q == 0 ? "no declines: every order is yours" : q == 1 ? "1 decline" : $"{q} declines";
        string pay = cut > 0 ? $"pay per unit -{cut}%" : "full pay per unit";
        return $"order volume x{multiplier.ToString("0.0#", System.Globalization.CultureInfo.InvariantCulture)}, " +
               $"deadlines {Order.FormatTime(BaseDeadline(act))}, {pay}, {declines}";
    }

    /// <summary>Rule 4: once the quarter's declines are used up, every offer on the table is the player's.</summary>
    private void AcceptOpenOffers()
    {
        for (int i = orders.Count - 1; i >= 0; i--)
        {
            Order o = orders[i];
            if (o.State != OrderState.Offered || o.Mandatory) continue;
            Accept(o);
            o.OfferWindow = 0f; // card reads "no declines left" like an order that arrived accepted
            RaiseNotice($"No declines left: \"{o.Client}\" is yours. {Order.FormatTime(o.TimeLeft)} left.", true);
        }
    }

    private void HandleRunEnded(RunSummary _)
    {
        Running = false;
        spawning = false;
        pendingRefills.Clear();
        Changed?.Invoke();
    }

    // ---- resources (with stub fallback for isolated testing) ------------------------

    private IResources Res
    {
        get
        {
            if (Services.Resources != null) return Services.Resources;
            if (!useStubResourcesIfMissing) return null;
            if (stub == null)
            {
                stub = new StubResources();
                Debug.Log("OrderManager: Services.Resources is null, using a local stub inventory (F6 adds products).", this);
            }
            return stub;
        }
    }

    /// <summary>Fallback inventory used only while no real resource service exists.</summary>
    private class StubResources : IResources
    {
        private readonly Dictionary<ResourceType, int> values = new Dictionary<ResourceType, int>();
        public event Action Changed;
        public int Get(ResourceType type) => values.TryGetValue(type, out int v) ? v : 0;
        public void Add(ResourceType type, int amount)
        {
            values[type] = Mathf.Max(0, Get(type) + amount);
            Changed?.Invoke();
        }
        public bool TrySpend(ResourceType type, int amount)
        {
            if (amount < 0 || Get(type) < amount) return false;
            values[type] = Get(type) - amount;
            Changed?.Invoke();
            return true;
        }
    }

    // ---- debug ----------------------------------------------------------------

    private void HandleDebugKeys()
    {
        Keyboard kb = Keyboard.current;
        if (kb == null) return;

        if (Pressed(kb, debugSpawnOfferKey))
        {
            if (SlotsUsed < slotCount)
            {
                if (pendingRefills.Count > 0) pendingRefills.RemoveAt(0);
                SpawnOffer();
                Changed?.Invoke();
            }
            else Debug.Log("OrderManager debug: both slots are full.", this);
        }

        if (Pressed(kb, debugStockKey))
        {
            IResources res = Res;
            if (res != null)
            {
                foreach (var p in products) res.Add(p.product, 3);
                RaiseNotice("[Debug] +3 of every product.", false);
                Changed?.Invoke();
            }
        }

        if (Pressed(kb, debugNextActKey))
        {
            // Only simulates the act/ratchet locally when no real game clock exists.
            int next = GameState.Act >= 3 ? 1 : GameState.Act + 1;
            spawning = Running;
            GameState.Act = next;
            GameState.TargetMultiplier = next == 1 ? 1f : next == 2 ? 1.5f : 2.25f;
            HandleActChanged(next);
            Debug.Log($"OrderManager debug: act {next}, multiplier {GameState.TargetMultiplier}", this);
        }

        if (Pressed(kb, debugFastForwardKey) && Running)
            Tick(10f);
    }

    private static bool Pressed(Keyboard kb, Key key)
    {
        if (key == Key.None) return false;
        var control = kb[key];
        return control != null && control.wasPressedThisFrame;
    }
}
