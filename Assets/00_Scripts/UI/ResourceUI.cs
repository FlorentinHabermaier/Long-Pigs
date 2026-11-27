using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Status bar (ui-spec 7.1): the one strip at the top that answers "how am I doing" in under a second.
/// Left to right, each group in its own raised box (Gestalt grouping):
///  1. Budget: coin + $1,240 (largest number on screen) + rolling "+$35/min" (green / red by sign, never colour alone:
///     the sign is the word).
///  2. Products: Fresh Cuts, Mince, Premium Fillet, Sunny Sausages - icon + count + short word; tooltip splits stock /
///     belts / dock / cold stores and what open orders still need.
///  3. Feed: Filler Mix, Harvest Blend, GrowMax - identity word (Fill / Harv / Grow, never recoloured) + count + time
///     left at the current burn; under 2 min the plate and the time turn warn, at 0 bad with "OUT". Click arms the
///     chip ("Buy 5 for $350? Click again"), a second click within 3 s buys +5 sacks (Shift = +10), never a partial
///     buy; Shift + Restock key tops every feed up; the Feed Store has a standing order.
///  4. Goal: "Q2 · target x1.5", act progress bar, "Review 3:12 · year ends 13:12"; the next target shows in the last
///     30 s. Tooltip: what the ratchet changes next.
///  5. Breaches: three seals (empty / cracked). The only place that shows strikes.
///  6. (Time controls: <see cref="GameSpeedUI"/> draws into the right end of the bar.)
/// Feedback kept from the old bar: every change flashes the value and floats a merged +N / -N delta, a failed spend
/// (ResourceManager.SpendFailed) shakes the missing value with one reused "need N" floater. All text is TMP via
/// <see cref="UITheme"/>, ticking numbers use fixed-width digits, strings rebuild only when a value changes.
///
/// The legacy scene texts (MoneyText / GoodsText) are hidden; <see cref="GameBootstrap"/> removes the old component.
/// Reads only through <see cref="Services.Resources"/> and the public read APIs of the managers.
/// </summary>
public class ResourceUI : MonoBehaviour
{
    public static ResourceUI Instance { get; private set; }

    [Header("Legacy slots (kept so the existing scene keeps working; hidden at runtime)")]
    [SerializeField] private TMP_Text moneyText;
    [SerializeField] private TMP_Text goodsText;

    /// <summary>Legacy scene texts (the bootstrap removes them when it replaces the HUD).</summary>
    public TMP_Text MoneyText => moneyText;
    public TMP_Text GoodsText => goodsText;

    [Header("Feedback tuning")]
    [SerializeField, Min(0.05f)] private float flashDuration = 0.6f;
    [SerializeField, Range(1f, 1.6f)] private float punchScale = 1.15f;
    [SerializeField, Min(0.05f)] private float shakeDuration = 0.35f;
    [SerializeField, Min(0f)] private float shakeAmplitude = 6f;
    [Tooltip("Feed chips turn warn below this many minutes left at the current burn rate.")]
    [SerializeField, Min(0f)] private float lowFeedMinutes = 2f;
    [SerializeField, Min(0f)] private float shortfallCooldown = 1.5f;
    [SerializeField] private bool showFloatingDeltas = true;
    [SerializeField, Min(0.1f)] private float floatDuration = 1.1f;
    [SerializeField] private float floatDistance = 26f;
    [SerializeField, Min(0f)] private float mergeWindow = 0.25f;

    public const float BarHeight = 64f;

    // ---------------------------------------------------------------- entries

    private class Entry
    {
        public ResourceType type;
        public TextMeshProUGUI value;
        public TextMeshProUGUI sub;      // feed: time left
        public TextMeshProUGUI tag;      // feed: identity word (never changes colour: identity is not a status)
        public Image icon;
        public Image box;                // chip background
        public UITooltip tip;
        public int shown;
        public bool initialised;
        public float flashT;
        public Color flashColor;
        public float shakeT;
        public bool shakeWasActive;
        public Vector2 basePos;
        public float shortfallCooldownT;
        public Floater deltaFloater;
        public int mergedDelta;
        public Floater needFloater;
        public string lastSub;
        public float minutesLeft = float.PositiveInfinity;
        // feed: click-to-confirm purchase (first click arms, second click within ConfirmWindow buys)
        public float armedUntil;
        public int armedSacks;
        public Image confirmBox;
        public TextMeshProUGUI confirmText;
    }

    /// <summary>Seconds a feed chip stays armed after the first click.</summary>
    private const float ConfirmWindow = 3f;

    private class Floater
    {
        public TextMeshProUGUI text;
        public float t;
        public Vector2 start;
        public Color color;
    }

    private readonly List<Entry> entries = new List<Entry>();
    private readonly List<Floater> floaters = new List<Floater>();
    private IResources source;
    private ResourceManager sourceManager;

    private RectTransform bar;
    private RectTransform floaterLayer;
    private RectTransform groups;
    private TextMeshProUGUI rateLabel;
    private TextMeshProUGUI goalLine, goalSub;
    private UIProgressBar goalBar;
    private UITooltip goalTip;
    private readonly List<Image> seals = new List<Image>();
    private RectTransform breachBox;
    private UITooltip breachTip;
    private int shownMissed = -1;
    private float breachShakeT;
    private Vector2 breachBasePos;
    private float slowT;
    private string lastGoalLine, lastGoalSub, lastRate;
    private RectTransform goalBox;
    private TextMeshProUGUI breachLabel;
    private bool compact;

    // rolling budget rate
    private readonly Queue<KeyValuePair<float, int>> moneySamples = new Queue<KeyValuePair<float, int>>();
    private float sampleT;

    // explicit burn rates reported by other systems (feed resource -> units per feeding); kept for compatibility
    private static readonly Dictionary<ResourceType, int> reportedBurn = new Dictionary<ResourceType, int>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        Instance = null;
        reportedBurn.Clear();
    }

    /// <summary>
    /// Optional hook (compatibility): total feed units consumed per feeding for one feed resource. The bar computes
    /// minutes left from the pens itself; a reported value is used when no pen eats that feed. Negative clears it.
    /// </summary>
    public static void SetFeedBurnRate(ResourceType feed, int perFeeding)
    {
        if (perFeeding < 0) reportedBurn.Remove(feed);
        else reportedBurn[feed] = perFeeding;
    }

    /// <summary>One name per thing in every panel (ui-spec 12).</summary>
    public static string DefaultLabel(ResourceType type)
    {
        switch (type)
        {
            case ResourceType.Money: return "Budget";
            case ResourceType.FeedCheap: return "Filler Mix";
            case ResourceType.FeedStandard: return "Harvest Blend";
            case ResourceType.FeedGrowMax: return "GrowMax™";
            case ResourceType.Meat: return "Fresh Cuts";
            case ResourceType.Mince: return "Mince";
            case ResourceType.Fillet: return "Premium Fillet";
            case ResourceType.Sausage: return "Sunny Sausages";
            default: return type.ToString();
        }
    }

    /// <summary>The status bar rect (other HUD parts start below it).</summary>
    public RectTransform Bar => bar;

    // ---------------------------------------------------------------- lifecycle

    private void Awake()
    {
        // Legacy scene instance: hide its texts and wait. The bootstrap (sceneLoaded, before any Start) removes it and
        // adds a fresh status bar; only without a bootstrap does the legacy instance build the bar itself (Start).
        bool legacy = moneyText != null || goodsText != null;
        if (moneyText != null) moneyText.gameObject.SetActive(false);
        if (goodsText != null) goodsText.gameObject.SetActive(false);
        if (legacy || (Instance != null && Instance != this)) return;
        Instance = this;
        Build();
    }

    /// <summary>Bootstrap: this (legacy scene) instance steps aside right now, so a fresh status bar can take over.</summary>
    public void Retire()
    {
        Unbind();
        enabled = false;
        if (Instance == this) Instance = null;
        if (bar != null) { Destroy(bar.gameObject); bar = null; }
        if (floaterLayer != null) { Destroy(floaterLayer.gameObject); floaterLayer = null; }
        entries.Clear();
    }

    private void Start()
    {
        if (Instance != null || !isActiveAndEnabled) return;
        Instance = this;
        Build();
        TryBind();
    }

    private void OnEnable()
    {
        if (Instance != this) return;
        TryBind();
    }

    private void OnDisable() => Unbind();

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
        if (bar != null) Destroy(bar.gameObject);
        if (floaterLayer != null) Destroy(floaterLayer.gameObject);
    }

    private void Update()
    {
        if (Instance != this) return;
        if (source == null || !ReferenceEquals(source, Services.Resources))
        {
            Unbind();
            TryBind();
        }

        float dt = Time.unscaledDeltaTime;
        slowT -= dt;
        if (slowT <= 0f)
        {
            slowT = 0.25f;
            RefreshSlow();
        }

        sampleT -= Time.deltaTime;   // game time: a pause does not dilute the rate
        if (sampleT <= 0f)
        {
            sampleT = 1f;
            SampleMoney();
        }

        foreach (var e in entries) Animate(e, dt);
        TickArmedChips();
        AnimateFloaters(dt);
        AnimateBreaches(dt);
        FitGroups();
    }

    /// <summary>Width of the five groups at 1920 (Budget .. Breaches) plus the right gap kept for the time controls.</summary>
    private const float GroupsWidth = 1666f, CompactWidth = 1484f, TimeControlsReserve = 256f;
    private const float GoalX = 1062f, GoalW = 436f, GoalCompactW = 330f, BreachW = 156f, BreachCompactW = 84f;

    /// <summary>
    /// Narrow screens (16:10 MacBooks are about 1820 reference units wide, free-aspect editor views less): first the
    /// bar drops secondary text (the "year ends" clause, the "Breaches" word) and narrows the goal and breach boxes, so
    /// text stays at its real size (16 px floor). Only windows narrower than the compact layout still scale the groups.
    /// </summary>
    private void FitGroups()
    {
        if (groups == null || bar == null) return;
        float avail = bar.rect.width - TimeControlsReserve;
        bool wantCompact = avail > 0f && avail < GroupsWidth;
        if (wantCompact != compact) ApplyCompact(wantCompact);
        float width = compact ? CompactWidth : GroupsWidth;
        float k = avail > 0f ? Mathf.Clamp(avail / width, 0.6f, 1f) : 1f;
        if (!Mathf.Approximately(groups.localScale.x, k)) groups.localScale = new Vector3(k, k, 1f);
    }

    private void ApplyCompact(bool on)
    {
        compact = on;
        if (goalBox != null)
        {
            float gw = on ? GoalCompactW : GoalW;
            goalBox.sizeDelta = new Vector2(gw, goalBox.sizeDelta.y);
            UITheme.TopLeft(goalLine.rectTransform, 12f, 2f, gw - 24f, 24f);
            UITheme.TopLeft(goalSub.rectTransform, 172f, 26f, gw - 176f, 22f);
        }
        if (breachBox != null)
        {
            float bx = GoalX + (on ? GoalCompactW : GoalW) + 12f;
            UITheme.TopLeft(breachBox, bx, 8f, on ? BreachCompactW : BreachW, 48f);
            breachBasePos = breachBox.anchoredPosition;
            if (breachLabel != null) breachLabel.gameObject.SetActive(!on);
            for (int i = 0; i < seals.Count; i++) UITheme.TopLeft(seals[i].rectTransform, SealX(i), 12f, 22f, 22f);
        }
        lastGoalSub = null; // rebuild the clock line in its new length
    }

    private float SealX(int i) => (compact ? 8f : 84f) + i * 24f;

    // ---------------------------------------------------------------- binding

    private void TryBind()
    {
        var res = Services.Resources;
        if (res == null) return;
        source = res;
        source.Changed += OnChanged;
        sourceManager = res as ResourceManager;
        if (sourceManager != null) sourceManager.SpendFailed += OnSpendFailed;
        foreach (var e in entries) e.initialised = false;
        moneySamples.Clear();
        Refresh();
        RefreshSlow();
    }

    private void Unbind()
    {
        if (source != null) source.Changed -= OnChanged;
        if (sourceManager != null) sourceManager.SpendFailed -= OnSpendFailed;
        source = null;
        sourceManager = null;
    }

    private void OnChanged() => Refresh();

    private void OnSpendFailed(ResourceType type, int missing)
    {
        foreach (var e in entries)
        {
            if (e.type != type || e.value == null || e.shortfallCooldownT > 0f) continue;
            e.shortfallCooldownT = shortfallCooldown;
            e.shakeT = shakeDuration;
            e.flashT = flashDuration;
            e.flashColor = UITheme.Bad;
            string msg = "need " + FormatValue(type, missing);
            if (e.needFloater != null && e.needFloater.text != null) { e.needFloater.text.text = msg; e.needFloater.t = 0f; }
            else e.needFloater = SpawnFloater(e, msg, UITheme.Bad, 1);
        }
    }

    // ---------------------------------------------------------------- refresh

    private static string FormatValue(ResourceType type, int value) =>
        type == ResourceType.Money ? UITheme.Money(value) : value.ToString("N0", CultureInfo.InvariantCulture);

    private void Refresh()
    {
        if (source == null) return;
        foreach (var e in entries)
        {
            int v = source.Get(e.type);
            if (e.initialised && v != e.shown)
            {
                int delta = v - e.shown;
                e.flashT = flashDuration;
                e.flashColor = delta > 0 ? UITheme.Ok : UITheme.Bad;
                if (showFloatingDeltas) ShowDelta(e, delta);
            }
            bool changed = !e.initialised || v != e.shown;
            e.shown = v;
            e.initialised = true;
            if (changed) e.value.text = UITheme.Mono(FormatValue(e.type, v));
        }
    }

    /// <summary>4 Hz: minutes of feed left, product breakdown tooltips, goal block, breaches, rate, act tone.</summary>
    private void RefreshSlow()
    {
        if (GameState.Act != UITheme.Act && GameState.Act >= 1 && GameState.Act <= 3) UITheme.SetAct(GameState.Act);

        // ---- feed minutes left
        var burn = new Dictionary<FeedType, float>();
        foreach (Pen p in Pen.All)
        {
            if (p == null || p.IsPreview) continue;
            burn.TryGetValue(p.Feed, out float cur);
            burn[p.Feed] = cur + AlertFeedUI.PenBurnPerMinute(p);
        }
        foreach (var e in entries)
        {
            if (!ResourceManager.IsFeed(e.type)) continue;
            FeedType f = FeedOf(e.type);
            float perMin = burn.TryGetValue(f, out float b) ? b : 0f;
            if (perMin <= 0f && reportedBurn.TryGetValue(e.type, out int rep)) perMin = rep * 4f; // 15 s feedings
            e.minutesLeft = perMin > 0f ? e.shown / perMin : float.PositiveInfinity;
            bool outOf = e.shown <= 0 && perMin > 0f;
            string sub = perMin <= 0f ? "-" : outOf ? "OUT" : UITheme.Duration(e.minutesLeft * 60f);
            if (sub != e.lastSub) { e.lastSub = sub; e.sub.text = sub; }
            // The identity word (Fill / Harv / Grow) keeps its colour: only the plate and the time-left text carry the status.
            e.box.color = e.shown <= 0 && perMin > 0f ? Color.Lerp(UITheme.BgRow, UITheme.Bad, 0.3f)
                        : e.minutesLeft < lowFeedMinutes ? Color.Lerp(UITheme.BgRow, UITheme.Warn, 0.25f) : UITheme.BgRow;
            e.sub.color = e.minutesLeft < lowFeedMinutes ? (e.shown <= 0 ? UITheme.Bad : UITheme.Warn) : UITheme.TextDim;
            e.tip.Body = FeedTooltip(e.type, e.shown, perMin) + BuyHint(f);
        }

        // ---- product tooltips
        OrderManager om = OrderManager.Instance;
        foreach (var e in entries)
        {
            if (e.type != ResourceType.Meat && !ResourceManager.IsProduct(e.type)) continue;
            e.tip.Body = ProductTooltip(e.type, e.shown, om);
        }

        // ---- budget rate
        string rate = RateText(out Color rateColor);
        if (rate != lastRate) { lastRate = rate; rateLabel.text = rate; }
        rateLabel.color = rateColor;

        RefreshGoal();
        RefreshBreaches(om);
    }

    private void RefreshGoal()
    {
        ActManager am = ActManager.Instance;
        string line, sub;
        float progress = 0f;
        bool warn = false;
        if (am == null)
        {
            line = "Q1";
            sub = "";
        }
        else if (am.TimeIsUp)
        {
            line = am.CurrentActName;
            sub = "Review in progress";
            progress = 1f;
        }
        else
        {
            string target = "x" + GameState.TargetMultiplier.ToString("0.0#", CultureInfo.InvariantCulture);
            line = $"{am.CurrentActName}  ·  target {target}";
            bool last = am.CurrentAct >= am.ActCount;
            warn = am.ActTimeLeft <= 30f;
            string review = last ? "Year-end review " : "Review ";
            sub = review + UITheme.Duration(am.ActTimeLeft) + (last ? "" : "  ·  year ends " + UITheme.Duration(am.RunTimeLeft));
            if (warn && !last) sub = review + UITheme.Duration(am.ActTimeLeft) + "  ·  next x" + am.NextTargetMultiplier.ToString("0.0#", CultureInfo.InvariantCulture);
            progress = am.ActProgress01;
            goalTip.Body = last
                ? $"Final quarter. Survive to the year-end review to be promoted. Year ends in {UITheme.Duration(am.RunTimeLeft)}."
                : $"At the next review Corporate raises the order volume to x{am.NextTargetMultiplier.ToString("0.0#", CultureInfo.InvariantCulture)}. " +
                  $"It only goes up. Year ends in {UITheme.Duration(am.RunTimeLeft)}.";
        }
        if (compact && am != null && !am.TimeIsUp) sub = (am.CurrentAct >= am.ActCount ? "Year-end " : "Review ") + UITheme.Duration(am.ActTimeLeft);
        if (GameSpeedUI.IsGamePaused) sub = "|| " + sub;
        if (line != lastGoalLine) { lastGoalLine = line; goalLine.text = line; }
        if (sub != lastGoalSub) { lastGoalSub = sub; goalSub.text = UITheme.Mono(sub); }
        goalBar.SetValue(progress);
        goalBar.SetColor(warn ? UITheme.Warn : UITheme.Brand);
        goalSub.color = warn ? UITheme.Warn : UITheme.TextDim;
    }

    private void RefreshBreaches(OrderManager om)
    {
        int missed = om != null ? om.MissedCount : 0;
        int limit = om != null ? Mathf.Max(1, om.StrikeLimit) : 3;
        while (seals.Count < limit) AddSeal();
        for (int i = 0; i < seals.Count; i++)
        {
            bool on = i < limit;
            if (seals[i].gameObject.activeSelf != on) seals[i].gameObject.SetActive(on);
            bool cracked = i < missed;
            seals[i].sprite = UITheme.IconSprite(cracked ? UIIcon.Missed : UIIcon.None);
            seals[i].color = cracked ? UITheme.Bad : UITheme.WithAlpha(UITheme.Line, 0.9f);
        }
        if (shownMissed >= 0 && missed > shownMissed) breachShakeT = 0.5f;
        shownMissed = missed;
        int manager = RunTracker.Instance != null ? RunTracker.Instance.ManagerNumber : RunTracker.PersistentManagerNumber;
        breachTip.Body = $"Missed orders: {missed} of {limit}. {limit} missed orders and Corporate replaces you.\nManager #{manager}.";
    }

    private void AddSeal()
    {
        var img = UITheme.Icon(breachBox, UIIcon.None, 24f, UITheme.Line, "Seal" + seals.Count);
        img.sprite = UITheme.IconSprite(UIIcon.None);
        img.enabled = true;
        UITheme.TopLeft(img.rectTransform, SealX(seals.Count), 12f, 22f, 22f);
        seals.Add(img);
    }

    private void SampleMoney()
    {
        if (source == null) return;
        moneySamples.Enqueue(new KeyValuePair<float, int>(Time.time, source.Get(ResourceType.Money)));
        while (moneySamples.Count > 0 && Time.time - moneySamples.Peek().Key > 60.5f) moneySamples.Dequeue();
    }

    private string RateText(out Color color)
    {
        color = UITheme.TextDim;
        if (source == null || moneySamples.Count < 2) return "";
        var first = moneySamples.Peek();
        float span = Time.time - first.Key;
        if (span < 10f) return "";
        float perMin = (source.Get(ResourceType.Money) - first.Value) * 60f / span;
        int r = Mathf.RoundToInt(perMin);
        if (r == 0) return "±$0/min";
        color = r > 0 ? UITheme.Ok : UITheme.Bad;
        return (r > 0 ? "+" : "-") + "$" + Mathf.Abs(r).ToString("N0", CultureInfo.InvariantCulture) + "/min";
    }

    private static FeedType FeedOf(ResourceType t) =>
        t == ResourceType.FeedCheap ? FeedType.Cheap : t == ResourceType.FeedGrowMax ? FeedType.GrowMax : FeedType.Standard;

    private static Color FeedTint(FeedType f) =>
        f == FeedType.Cheap ? UITheme.TextDim : f == FeedType.GrowMax ? UITheme.Brand : UITheme.Text;

    private static string FeedTooltip(ResourceType t, int stock, float perMin)
    {
        string what = t == ResourceType.FeedCheap ? "cheap, slow, sickly" : t == ResourceType.FeedGrowMax ? "fast, heavy" : "standard";
        var sb = new StringBuilder();
        sb.Append(stock).Append(" rations (").Append(what).Append(").\n");
        if (perMin > 0f)
            sb.Append("Pens on it eat ").Append(perMin.ToString("0.#", CultureInfo.InvariantCulture)).Append("/min: lasts ")
              .Append(UITheme.Duration(stock / perMin * 60f)).Append(".\n");
        else sb.Append("No pen eats it right now.\n");
        sb.Append("Out of feed = no growth, then starving.");
        return sb.ToString();
    }

    private static string BuyHint(FeedType f)
    {
        FeedStore store = FeedStore.Primary;
        if (store == null) return "\nNo Feed Store on the farm: build one (4) to buy feed.";
        int price = store.GetSackPrice(store.IndexOf(f));
        string standing = FeedStandingOrder.Enabled ? "\nStanding order is on (Feed Store)." : "\nAutomate it: Feed Store > Standing order.";
        return "\n<b>Click twice: +5 sacks for " + UITheme.Money(price * 5) + "</b>  ·  Shift: +10 for " + UITheme.Money(price * 10) + "."
             + "\nThe first click asks, the second buys. Only full orders: no partial buys."
             + "\nShift+" + GameKeys.Name(GameKeys.Action.RestockAll) + ": top up every feed in use." + standing;
    }

    /// <summary>
    /// Status-bar feed chip click. The first click arms the chip and asks "Buy 5 for $350? Click again"; a second click
    /// within <see cref="ConfirmWindow"/> buys +5 sacks (Shift = +10) through the primary Feed Store. The full amount
    /// or nothing: an unaffordable order is refused with the inline error instead of a partial buy.
    /// </summary>
    private void BuyFromChip(Entry e)
    {
        if (e == null || InputGate.BlockingModalOpen) return;
        FeedType f = FeedOf(e.type);
        FeedStore store = FeedStore.Primary;
        if (store == null) { Disarm(e); UITheme.InlineError(e.box.rectTransform, "No Feed Store on the farm. Build one (4)."); return; }
        var kb = UnityEngine.InputSystem.Keyboard.current;
        int sacks = kb != null && kb.shiftKey.isPressed ? 10 : 5;
        int price = store.GetSackPrice(store.IndexOf(f));
        int total = price * sacks;
        int money = source != null ? source.Get(ResourceType.Money) : 0;
        if (total > money)
        {
            Disarm(e);
            UITheme.InlineError(e.box.rectTransform, "Need " + UITheme.Money(total - money) + " more for " + sacks + " sacks (" + UITheme.Money(total) + ").");
            return;
        }

        bool armed = Time.unscaledTime <= e.armedUntil && e.armedSacks == sacks;
        if (!armed)
        {
            foreach (var other in entries) if (other != e) Disarm(other);
            Arm(e, sacks, total);
            return;
        }

        Disarm(e);
        var r = store.TryBuy(f, sacks);
        string name = DefaultLabel(e.type);
        switch (r.Status)
        {
            case FeedStore.PurchaseStatus.Bought:
            case FeedStore.PurchaseStatus.PartiallyBought: // cannot happen after the check above; logged honestly if it does
                InspectorUI.Log("+" + r.Units + " " + name + " (-" + UITheme.Money(r.Spent) + ").", false);
                break;
            case FeedStore.PurchaseStatus.TooPoor:
                UITheme.InlineError(e.box.rectTransform, "Need " + UITheme.Money(Mathf.Max(1, r.Shortfall)) + " more for a sack.");
                break;
            default:
                UITheme.InlineError(e.box.rectTransform, "The supplier is not answering.");
                break;
        }
    }

    private void Arm(Entry e, int sacks, int total)
    {
        e.armedSacks = sacks;
        e.armedUntil = Time.unscaledTime + ConfirmWindow;
        if (e.confirmBox == null)
        {
            e.confirmBox = UITheme.Box(e.box.rectTransform, "Confirm", UITheme.WithAlpha(UITheme.BgPanel, 0.98f), UITheme.RadiusSmall);
            e.confirmText = UITheme.Label(e.confirmBox.rectTransform, "", UITheme.SizeSmall, UITheme.Warn, true, TextAlignmentOptions.Center, "Text");
            e.confirmText.raycastTarget = false;
            UITheme.Stretch(e.confirmText.rectTransform);
        }
        string msg = "Buy " + sacks + " for " + UITheme.Money(total) + "? Click again";
        e.confirmText.text = msg;
        float w = Mathf.Max(e.box.rectTransform.rect.width, e.confirmText.GetPreferredValues(msg).x + 16f);
        UITheme.TopLeft(e.confirmBox.rectTransform, 0f, 40f, w, 24f);
        e.confirmBox.gameObject.SetActive(true);
    }

    private static void Disarm(Entry e)
    {
        if (e == null) return;
        e.armedUntil = 0f;
        e.armedSacks = 0;
        if (e.confirmBox != null && e.confirmBox.gameObject.activeSelf) e.confirmBox.gameObject.SetActive(false);
    }

    private void TickArmedChips()
    {
        float now = Time.unscaledTime;
        foreach (var e in entries)
            if (e.confirmBox != null && e.confirmBox.gameObject.activeSelf && now > e.armedUntil) Disarm(e);
    }

    private static string FeedTag(ResourceType t) =>
        t == ResourceType.FeedCheap ? "Fill" : t == ResourceType.FeedGrowMax ? "Grow" : "Harv";

    private static string ProductTooltip(ResourceType t, int stock, OrderManager om)
    {
        int belts = ConveyorNetwork.CountOnBelts(t);
        int dock = ShippingDock.TotalHeld(t);
        int cold = 0;
        if (t == ResourceType.Meat) cold = Butcher.TotalStoredMeat;
        else foreach (ProcessingPlant p in ProcessingPlant.All) if (p != null) cold += p.StoredOf(t);
        int need = om != null ? om.OpenDemand(t, false) : 0;
        var sb = new StringBuilder();
        sb.Append(stock).Append(" in stock");
        if (cold > 0) sb.Append(", ").Append(cold).Append(" in cold stores (collect: C)");
        if (belts > 0) sb.Append(", ").Append(belts).Append(" on belts");
        if (dock > 0) sb.Append(", ").Append(dock).Append(" at the dock");
        sb.Append(".\n");
        sb.Append(need > 0 ? $"Accepted orders still need {need}." : "No accepted order needs it right now.");
        if (t == ResourceType.Meat) sb.Append("\nPlants never use Fresh Cuts that a Fresh Cuts order needs.");
        return sb.ToString();
    }

    // ---------------------------------------------------------------- feedback

    private void ShowDelta(Entry e, int delta)
    {
        var f = e.deltaFloater;
        if (f != null && f.text != null && f.t <= mergeWindow)
        {
            e.mergedDelta += delta;
            f.t = 0f;
        }
        else
        {
            e.mergedDelta = delta;
            f = e.deltaFloater = SpawnFloater(e, "", UITheme.Ok, 0);
            if (f == null) return;
        }
        if (e.mergedDelta == 0) { f.text.text = "±0"; f.color = UITheme.TextDim; return; }
        string sign = e.mergedDelta > 0 ? "+" : "-";
        f.text.text = sign + FormatValue(e.type, Mathf.Abs(e.mergedDelta));
        f.color = e.mergedDelta > 0 ? UITheme.Ok : UITheme.Bad;
    }

    private Color RestingColor(Entry e)
    {
        if (ResourceManager.IsFeed(e.type))
        {
            if (e.shown <= 0 && !float.IsPositiveInfinity(e.minutesLeft)) return UITheme.Bad;
            if (e.minutesLeft < lowFeedMinutes) return UITheme.Warn;
        }
        return UITheme.Text;
    }

    private void Animate(Entry e, float dt)
    {
        if (e.value == null) return;
        if (e.shortfallCooldownT > 0f) e.shortfallCooldownT = Mathf.Max(0f, e.shortfallCooldownT - dt);
        var rt = e.value.rectTransform;
        Color rest = RestingColor(e);
        if (e.flashT > 0f)
        {
            e.flashT = Mathf.Max(0f, e.flashT - dt);
            float k = e.flashT / flashDuration;
            e.value.color = Color.Lerp(rest, e.flashColor, k);
            rt.localScale = Vector3.one * Mathf.Lerp(1f, punchScale, k * k);
        }
        else
        {
            if (e.value.color != rest) e.value.color = rest;
            if (rt.localScale != Vector3.one) rt.localScale = Vector3.one;
        }

        if (e.shakeT > 0f)
        {
            if (!e.shakeWasActive) e.basePos = rt.anchoredPosition;
            e.shakeT = Mathf.Max(0f, e.shakeT - dt);
            float k = e.shakeT / shakeDuration;
            rt.anchoredPosition = e.basePos + new Vector2(Mathf.Sin(Time.unscaledTime * 60f) * shakeAmplitude * k, 0f);
        }
        else if (e.shakeWasActive) rt.anchoredPosition = e.basePos;
        e.shakeWasActive = e.shakeT > 0f;
    }

    private void AnimateBreaches(float dt)
    {
        if (breachBox == null) return;
        if (breachShakeT > 0f)
        {
            breachShakeT = Mathf.Max(0f, breachShakeT - dt);
            float k = breachShakeT / 0.5f;
            breachBox.anchoredPosition = breachBasePos + new Vector2(Mathf.Sin(Time.unscaledTime * 55f) * 7f * k, 0f);
        }
        else if (breachBox.anchoredPosition != breachBasePos) breachBox.anchoredPosition = breachBasePos;
    }

    private Floater SpawnFloater(Entry e, string msg, Color color, int slot)
    {
        if (!showFloatingDeltas || e.value == null || floaterLayer == null) return null;
        var t = UITheme.Label(floaterLayer, msg, UITheme.SizeSmall, color, true, TextAlignmentOptions.Center, "ResourceDelta");
        var rt = t.rectTransform;
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = new Vector2(160f, 24f);
        Vector3 world = e.value.rectTransform.TransformPoint(e.value.rectTransform.rect.center);
        Vector2 local = floaterLayer.InverseTransformPoint(world);
        // under the bar (y 64 + slot)
        Vector2 start = new Vector2(local.x, floaterLayer.rect.yMax - BarHeight - 14f - slot * 22f);
        rt.anchoredPosition = start;
        var f = new Floater { text = t, t = 0f, start = start, color = color };
        floaters.Add(f);
        return f;
    }

    private void AnimateFloaters(float dt)
    {
        for (int i = floaters.Count - 1; i >= 0; i--)
        {
            var f = floaters[i];
            if (f.text == null) { floaters.RemoveAt(i); continue; }
            f.t += dt;
            float k = Mathf.Clamp01(f.t / floatDuration);
            f.text.rectTransform.anchoredPosition = f.start + new Vector2(0f, -floatDistance * k);
            var c = f.color; c.a = 1f - k * k;
            f.text.color = c;
            if (k >= 1f)
            {
                Destroy(f.text.gameObject);
                floaters.RemoveAt(i);
                foreach (var e in entries)
                {
                    if (e.deltaFloater == f) e.deltaFloater = null;
                    if (e.needFloater == f) e.needFloater = null;
                }
            }
        }
    }

    // ---------------------------------------------------------------- build

    private void Build()
    {
        RectTransform hud = UIRoot.Layer(UILayer.HUD);

        var bg = UITheme.Box(hud, "StatusBar", UITheme.BgPanel, 0, true, false);
        bar = bg.rectTransform;
        bar.anchorMin = new Vector2(0f, 1f);
        bar.anchorMax = new Vector2(1f, 1f);
        bar.pivot = new Vector2(0.5f, 1f);
        bar.sizeDelta = new Vector2(0f, BarHeight);
        bar.anchoredPosition = Vector2.zero;
        bar.SetAsFirstSibling();
        UIRoot.Reserve(bar);
        var line = UITheme.Rect(bar, "BottomLine");
        line.anchorMin = new Vector2(0f, 0f); line.anchorMax = new Vector2(1f, 0f); line.pivot = new Vector2(0.5f, 0f);
        line.sizeDelta = new Vector2(0f, 2f);
        var li = line.gameObject.AddComponent<Image>();
        li.color = UITheme.WithAlpha(UITheme.Brand, 0.8f);
        li.raycastTarget = false;
        UIThemedImage.Attach(li, -1, 0, UIColor.Brand);

        floaterLayer = UITheme.Rect(hud, "StatusFloaters");
        UITheme.Stretch(floaterLayer);

        // All groups sit in one container that shrinks on narrow screens (FitGroups).
        groups = UITheme.Rect(bar, "Groups");
        groups.anchorMin = groups.anchorMax = groups.pivot = new Vector2(0f, 1f);
        groups.anchoredPosition = Vector2.zero;
        groups.sizeDelta = new Vector2(GroupsWidth + 16f, BarHeight);

        // 1. Budget
        var budget = Group("Budget", 16f, 200f);
        var coin = UITheme.Icon(budget, UIIcon.Coin, 28f, UITheme.Brand);
        UITheme.TopLeft(coin.rectTransform, 10f, 10f, 28f, 28f);
        var money = UITheme.Label(budget, "$0", UITheme.SizeValueXL, UITheme.Text, true, TextAlignmentOptions.MidlineLeft, "Money");
        UITheme.TopLeft(money.rectTransform, 46f, 0f, 150f, 30f);
        rateLabel = UITheme.Label(budget, "", UITheme.SizeSmall, UITheme.TextDim, false, TextAlignmentOptions.MidlineLeft, "Rate");
        UITheme.TopLeft(rateLabel.rectTransform, 46f, 28f, 150f, 20f);
        var me = new Entry { type = ResourceType.Money, value = money, icon = coin, box = budget.GetComponent<Image>() };
        me.tip = UITheme.Tooltip(budget.gameObject, "Budget", "Money for buildings, units, feed and belts. The rate below is the change over the last game minute.");
        entries.Add(me);

        // 2. Products
        var products = Group("Products", 228f, 420f);
        ResourceType[] prod = { ResourceType.Meat, ResourceType.Mince, ResourceType.Fillet, ResourceType.Sausage };
        UIIcon[] prodIcons = { UIIcon.FreshCuts, UIIcon.Mince, UIIcon.Fillet, UIIcon.Sausage };
        for (int i = 0; i < prod.Length; i++)
            entries.Add(Chip(products, prod[i], prodIcons[i], 6f + i * 103f, 98f, false));

        // 3. Feed
        var feed = Group("Feed", 660f, 390f);
        ResourceType[] feeds = { ResourceType.FeedCheap, ResourceType.FeedStandard, ResourceType.FeedGrowMax };
        for (int i = 0; i < feeds.Length; i++)
            entries.Add(Chip(feed, feeds[i], UIIcon.None, 6f + i * 128f, 122f, true));

        // 4. Goal
        var goal = Group("Goal", GoalX, GoalW);
        goalBox = goal;
        goalLine = UITheme.Label(goal, "Q1", UITheme.SizeH2, UITheme.Text, true, TextAlignmentOptions.MidlineLeft, "Act");
        UITheme.TopLeft(goalLine.rectTransform, 12f, 2f, 412f, 24f);
        goalBar = UITheme.ProgressBar(goal, 8f, UITheme.Brand, 150f);
        UITheme.TopLeft(goalBar.Track.rectTransform, 12f, 33f, 150f, 8f);
        goalSub = UITheme.Label(goal, "", UITheme.SizeSmall, UITheme.TextDim, false, TextAlignmentOptions.MidlineLeft, "Clock");
        UITheme.TopLeft(goalSub.rectTransform, 172f, 26f, 260f, 22f);
        goalTip = UITheme.Tooltip(goal.gameObject, "Quarter and target", "Corporate raises the order volume at every review. It only goes up.");

        // 5. Breaches
        breachBox = Group("Breaches", GoalX + GoalW + 12f, BreachW);
        breachBasePos = breachBox.anchoredPosition;
        var bl = breachLabel = UITheme.Label(breachBox, "Breaches", UITheme.SizeSmall, UITheme.TextDim, true, TextAlignmentOptions.MidlineLeft, "Label");
        UITheme.TopLeft(bl.rectTransform, 8f, 0f, 80f, 48f);
        breachTip = UITheme.Tooltip(breachBox.gameObject, "Breaches", "3 missed orders and Corporate replaces you.");
        for (int i = 0; i < 3; i++) AddSeal();
    }

    private static string ProductTag(ResourceType t) =>
        t == ResourceType.Meat ? "Cut" : t == ResourceType.Mince ? "Mnc" : t == ResourceType.Fillet ? "Fil" : t == ResourceType.Sausage ? "Sau" : "";

    private RectTransform Group(string name, float x, float w)
    {
        var img = UITheme.Box(groups != null ? groups : bar, name, UITheme.BgRaised, UITheme.RadiusMedium, true);
        UITheme.TopLeft(img.rectTransform, x, 8f, w, 48f);
        return img.rectTransform;
    }

    private Entry Chip(RectTransform group, ResourceType type, UIIcon icon, float x, float w, bool feed)
    {
        var box = UITheme.Box(group, "Chip " + type, UITheme.BgRow, UITheme.RadiusSmall, true);
        UITheme.TopLeft(box.rectTransform, x, 6f, w, 36f);
        Entry e;
        if (feed)
        {
            // [Fill][ 42][3:10]: identity word + count + time left. Never colour alone (ui-spec 5).
            var tag = UITheme.Label(box.rectTransform, FeedTag(type), UITheme.SizeSmall, FeedTint(FeedOf(type)), true, TextAlignmentOptions.MidlineLeft, "Tag");
            UITheme.TopLeft(tag.rectTransform, 6f, 0f, 40f, 36f);
            var v = UITheme.Label(box.rectTransform, "0", UITheme.SizeH2, UITheme.Text, true, TextAlignmentOptions.MidlineLeft, "Value");
            UITheme.TopLeft(v.rectTransform, 46f, 0f, 36f, 36f);
            e = new Entry { type = type, value = v, icon = null, box = box, tag = tag };
            e.sub = UITheme.Label(box.rectTransform, "", UITheme.SizeSmall, UITheme.TextDim, false, TextAlignmentOptions.MidlineRight, "Left");
            UITheme.TopLeft(e.sub.rectTransform, 80f, 0f, w - 84f, 36f);
            Entry captured = e;
            var relay = box.gameObject.AddComponent<UIPointerRelay>();
            relay.Click = () => BuyFromChip(captured);
        }
        else
        {
            var ic = UITheme.Icon(box.rectTransform, icon, 24f, UITheme.Text);
            UITheme.TopLeft(ic.rectTransform, 6f, 6f, 24f, 24f);
            var v = UITheme.Label(box.rectTransform, "0", UITheme.SizeH2, UITheme.Text, true, TextAlignmentOptions.MidlineLeft, "Value");
            UITheme.TopLeft(v.rectTransform, 32f, 0f, 36f, 36f);
            e = new Entry { type = type, value = v, icon = ic, box = box };
            // Product word under-the-icon substitute: a short name right of the count (the 24 px glyphs of Fresh Cuts
            // and Fillet are easy to confuse).
            var word = UITheme.Label(box.rectTransform, ProductTag(type), UITheme.SizeSmall, UITheme.TextDim, false, TextAlignmentOptions.MidlineRight, "Tag");
            UITheme.TopLeft(word.rectTransform, 66f, 0f, w - 68f, 36f);
        }
        e.tip = UITheme.Tooltip(box.gameObject, DefaultLabel(type), "");
        return e;
    }
}
