using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Generates and tracks purchase orders (UI 1.0, plan 2.7). Up to SlotCount (1..2) order slots: when a slot frees up,
/// a new offer arrives after a short delay (unless OffersHeld).
/// Flow per order: Offered (accept window) -> (Decline | Accept | window runs out = withdrawn/Expired) -> Accepted ->
/// (TryShip when every line is ready | clock runs out = Missed, penalty).
/// One clock per order, running from arrival. Orders have 1-2 product lines; farm stock is allocated to accepted
/// orders every frame (most urgent first) and drives each line's "ready/needed". Shipping takes the whole order at once.
/// Amounts scale with GameState.TargetMultiplier (the ratchet); pay per unit does not keep up.
/// </summary>
public class OrderManager : MonoBehaviour
{
    public static OrderManager Instance { get; private set; }

    public const int MaxSlots = 2;

    // Balance lives in GameConfig: OrderBalanceConfig (timing, generation, penalties), RunScheduleConfig (per-act deadline,
    // pay factor, two-line chance), RunRulesConfig (slot count), ButcheryConfig (products, prices, act weights).
    [Header("Mandatory first contract (text)")]
    [SerializeField] private string firstContractClient = "Sunny Acres Staff Canteen";
    [SerializeField] private string firstContractMemo = "Our own team gets the first taste. Make us proud!";

    [Header("Debug (isolated testing)")]
    [SerializeField] private bool debugKeys = false;
    [SerializeField] private Key debugSpawnOfferKey = Key.F5;
    [SerializeField] private Key debugStockKey = Key.F6;
    [SerializeField] private Key debugNextActKey = Key.F7;
    [SerializeField] private Key debugFastForwardKey = Key.F8;
    [Tooltip("If Services.Resources is null, use a local stub inventory so orders can be tested alone.")]
    [SerializeField] private bool useStubResourcesIfMissing = true;

    private int slotCount = 2;
    private OrderBalanceConfig cfg;
    private RunScheduleConfig schedule;
    private ButcheryConfig butchery;

    private OrderBalanceConfig Cfg => cfg != null ? cfg : (cfg = GameConfig.Instance.OrderBalance);
    private RunScheduleConfig Schedule => schedule != null ? schedule : (schedule = GameConfig.Instance.RunSchedule);
    private ButcheryConfig Butchery => butchery != null ? butchery : (butchery = GameConfig.Instance.Butchery);
    private static readonly List<ProductDefinition> NoProducts = new List<ProductDefinition>();
    private List<ProductDefinition> Products => Butchery.products ?? NoProducts;

    // ---- public read API -------------------------------------------------

    /// <summary>Open orders (offered or accepted), at most SlotCount (+ the mandatory first contract from Act 2).</summary>
    public IReadOnlyList<Order> Orders => orders;
    public int SlotCount => slotCount;
    /// <summary>Seconds until the next offer arrives in a free slot (0 if none pending).</summary>
    public float NextOfferIn => pendingRefills.Count > 0 ? Mathf.Max(0f, pendingRefills[0]) : 0f;
    public int FreeSlotsPending => pendingRefills.Count;
    /// <summary>Seconds until the n-th pending refill (sorted, earliest first); -1 if none.</summary>
    public float RefillIn(int index) => index >= 0 && index < pendingRefills.Count ? Mathf.Max(0f, pendingRefills[index]) : -1f;
    public int MissedCount { get; private set; }
    public int CompletedCount { get; private set; }
    public bool Running { get; private set; } = true;
    /// <summary>False once time is up or the run ended: no new offers will arrive.</summary>
    public bool AcceptingOrders => spawning;

    /// <summary>
    /// While true no new offers arrive (refill countdowns keep running and fire at once when released).
    /// The tutorial (M4 RunFlow / TutorialDirector) sets it. Open orders are not touched.
    /// </summary>
    public bool OffersHeld
    {
        get => offersHeld;
        set
        {
            if (offersHeld == value) return;
            offersHeld = value;
            Changed?.Invoke();
        }
    }

    /// <summary>Order slots 1..2. Shrinking never removes an open order, it only stops refills. Tutorial = 1, afterwards 2.</summary>
    public void SetSlotCount(int n)
    {
        n = Mathf.Clamp(n, 1, MaxSlots);
        if (n == slotCount) return;
        slotCount = n;
        // Drop refill countdowns that no longer have a free slot (latest first); growing is handled by the Tick safety net.
        pendingRefills.Sort();
        while (pendingRefills.Count > 0 && SlotsUsed + pendingRefills.Count > slotCount)
            pendingRefills.RemoveAt(pendingRefills.Count - 1);
        while (spawning && SlotsUsed + pendingRefills.Count < slotCount)
            pendingRefills.Add(pendingRefills.Count == 0 ? Cfg.refillDelay : pendingRefills[pendingRefills.Count - 1] + Cfg.initialStagger * 0.5f);
        pendingRefills.Sort();
        Changed?.Invoke();
    }

    /// <summary>Fresh Cut allocated to / owed by ACCEPTED orders (processing must not eat it).</summary>
    public int ReservedMeat => OpenDemand(ResourceType.Meat, false);

    /// <summary>
    /// In Act 1 Corporate only orders what the farm can make (Fresh Cut, processed goods once a Butchery exists);
    /// from Act 2 on it orders every product.
    /// </summary>
    public static bool HasProducer(ResourceType product) =>
        product == ResourceType.Meat || ProcessingPlant.AnyExists || GameState.Act >= 2;

    /// <summary>Base deadline (seconds) of an order in the given act (before variation and bonuses).</summary>
    public float BaseDeadline(int act) => Schedule.Act(act)?.orderDeadlineSeconds ?? 180f;
    /// <summary>Pay-per-unit factor of the given act.</summary>
    public float PayFactor(int act) => Schedule.Act(act)?.orderPayFactor ?? 1f;
    /// <summary>Chance of a second product line in the given act.</summary>
    private float TwoLineChance(int act) => Schedule.Act(act)?.twoLineChance ?? 0f;
    /// <summary>Accept window of a regular offer in seconds.</summary>
    public float AcceptWindow => Cfg.offerWindow;
    /// <summary>Client of the mandatory first contract.</summary>
    public string FirstContractClient => firstContractClient;
    /// <summary>Share of the order price a surplus unit earns at a Dispatchery.</summary>
    public float SpotShare => GameConfig.Instance.Automation.spotPriceFactor;

    /// <summary>True for products that need a Butchery (everything except Fresh Cut).</summary>
    public static bool IsProcessed(ResourceType product) => GameConfig.Instance.Butchery.IsProcessed(product);

    /// <summary>True if a Decline click on this offer would go through right now (any non-mandatory offer).</summary>
    public bool DeclineAllowed(Order order) =>
        order != null && order.State == OrderState.Offered && !order.Mandatory;

    /// <summary>Accepted and every line has its full amount allocated from stock.</summary>
    public bool CanShip(Order o) => o != null && o.State == OrderState.Accepted && orders.Contains(o) && o.AllLinesReady;

    /// <summary>Penalty this order would cost if it is missed (OrderBalanceConfig.Penalty; mandatory orders cost nothing).</summary>
    public int PenaltyFor(Order o) => o == null || o.Mandatory ? 0 : Cfg.Penalty(o.Reward);

    /// <summary>Any list / state change (new, accepted, declined, expired, shipped, missed, slot count, hold).</summary>
    public event Action Changed;
    /// <summary>Some line's Ready value changed (stock moved). Cheap per-frame UI may ignore it and poll instead.</summary>
    public event Action ReadinessChanged;
    /// <summary>Single-order feedback hooks for UI / audio.</summary>
    public event Action<Order> OrderArrived, OrderAccepted, OrderDeclined, OrderFulfilled, OrderFailed;
    /// <summary>An offer was withdrawn because its accept window ran out (also LPGameEvents.OrderExpired).</summary>
    public event Action<Order> OrderExpired;

    // ---- internals --------------------------------------------------------

    private readonly List<Order> orders = new List<Order>();
    private readonly List<float> pendingRefills = new List<float>(); // countdowns, one per free slot
    private readonly List<Order> allocScratch = new List<Order>(4);
    private readonly int[] stockScratch = new int[16];
    private int nextId = 1;
    private bool firstOrderGiven;
    private bool firstTimedGiven;   // the first offer WITH a deadline gets the learning help (bonus time, long window)
    private bool spawning = true;   // false once time is up (act 4) or the run ended
    private bool offersHeld;
    private StubResources stub;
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
        cfg = GameConfig.Instance.OrderBalance;
        schedule = GameConfig.Instance.RunSchedule;
        butchery = GameConfig.Instance.Butchery;
        slotCount = Mathf.Clamp(GameConfig.Instance.RunRules.runOrderSlots, 1, MaxSlots);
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
        slotCount = Mathf.Clamp(slotCount, 1, MaxSlots);
        // Fill the slots, staggered so the player reads one order at a time.
        for (int i = 0; i < slotCount; i++)
            pendingRefills.Add(Cfg.firstOrderDelay + i * Cfg.initialStagger);
    }

    private void Update()
    {
        if (debugKeys && (Application.isEditor || Debug.isDebugBuild)) HandleDebugKeys();
        if (Running && (!Cfg.waitForRunStart || LPGameFlow.RunStarted)) Tick(Time.deltaTime);
        Allocate();
    }

    private void Tick(float dt)
    {
        bool changed = false;

        // Safety net: every free slot always has a refill countdown.
        while (spawning && SlotsUsed + pendingRefills.Count < slotCount)
            pendingRefills.Add(Cfg.refillDelay);

        // Refill free slots (countdowns keep running while OffersHeld; they fire once released).
        for (int i = pendingRefills.Count - 1; i >= 0; i--)
        {
            pendingRefills[i] -= dt;
            if (pendingRefills[i] <= 0f && !offersHeld && spawning && SlotsUsed < slotCount)
            {
                pendingRefills.RemoveAt(i);
                SpawnOffer();
                changed = true;
            }
        }
        pendingRefills.Sort();

        // One clock per order, running from arrival (offered and accepted alike). Iterate backwards: closed orders are removed.
        for (int i = orders.Count - 1; i >= 0; i--)
        {
            Order o = orders[i];
            // The predefined first contract has no timer at all: it never runs out and is never closed by Corporate.
            if (o.Mandatory) continue;
            if (!o.IsOpen) continue;
            o.TimeLeft -= dt;
            if (o.State == OrderState.Offered)
            {
                o.OfferTimeLeft -= dt;
                if (o.OfferTimeLeft <= 0f || o.TimeLeft <= 0f)
                {
                    Expire(o);
                    changed = true;
                }
                continue;
            }
            if (o.TimeLeft <= 0f)
            {
                Miss(o);
                changed = true;
            }
        }

        if (changed) Changed?.Invoke();
    }

    // ---- allocation ("ready/needed") -------------------------------------------

    /// <summary>
    /// Copies the stock of the four products and hands it to ACCEPTED orders, least time left first:
    /// line.Ready = min(line.Amount, stock left). Offers get no allocation.
    /// </summary>
    private void Allocate()
    {
        IResources res = Res;
        for (int i = 0; i < LPNames.Products.Length; i++)
        {
            ResourceType p = LPNames.Products[i];
            stockScratch[(int)p] = res != null ? Mathf.Max(0, res.Get(p)) : 0;
        }

        allocScratch.Clear();
        bool dirty = false;
        foreach (var o in orders)
        {
            if (o.State == OrderState.Accepted) { allocScratch.Add(o); continue; }
            foreach (var l in o.Lines)
                if (l.Ready != 0) { l.Ready = 0; dirty = true; }
        }
        if (allocScratch.Count > 1) allocScratch.Sort((a, b) => a.TimeLeft.CompareTo(b.TimeLeft));

        foreach (var o in allocScratch)
        {
            foreach (var l in o.Lines)
            {
                int idx = (int)l.Product;
                int have = idx >= 0 && idx < stockScratch.Length ? stockScratch[idx] : 0;
                int ready = Mathf.Min(l.Amount, have);
                if (idx >= 0 && idx < stockScratch.Length) stockScratch[idx] = have - ready;
                if (l.Ready != ready) { l.Ready = ready; dirty = true; }
            }
        }
        allocScratch.Clear();
        if (dirty) ReadinessChanged?.Invoke();
    }

    // ---- player actions ----------------------------------------------------

    /// <summary>Takes the offer on. The clock already runs since arrival; accepting allocates stock to it.</summary>
    public bool Accept(Order order)
    {
        if (order == null || order.State != OrderState.Offered) return false;
        order.State = OrderState.Accepted;
        order.OfferTimeLeft = 0f;
        if (order.Mandatory) order.TimeLeft = Order.NoDeadline;
        OrderAccepted?.Invoke(order);
        Allocate();
        Changed?.Invoke();
        return true;
    }

    /// <summary>Declines an offer (always allowed, except the mandatory first contract).</summary>
    public bool Decline(Order order)
    {
        if (!DeclineAllowed(order)) return false;
        CloseOrder(order, OrderState.Declined);
        OrderDeclined?.Invoke(order);
        Changed?.Invoke();
        return true;
    }

    /// <summary>
    /// Ships an accepted order whose lines are all ready: takes the goods from stock, pays the reward, closes it.
    /// Returns false (nothing happens) when it cannot ship; the board then shows "MISSING: ...".
    /// </summary>
    public bool TryShip(Order o)
    {
        if (!ShipInternal(o)) return false;
        LPUI.Banner(LPNames.MoneyDelta(o.Reward) + " SHIPPED", LPBannerKind.Good);
        Changed?.Invoke();
        return true;
    }

    /// <summary>Ships every order that can ship right now (most urgent first). Returns how many shipped. (V key)</summary>
    public int ShipAllReady()
    {
        Allocate();
        allocScratch.Clear();
        foreach (var o in orders) if (CanShip(o)) allocScratch.Add(o);
        if (allocScratch.Count == 0) return 0;
        var batch = new List<Order>(allocScratch);
        allocScratch.Clear();
        batch.Sort((a, b) => a.TimeLeft.CompareTo(b.TimeLeft));

        int shipped = 0, total = 0;
        foreach (var o in batch)
        {
            if (!ShipInternal(o)) continue;
            shipped++;
            total += o.Reward;
        }
        if (shipped > 0)
        {
            LPUI.Banner(LPNames.MoneyDelta(total) + (shipped > 1 ? $" SHIPPED ({shipped} ORDERS)" : " SHIPPED"), LPBannerKind.Good);
            Changed?.Invoke();
        }
        return shipped;
    }

    private bool ShipInternal(Order o)
    {
        if (!Running) return false;
        Allocate();
        if (!CanShip(o)) return false;
        IResources res = Res;
        if (res == null) return false;

        // Take every line; if one fails (stock moved this frame), give back what was taken.
        for (int i = 0; i < o.Lines.Count; i++)
        {
            OrderLine l = o.Lines[i];
            if (res.TrySpend(l.Product, l.Amount)) continue;
            for (int j = 0; j < i; j++) res.Add(o.Lines[j].Product, o.Lines[j].Amount);
            Allocate();
            return false;
        }

        res.Add(ResourceType.Money, o.Reward);
        CompletedCount++;
        CloseOrder(o, OrderState.Completed);
        OrderFulfilled?.Invoke(o);
        GameEvents.OrderCompleted?.Invoke();
        LPGameEvents.RaiseOrderShipped(o, o.Reward);
        Allocate();
        return true;
    }

    /// <summary>How many units of this product are in stock right now.</summary>
    public int Stock(ResourceType product)
    {
        IResources res = Res;
        return res != null ? res.Get(product) : 0;
    }

    // ---- automation queries (Dispatchery, Butchery) -----------------

    /// <summary>The accepted order with a line of this product that still lacks stock and the least time left, or null.</summary>
    public Order EarliestOpenOrder(ResourceType product)
    {
        Order best = null;
        foreach (var o in orders)
        {
            if (!o.Wants(product)) continue;
            if (best == null || o.TimeLeft < best.TimeLeft) best = o;
        }
        return best;
    }

    /// <summary>True when an accepted (or, with <paramref name="includeOffered"/>, offered) order has a line of this product.</summary>
    public bool HasOpenOrderFor(ResourceType product, bool includeOffered) => OpenDemand(product, includeOffered) > 0;

    /// <summary>Units of this product asked for by accepted orders (offered ones too if asked), summed over all lines.</summary>
    public int OpenDemand(ResourceType product, bool includeOffered)
    {
        int sum = 0;
        foreach (var o in orders)
        {
            if (o.State == OrderState.Accepted || (includeOffered && o.State == OrderState.Offered))
                sum += o.AmountOf(product);
        }
        return sum;
    }

    /// <summary>What one surplus unit earns at a Dispatchery right now (order price x pay factor of the act x spot share).</summary>
    public int SpotPricePerUnit(ResourceType product)
    {
        ProductDefinition spec = FindSpec(product);
        if (spec == null) return 0;
        return Mathf.Max(1, Mathf.FloorToInt(spec.orderPricePerUnit * PayFactor(GameState.Act) * SpotShare));
    }

    /// <summary>Order price per unit before the act's pay factor.</summary>
    public int BasePricePerUnit(ResourceType product)
    {
        ProductDefinition spec = FindSpec(product);
        return spec != null ? spec.orderPricePerUnit : 0;
    }

    // ---- generation ----------------------------------------------------------

    private void SpawnOffer()
    {
        if (!spawning) return;
        OrderBalanceConfig c = Cfg;
        int act = Schedule.ClampAct(GameState.Act);
        bool first = !firstOrderGiven;
        bool firstTimed = !first && !firstTimedGiven;   // the first order that can actually be missed
        bool learnMeat = offersSpawned < c.tutorialMeatOffers;
        firstOrderGiven = true;
        if (!first) firstTimedGiven = true;
        offersSpawned++;

        var order = new Order { Id = nextId++ };

        if (first)
        {
            // Predefined first contract: always the same client, product, amount and pay, no timer, no decline.
            order.Client = firstContractClient;
            order.Memo = firstContractMemo;
            order.Lines.Add(new OrderLine { Product = c.firstContractProduct, Amount = c.firstContractAmount });
            order.Reward = c.firstContractReward;
            order.Deadline = Order.NoDeadline;
            order.TimeLeft = Order.NoDeadline;
            order.OfferWindow = 0f;
            order.OfferTimeLeft = 0f;
            order.Mandatory = true;
        }
        else
        {
            float mult = Mathf.Max(c.minTargetMultiplier, GameState.TargetMultiplier);
            int wantLines = learnMeat ? 1 : (UnityEngine.Random.value < TwoLineChance(act) ? 2 : 1);

            ProductDefinition firstSpec = learnMeat ? (FindSpec(ResourceType.Meat) ?? PickProduct(act, null)) : PickProduct(act, null);
            if (firstSpec == null) return;
            var picked = new List<ProductDefinition>(2) { firstSpec };
            if (wantLines >= 2)
            {
                ProductDefinition second = PickProduct(act, picked);
                if (second != null) picked.Add(second);
            }

            float value = 0f;
            foreach (var spec in picked)
            {
                float vary = 1f + UnityEngine.Random.Range(-c.variation, c.variation);
                int amount = Mathf.Max(1, Mathf.CeilToInt(spec.orderBaseAmount * mult * vary));
                order.Lines.Add(new OrderLine { Product = spec.resource, Amount = amount });
                value += amount * spec.orderPricePerUnit;
            }
            order.Reward = c.Reward(value * PayFactor(act));

            float deadline = BaseDeadline(act) * (1f + UnityEngine.Random.Range(-c.variation, c.variation) * c.deadlineVariationScale);
            if (order.Lines.Count >= 2) deadline *= 1f + c.twoLineDeadlineBonus;
            if (firstTimed) deadline += c.firstOrderBonusTime;
            deadline = DataUtil.RoundToStep(deadline, c.deadlineRoundTo);

            float window = firstTimed ? Mathf.Max(c.offerWindow, c.firstOfferWindow) : c.offerWindow;
            window = Mathf.Min(window, deadline);

            string[] clients = ClientsPerAct[Mathf.Min(act, ClientsPerAct.Length) - 1];
            string[] memos = MemosPerAct[Mathf.Min(act, MemosPerAct.Length) - 1];
            order.Client = clients[UnityEngine.Random.Range(0, clients.Length)];
            order.Memo = memos[UnityEngine.Random.Range(0, memos.Length)];
            order.Deadline = deadline;
            order.TimeLeft = deadline;          // the clock starts on arrival
            order.OfferWindow = window;
            order.OfferTimeLeft = window;
        }

        order.State = OrderState.Offered;
        orders.Add(order);
        OrderArrived?.Invoke(order);
        GameEvents.OrderReceived?.Invoke();
    }

    /// <summary>Weighted pick among products the farm can make; avoids products already on the board / in <paramref name="exclude"/>.</summary>
    private ProductDefinition PickProduct(int act, List<ProductDefinition> exclude)
    {
        for (int pass = 0; pass < 2; pass++)
        {
            bool avoidBoard = pass == 0;
            float total = 0f;
            foreach (var p in Products) total += Weight(p, act, avoidBoard, exclude);
            if (total <= 0f) continue;
            float r = UnityEngine.Random.value * total;
            ProductDefinition last = null;
            foreach (var p in Products)
            {
                float w = Weight(p, act, avoidBoard, exclude);
                if (w <= 0f) continue;
                last = p;
                r -= w;
                if (r <= 0f) return p;
            }
            return last;
        }
        if (exclude != null) return null;   // no distinct second product available: the order keeps one line
        return FindSpec(ResourceType.Meat) ?? (Products.Count > 0 ? Products[0] : null);
    }

    private float Weight(ProductDefinition p, int act, bool avoidBoard, List<ProductDefinition> exclude)
    {
        if (p == null) return 0f;
        if (exclude != null && exclude.Contains(p)) return 0f;
        // Never order what the farm cannot make yet (Act 1 without a Butchery -> only Fresh Cut).
        if (!HasProducer(p.resource)) return 0f;
        float w = Mathf.Max(0f, p.OrderWeight(act));
        if (avoidBoard)
            foreach (var o in orders)
                if (o.LineFor(p.resource) != null) return 0f;
        return w;
    }

    private ProductDefinition FindSpec(ResourceType type) => Butchery.Get(type);

    // ---- closing ----------------------------------------------------------------

    /// <summary>Accept window ran out: the offer is withdrawn (no penalty).</summary>
    private void Expire(Order o)
    {
        o.Expired = true;
        CloseOrder(o, OrderState.Declined);
        OrderExpired?.Invoke(o);
        LPGameEvents.RaiseOrderExpired(o);
    }

    /// <summary>Accepted order ran out of time: counted, penalty taken (never below $0), banner.</summary>
    private void Miss(Order o)
    {
        MissedCount++;
        int penalty = PenaltyFor(o);
        IResources res = Res;
        if (res != null && penalty > 0)
        {
            penalty = Mathf.Min(penalty, Mathf.Max(0, res.Get(ResourceType.Money)));
            if (penalty > 0) res.Add(ResourceType.Money, -penalty);
        }
        else penalty = 0;
        o.PenaltyPaid = penalty;
        CloseOrder(o, OrderState.Missed);
        OrderFailed?.Invoke(o);
        GameEvents.OrderMissed?.Invoke();
        LPUI.Banner(penalty > 0 ? "ORDER MISSED " + LPNames.MoneyDelta(-penalty) : "ORDER MISSED", LPBannerKind.Bad);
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
        foreach (var l in o.Lines) if (state != OrderState.Completed) l.Ready = 0;
        orders.Remove(o);
        if (spawning && SlotsUsed + pendingRefills.Count < slotCount)
        {
            pendingRefills.Add(Cfg.refillDelay);
            pendingRefills.Sort();
        }
    }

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
        // No notice here: M4 announces new targets (banner "TARGETS RAISED" + Butch line). From Act 2 the mandatory
        // first contract simply stops taking a slot (SlotsUsed).
        Changed?.Invoke();
    }

    private void HandleRunEnded(RunSummary _)
    {
        Running = false;
        spawning = false;
        pendingRefills.Clear();
        Changed?.Invoke();
    }

    /// <summary>
    /// The ratchet in numbers: "order volume x1.5, deadlines 2:45, pay per unit -15%".
    /// </summary>
    public string RatchetSummary(int act, float multiplier)
    {
        act = Mathf.Clamp(act, 1, 3);
        int cut = Mathf.RoundToInt((1f - PayFactor(act)) * 100f);
        string pay = cut > 0 ? $"pay per unit -{cut}%" : "full pay per unit";
        return $"order volume x{multiplier.ToString("0.0#", System.Globalization.CultureInfo.InvariantCulture)}, " +
               $"deadlines {Order.FormatTime(BaseDeadline(act))}, {pay}";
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
            else Debug.Log("OrderManager debug: all slots are full.", this);
        }

        if (Pressed(kb, debugStockKey))
        {
            IResources res = Res;
            if (res != null)
            {
                foreach (var p in Products) if (p != null) res.Add(p.resource, 3);
                Debug.Log("OrderManager debug: +3 of every product.", this);
                Changed?.Invoke();
            }
        }

        if (Pressed(kb, debugNextActKey))
        {
            // Only simulates the act/ratchet locally when no real game clock exists.
            int next = GameState.Act >= Schedule.ActCount ? 1 : GameState.Act + 1;
            spawning = Running;
            GameState.Act = next;
            GameState.TargetMultiplier = Schedule.Act(next)?.targetMultiplier ?? 1f;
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
