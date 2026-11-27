using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// Orders column (ui-spec 7.4), top right under the status bar. Built at runtime into <see cref="UIRoot"/> (HUD layer)
/// with the <see cref="UITheme"/> kit; nothing has to be wired in the scene.
///
/// Header: "ORDERS" + act line + <b>Deliver all</b> (V, earliest deadline first).
/// One paper card per order slot (stable: a card never jumps to the other slot):
///  1. product icon + "6 x Mince" and the reward,
///  2. client (offers: "Yours in m:ss" decline window, rule 3; arrived accepted: "no declines left", rule 4) and a have/need stock chip (check / warning / empty) - or, when nothing can make
///     the product, a warn chip "No plant makes Mince" that selects the plant (or starts placing one),
///  2b. one note line: the stakes hint on the first timed offers, otherwise the client's memo in italics,
///  3. deadline bar + m:ss timer, the order's one clock from arrival (offers: a feasibility chip "Make ~N in m:ss"; mandatory orders
///     show "no limit" without a bar; a pause glyph while the game is paused),
///  4. buttons: Accept / Decline (inline "Decline? Yes" confirm when declines are limited), or Deliver "4 of 6" / "6 (complete)" / disabled "Need Mince" with
///     the reason; a truck chip "Auto-ship from Dock" when a Shipping Dock is belted in and serves the order.
/// Urgent orders (&lt; 20 s) get a pulsing bad outline (outline alpha, never font size) and an hourglass.
/// Under the header a persistent warning line appears from Q2 while the farm has no Processing Plant (rule 6).
/// Corporate notices, breaches and offers go to the alert feed, breaches pips to the status bar.
/// Refresh is event driven plus 4 Hz for the timers (no per-frame string building).
/// </summary>
public class OrderUI : MonoBehaviour
{
    public static OrderUI Instance { get; private set; }

    [Header("References (optional)")]
    [SerializeField] private OrderManager manager;
    [Tooltip("Kept for old setups; the column always builds into UIRoot's HUD layer.")]
    [SerializeField] private Canvas canvas;
    [SerializeField] private TMP_FontAsset font;

    [Header("Layout")]
    [SerializeField] private float panelWidth = 340f;
    [SerializeField] private float cardHeight = 160f; // F05/F08: +24 for the note line under the client row
    [SerializeField] private Vector2 screenMargin = new Vector2(16f, 80f);

    [Header("Timing")]
    [Tooltip("Seconds left at which an accepted order turns urgent.")]
    [SerializeField] private float urgentSeconds = 20f;

    [Header("Audio (optional)")]
    [SerializeField] private AudioSource audioSource;
    [SerializeField] private AudioClip arriveClip, acceptClip, deliverClip, completeClip, missClip, urgentClip, deniedClip;

    private const float HeaderH = 44f, Gap = 8f, Pad = 12f;
    /// <summary>Card rows (top offsets inside a card).</summary>
    private const float NoteY = 66f, TimerY = 88f, ButtonsY = 118f;
    /// <summary>Short stakes line (one line at the minimum size); the full sentence is in its tooltip.</summary>
    private const string StakesShort = "Paid on completion · late = +1 strike";
    private const string StakesFull = "Paid on completion. Miss the deadline: delivered units are written off, +1 strike (3 = replaced).";
    /// <summary>Seconds between two feasibility estimates of the same order (the estimate walks every pen unit).</summary>
    private const float FeasibilityInterval = 0.5f;
    /// <summary>Card width: the column is <see cref="panelWidth"/> wide with 8 px inside margins.</summary>
    private float CardW => panelWidth - 16f;

    private class Card
    {
        public RectTransform Root;
        public Image Bg, Outline;
        public GameObject Content;
        public TextMeshProUGUI Empty;
        public Image ProductIcon;
        public TextMeshProUGUI Product, Reward, Client, Timer;
        public UIChip Stock, Hint;
        public UIButton HintButton;
        public UIProgressBar Bar;
        public Image TimerIcon;
        public UIButton Accept, Decline, Deliver;
        public UIChip DockChip, Feas;
        public TextMeshProUGUI Note;
        public UITooltip NoteTip, FeasTip;
        public UITooltip CardTip;
        public Order Order;
        public float Flash;
        public Color FlashColor;
        public string LastResult;
        public UIStatus LastResultStatus;
        public float LastResultTime;
        public bool UrgentPlayed;
        public float DeclineConfirmUntil = -1f;
        public float HighlightUntil = -1f;
        public bool Urgent;
    }

    private readonly List<Card> cards = new List<Card>();
    private RectTransform panel;
    private TextMeshProUGUI header, subHeader, boardWarn;
    private UITooltip boardWarnTip;
    private float boardWarnH = -1f;
    private UITooltip subTip;
    private UIButton deliverAll;
    private bool built;
    private float refreshT;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => Instance = null;

    /// <summary>The column's rect (other HUD parts lay out around it).</summary>
    public RectTransform Panel => panel;

    /// <summary>Flashes the card of an order (alert click, tutorial).</summary>
    public static void Highlight(Order o)
    {
        if (Instance == null || o == null) return;
        Card c = Instance.FindCard(o);
        if (c == null) return;
        c.HighlightUntil = Time.unscaledTime + 1.6f;
        c.Flash = 1f;
        c.FlashColor = UITheme.Brand;
    }

    private void Awake()
    {
        if (Instance == null) Instance = this;
    }

    private void Start()
    {
        if (manager == null) manager = OrderManager.Instance != null ? OrderManager.Instance : FindAnyObjectByType<OrderManager>();
        if (manager == null)
        {
            Debug.LogWarning("OrderUI: no OrderManager in scene, order board disabled.", this);
            enabled = false;
            return;
        }

        Build();

        manager.Changed += OnChanged;
        manager.OrderArrived += OnArrived;
        manager.OrderAccepted += OnAccepted;
        manager.OrderDelivered += OnDelivered;
        manager.OrderFulfilled += OnFulfilled;
        manager.OrderFailed += OnFailed;
        manager.OrderDeclined += OnDeclined;
        manager.DeclineRefused += OnDeclineRefused;
        SyncSlots();
        RefreshAll();
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
        if (panel != null) Destroy(panel.gameObject);
        if (manager == null) return;
        manager.Changed -= OnChanged;
        manager.OrderArrived -= OnArrived;
        manager.OrderAccepted -= OnAccepted;
        manager.OrderDelivered -= OnDelivered;
        manager.OrderFulfilled -= OnFulfilled;
        manager.OrderFailed -= OnFailed;
        manager.OrderDeclined -= OnDeclined;
        manager.DeclineRefused -= OnDeclineRefused;
    }

    private void OnChanged()
    {
        SyncSlots();
        RefreshAll();
    }

    // ---- slot bookkeeping (stable: a card never jumps to the other slot) ----

    private void SyncSlots()
    {
        if (!built) return;
        var open = manager.Orders;
        foreach (var c in cards)
            if (c.Order != null && !Contains(open, c.Order)) c.Order = null;
        foreach (var o in open)
        {
            if (FindCard(o) != null) continue;
            foreach (var c in cards)
                if (c.Order == null) { c.Order = o; c.UrgentPlayed = false; c.DeclineConfirmUntil = -1f; break; }
        }
    }

    private static bool Contains(IReadOnlyList<Order> list, Order o)
    {
        for (int i = 0; i < list.Count; i++) if (list[i] == o) return true;
        return false;
    }

    private Card FindCard(Order o)
    {
        foreach (var c in cards) if (c.Order == o) return c;
        return null;
    }

    // ---- refresh ----

    private void Update()
    {
        if (!built) return;
        float dt = Time.unscaledDeltaTime;

        refreshT -= dt;
        if (refreshT <= 0f) { refreshT = 0.25f; RefreshAll(); }

        // cheap per-frame animation: outline alpha and flash only (no strings, no font sizes)
        float t = Time.unscaledTime;
        foreach (var c in cards) Animate(c, t, dt);

        HandleKeys();
    }

    private void HandleKeys()
    {
        var kb = Keyboard.current;
        if (kb == null || InputGate.HotkeysBlocked) return;
        if (kb.ctrlKey.isPressed || kb.altKey.isPressed || kb.leftMetaKey.isPressed || kb.rightMetaKey.isPressed) return;
        var es = EventSystem.current;
        var sel = es != null ? es.currentSelectedGameObject : null;
        if (sel != null && sel.GetComponent<TMP_InputField>() != null && sel.GetComponent<TMP_InputField>().isFocused) return;
        if (kb[GameKeys.DeliverAll].wasPressedThisFrame && deliverAll != null) deliverAll.Press();
    }

    private void RefreshAll()
    {
        if (!built) return;
        int act = Mathf.Clamp(GameState.Act, 1, 3);
        string sub = act == 1 ? "Sunny Acres Provisions" : act == 2
            ? "volume x" + GameState.TargetMultiplier.ToString("0.0#", System.Globalization.CultureInfo.InvariantCulture)
            : "OVERDUE IS NOT AN OPTION";
        // Announced ratchet: the board shows the next multiplier and when it applies, before it hits.
        ActManager am = ActManager.Instance;
        bool announced = am != null && am.NextTargetAnnounced;
        if (announced)
            sub = "volume x" + am.NextTargetMultiplier.ToString("0.0#", System.Globalization.CultureInfo.InvariantCulture)
                + " in " + UITheme.Duration(am.ActTimeLeft);
        if (subHeader.text != sub) subHeader.text = sub;
        Color subColor = announced ? UITheme.Warn : UITheme.Brand;
        if (subHeader.color != subColor) subHeader.color = subColor;
        if (subTip != null)
        {
            subTip.Title = announced ? "Quarterly review" : "Orders";
            subTip.Body = announced
                ? "At the review Corporate raises every new order's volume to x" + am.NextTargetMultiplier.ToString("0.0#", System.Globalization.CultureInfo.InvariantCulture)
                  + " (now x" + GameState.TargetMultiplier.ToString("0.0#", System.Globalization.CultureInfo.InvariantCulture) + ")."
                : "Accepted orders must be delivered before their deadline. Three missed orders end the contract.";
        }

        int deliverable = 0;
        foreach (var o in manager.Orders) deliverable += manager.Deliverable(o);
        deliverAll.SetInteractable(deliverable > 0, $"No accepted order has stock waiting. Collect from the Butcher / Plant first ({GameKeys.Name(GameKeys.Action.CollectAll)}).");
        deliverAll.Tip.Body = deliverable > 0
            ? $"Hands {deliverable} units from stock to accepted orders, earliest deadline first."
            : "Hands farm stock to accepted orders, earliest deadline first.";

        RefreshBoardWarning();
        foreach (var c in cards) RefreshCard(c);
    }

    /// <summary>
    /// Rule 6: from Q2 Corporate orders every product, so a farm without a Processing Plant gets a persistent line under
    /// the header. Grows the column by the line's height and moves the cards down; hidden otherwise.
    /// </summary>
    private void RefreshBoardWarning()
    {
        if (boardWarn == null) return;
        string text = null;
        Color color = UITheme.Warn;
        if (manager.Running && manager.AcceptingOrders && GameState.Act >= 2 && GameState.Act <= 3 && !ProcessingPlant.AnyExists)
        {
            text = "No Processing Plant: Mince, Sausage and Fillet orders will fail";
            color = UITheme.Bad;
        }
        bool show = text != null;
        if (boardWarn.gameObject.activeSelf != show) boardWarn.gameObject.SetActive(show);
        float h = 0f;
        if (show)
        {
            if (boardWarn.text != text) boardWarn.text = text;
            if (boardWarn.color != color) boardWarn.color = color;
            float w = panelWidth - 2 * Pad;
            h = Mathf.Ceil(Mathf.Max(22f, boardWarn.GetPreferredValues(text, w, 0f).y + 4f));
            if (boardWarnTip != null)
                boardWarnTip.Body = "From Q2 Corporate orders every product. Click: place a plant (3).";
        }
        LayoutColumn(h);
    }

    /// <summary>Column height and card positions for a warning line of height <paramref name="warnH"/> (0 = none).</summary>
    private void LayoutColumn(float warnH)
    {
        if (Mathf.Approximately(warnH, boardWarnH)) return;
        boardWarnH = warnH;
        if (boardWarn != null) UITheme.TopLeft(boardWarn.rectTransform, Pad, HeaderH - 4f, panelWidth - 2 * Pad, Mathf.Max(1f, warnH));
        float top = HeaderH + (warnH > 0f ? warnH : 0f);
        panel.sizeDelta = new Vector2(panelWidth, top + cards.Count * (cardHeight + Gap) + 4f);
        for (int i = 0; i < cards.Count; i++)
            UITheme.TopLeft(cards[i].Root, 8f, top + i * (cardHeight + Gap), CardW, cardHeight);
    }

    private void RefreshCard(Card c)
    {
        Order o = c.Order;
        if (o == null)
        {
            c.Content.SetActive(false);
            c.Empty.gameObject.SetActive(true);
            bool recent = !string.IsNullOrEmpty(c.LastResult) && Time.unscaledTime - c.LastResultTime < 4f;
            string next = manager.Running && manager.FreeSlotsPending > 0 && manager.AcceptingOrders
                ? $"Next order in {Order.FormatTime(NextOfferFor(c))}"
                : manager.Running ? "Awaiting orders" : "No further orders.";
            string dim = ColorUtility.ToHtmlStringRGB(UITheme.TextDim);
            string text = recent
                ? $"<b><color=#{ColorUtility.ToHtmlStringRGB(UITheme.StatusColor(c.LastResultStatus))}>{c.LastResult}</color></b>\n<color=#{dim}>{next}</color>"
                : $"<color=#{dim}>{next}</color>";
            if (c.Empty.text != text) c.Empty.text = text;
            c.Bg.color = UITheme.BgRaised;
            c.CardTip.enabled = false;
            return;
        }

        c.Content.SetActive(true);
        c.Empty.gameObject.SetActive(false);
        c.CardTip.enabled = true;

        bool offered = o.State == OrderState.Offered;
        int stock = manager.Stock(o.Product);
        string product = Order.ProductName(o.Product);

        // row 1
        c.ProductIcon.sprite = UITheme.IconSprite(ProductIcon(o.Product));
        string prodText = $"{o.Amount} x {product}";
        if (c.Product.text != prodText) c.Product.text = prodText;
        string reward = UITheme.Money(o.Reward);
        if (c.Reward.text != reward) c.Reward.text = reward;

        // row 2: client + decline window (rule 3) or "no declines left" (rule 4) + stock chip, or the "cannot be produced" hint
        string client = o.Mandatory ? $"{o.Client}  ·  Mandatory, no deadline"
                      : offered ? $"<color=#{ColorUtility.ToHtmlStringRGB(UITheme.BadInk)}>Yours in {Order.FormatTime(o.OfferTimeLeft)}</color>  ·  {o.Client}"
                      : o.OfferWindow <= 0f ? $"{o.Client}  ·  no declines left"
                      : o.Client;
        if (c.Client.text != client) c.Client.text = client;

        string hint = ProducerHint(o, stock);
        bool showHint = hint != null;
        c.Hint.gameObject.SetActive(showHint);
        c.Client.gameObject.SetActive(!showHint);
        c.Stock.gameObject.SetActive(!showHint);
        if (showHint) c.Hint.Set(UIIcon.Warning, hint, UITheme.Warn);
        else
        {
            int need = o.Remaining;
            string have = $"{Mathf.Min(stock, 999)}/{need}";
            if (stock >= need) c.Stock.Set(UIIcon.Check, have, UITheme.Ok);
            else if (stock > 0) c.Stock.Set(UIIcon.Warning, have, UITheme.Warn);
            else c.Stock.Set(UIIcon.Idle, have, UITheme.TextDim);
        }

        // row 2b: one note line - stakes hint (first timed offers), mandatory countdown, or the memo in italics (F08)
        string note;
        FontStyles noteStyle = FontStyles.Normal;
        Color noteColor = UITheme.InkDim;
        string noteTitle, noteBody;
        if (o.Mandatory)
        {
            note = offered ? "No time limit. Accept when you are ready." : "No time limit - deliver when you are ready.";
            noteColor = UITheme.InkDim;
            noteTitle = "Mandatory first contract";
            noteBody = offered
                ? "Your first contract cannot be declined. It has no time limit: it never expires and cannot be missed."
                : "This contract has no deadline and cannot be missed. Deliver when you are ready.";
        }
        else if (offered && o.ShowStakesHint)
        {
            note = StakesShort;
            noteColor = UITheme.BadInk;
            noteTitle = "What is at stake";
            noteBody = StakesFull;
        }
        else
        {
            note = $"\"{o.Memo}\"";
            noteStyle = FontStyles.Italic;
            noteTitle = o.Client;
            noteBody = $"\"{o.Memo}\"";
        }
        if (c.Note.text != note) c.Note.text = note;
        if (c.Note.fontStyle != noteStyle) c.Note.fontStyle = noteStyle;
        if (c.Note.color != noteColor) c.Note.color = noteColor;
        if (c.NoteTip != null) { c.NoteTip.Title = noteTitle; c.NoteTip.Body = noteBody; }

        // row 3: bar + timer (offers: feasibility chip instead of the bar; mandatory accepted: "no limit", no bar)
        bool paused = GameSpeedUI.IsGamePaused;
        bool noLimit = o.Mandatory;   // the predefined first contract has no timer at all, offered or accepted
        bool showBar = !offered && !noLimit;
        if (c.Bar.Track.gameObject.activeSelf != showBar) c.Bar.Track.gameObject.SetActive(showBar);
        c.Bar.SetValue(o.TimeFraction);
        c.Urgent = !offered && !o.Mandatory && o.TimeLeft <= urgentSeconds;
        c.Bar.SetColor(c.Urgent ? UITheme.BadInk : o.TimeFraction < 0.5f ? UITheme.BrandDeep : UITheme.Info);
        string timer = noLimit ? "no limit" : Order.FormatTime(o.TimeLeft);   // rule 3: the one clock, offered and accepted
        if (c.Timer.text != timer) c.Timer.text = timer;
        float timerW = noLimit ? 120f : 64f;
        if (!Mathf.Approximately(c.Timer.rectTransform.sizeDelta.x, timerW))
            UITheme.TopLeft(c.Timer.rectTransform, Pad + (CardW - 2 * Pad) - timerW, TimerY, timerW, 28f);
        c.Timer.color = c.Urgent ? UITheme.BadInk : noLimit ? UITheme.InkDim : UITheme.Ink;
        bool icon = !noLimit && (paused || c.Urgent);
        if (c.TimerIcon.gameObject.activeSelf != icon) c.TimerIcon.gameObject.SetActive(icon);
        if (icon)
        {
            c.TimerIcon.sprite = UITheme.IconSprite(paused ? UIIcon.Pause : UIIcon.Hourglass);
            c.TimerIcon.color = paused ? UITheme.InkDim : UITheme.BadInk;
        }
        if (c.Urgent && !c.UrgentPlayed) { c.UrgentPlayed = true; Play(urgentClip); }

        // F05: feasibility chip on offers ("can I make this in time?")
        Feasibility feas = offered ? GetFeasibility(o) : null;
        c.Feas.gameObject.SetActive(feas != null);
        if (feas != null)
        {
            c.Feas.Set(feas.Icon, feas.Chip, feas.Color);
            if (c.FeasTip != null) { c.FeasTip.Title = feas.Title; c.FeasTip.Body = feas.Detail; }
        }

        // row 4: buttons
        c.Accept.gameObject.SetActive(offered);
        if (offered && c.Accept.Tip != null)
        {
            string acceptTip = o.Mandatory
                ? "Sign your first contract. It has no time limit and cannot be missed."
                : (o.ShowStakesHint ? StakesFull : "Take the order now: docks and plants start working for it. The clock already runs.");
            if (feas != null && !o.Mandatory) acceptTip += "\n" + feas.Line;
            c.Accept.Tip.Body = acceptTip;
        }
        bool canDecline = manager.DeclineAllowed(o);
        bool showDecline = offered && canDecline;
        c.Decline.gameObject.SetActive(showDecline);
        if (showDecline)
        {
            int left = manager.DeclinesRemaining;
            bool confirming = c.DeclineConfirmUntil > Time.unscaledTime;
            c.Decline.SetText(confirming ? "Sure? Yes" : left > 0 ? $"Decline ({left})" : "Decline");
            c.Decline.Tip.Body = left > 0
                ? $"Declines left this quarter: {left}. Declining is free."
                : "Pass on this offer. Declining is free.";
        }

        bool accepted = !offered;
        c.Deliver.gameObject.SetActive(accepted);
        string dockWhy = null;
        bool dock = accepted && DockServes(o, out dockWhy);
        c.DockChip.gameObject.SetActive(dock);
        if (accepted)
        {
            int canGive = manager.Deliverable(o);
            string label = canGive <= 0 ? $"Need {product}" :
                           canGive >= o.Remaining ? $"Deliver {canGive} (complete)" : $"Deliver {canGive} of {o.Remaining}";
            if (dock && canGive > 0) label = canGive >= o.Remaining ? $"Deliver {canGive}" : $"Deliver {canGive}/{o.Remaining}";
            c.Deliver.SetText(label);
            c.Deliver.SetInteractable(canGive > 0, NeedReason(o));
            float w = dock ? 150f : CardW - 2 * Pad;
            if (!Mathf.Approximately(c.Deliver.Rect.sizeDelta.x, w))
                c.Deliver.Rect.sizeDelta = new Vector2(w, 36f);
            c.Deliver.Tip.Body = canGive > 0
                ? $"Hands {canGive} {product} from farm stock to {o.Client}. Paid {UITheme.Money(o.Reward)} on completion."
                : null;
            if (dock)
            {
                c.DockChip.Set(UIIcon.Truck, "Auto-ship from Dock", UITheme.Info);
                var tip = c.DockChip.GetComponent<UITooltip>();
                if (tip != null) tip.Body = dockWhy;
            }
        }

        // outline + background (urgent pulse is animated per frame)
        c.CardTip.Title = $"{o.Amount} x {product} for {o.Client}";
        c.CardTip.Body = $"\"{o.Memo}\"\n{UITheme.Money(o.Reward)} on completion ({UITheme.Money(o.Amount > 0 ? o.Reward / (float)o.Amount : 0f)} per unit). " +
                         (o.Mandatory
                              ? (offered
                                  ? "Your first contract is mandatory: it has no time limit and cannot be declined."
                                  : "Your first contract is mandatory: it has no deadline and cannot be missed. Corporate is watching.")
                          : offered ? $"The clock started when the order arrived: {Order.FormatTime(o.TimeLeft)} left. " +
                                      $"Not declined within {Order.FormatTime(o.OfferTimeLeft)}, it is yours. " +
                                      (o.ShowStakesHint ? StakesFull : "A missed deadline is a breach.")
                                      + (feas != null ? "\n" + feas.Line : "")
                          : $"{o.Delivered}/{o.Amount} delivered, {Order.FormatTime(o.TimeLeft)} left. " +
                            (o.OfferWindow <= 0f ? "It arrived accepted: no declines left this quarter. " : "") + "A missed deadline is a breach.");
    }

    private void Animate(Card c, float t, float dt)
    {
        c.Flash = Mathf.Max(0f, c.Flash - dt * 1.5f);
        if (c.Order == null)
        {
            c.Outline.enabled = c.Flash > 0.01f;
            if (c.Outline.enabled) c.Outline.color = UITheme.WithAlpha(c.FlashColor, c.Flash);
            return;
        }
        bool offered = c.Order.State == OrderState.Offered;
        Color baseBg = offered ? Color.Lerp(UITheme.Paper, UITheme.Brand, 0.18f) : UITheme.Paper;
        c.Bg.color = Color.Lerp(baseBg, c.FlashColor, c.Flash * 0.35f);

        bool highlight = c.HighlightUntil > t;
        if (c.Urgent || highlight)
        {
            float speed = c.Order.TimeLeft < 10f ? 10f : 5f;
            float pulse = 0.55f + 0.45f * Mathf.Sin(t * speed);
            c.Outline.enabled = true;
            c.Outline.color = UITheme.WithAlpha(highlight ? UITheme.Brand : UITheme.Bad, pulse);
        }
        else if (c.Flash > 0.01f)
        {
            c.Outline.enabled = true;
            c.Outline.color = UITheme.WithAlpha(c.FlashColor, c.Flash);
        }
        else c.Outline.enabled = false;
    }

    /// <summary>"How do I make this?" for processed products nobody can make right now. Null when fine.</summary>
    private static string ProducerHint(Order o, int stock)
    {
        if (o.Product == ResourceType.Meat || stock >= o.Remaining) return null;
        if (!ProcessingPlant.AnyExists) return "No plant - build one (3)";
        foreach (ProcessingPlant p in ProcessingPlant.All)
            if (p != null && (p.Choice == PlantProduct.Auto || p.Product == o.Product)) return null;
        return $"No plant makes {ShortProduct(o.Product)} - set one";
    }

    private static string NeedReason(Order o)
    {
        string product = Order.ProductName(o.Product);
        if (o.Product == ResourceType.Meat)
            return Butcher.TotalStoredMeat > 0
                ? $"Fresh Cuts wait in the Butcher's cold store: Collect ({GameKeys.Name(GameKeys.Action.CollectAll)}), then deliver."
                : "Send ready units to the Butcher (or belt them), then collect the Fresh Cuts.";
        if (!ProcessingPlant.AnyExists) return $"{product} comes from a Processing Plant. Build one (3).";
        return $"{product}: Fresh Cuts -> Processing Plant set to {ShortProduct(o.Product)} or Auto -> Collect ({GameKeys.Name(GameKeys.Action.CollectAll)}) or a Dock.";
    }

    private static string ShortProduct(ResourceType t) =>
        t == ResourceType.Fillet ? "Fillet" : t == ResourceType.Sausage ? "Sausage" : t == ResourceType.Mince ? "Mince" : "Fresh Cuts";

    private static UIIcon ProductIcon(ResourceType t) =>
        t == ResourceType.Mince ? UIIcon.Mince : t == ResourceType.Fillet ? UIIcon.Fillet : t == ResourceType.Sausage ? UIIcon.Sausage : UIIcon.FreshCuts;

    /// <summary>True when a Shipping Dock is fed by a belt (or holds this product): it will deliver to the order by itself.</summary>
    private static bool DockServes(Order o, out string why)
    {
        why = null;
        int held = ShippingDock.TotalHeld(o.Product);
        bool belted = false;
        foreach (ShippingDock d in ShippingDock.All) if (d != null && d.HasInputBelt) { belted = true; break; }
        if (!belted && held <= 0) return false;
        int onBelts = ConveyorNetwork.CountOnBelts(o.Product);
        why = $"A Shipping Dock delivers belted {Order.ProductName(o.Product)} to this order by itself (earliest deadline first). " +
              $"At the dock: {held}. On belts: {onBelts}. You can still deliver farm stock by hand.";
        return true;
    }

    private void OnHintClicked(Card c)
    {
        if (c.Order == null) return;
        SelectOrPlacePlant();
    }

    /// <summary>No plant: start placing one. Otherwise select the first plant and frame it.</summary>
    private static void SelectOrPlacePlant()
    {
        var bs = FindAnyObjectByType<BuildingSystem>();
        if (!ProcessingPlant.AnyExists)
        {
            GameBootstrap gb = GameBootstrap.Instance;
            if (bs != null && gb != null && gb.PlantData != null && bs.ActivePlacement != gb.PlantData) bs.BeginPlacement(gb.PlantData);
            return;
        }
        ProcessingPlant plant = ProcessingPlant.All[0];
        Building b = plant != null ? plant.GetComponentInParent<Building>() : null;
        if (b == null) return;
        var sel = FindAnyObjectByType<BuildingSelection>();
        if (sel != null) sel.Select(b);
        if (CameraRig.Instance != null) CameraRig.Instance.JumpToScreen(b.transform.position, new Vector2(778f, 540f));
    }

    // ---- F05: feasibility estimate ("can the farm make this in time?") ----

    private class Feasibility
    {
        public float Stamp;         // unscaled time of the estimate
        public int OrderId;
        public string Chip, Title, Detail, Line;
        public UIIcon Icon;
        public Color Color;
    }

    private readonly Dictionary<int, Feasibility> feasCache = new Dictionary<int, Feasibility>();
    private readonly List<int> feasStale = new List<int>();
    /// <summary>Seconds between a unit reaching its harvest weight and its meat being usable (walk + Butcher).</summary>
    private const float HarvestMargin = 20f;
    private const float YieldBaseKg = 50f, MeatPerKg = 0.12f, YieldAtZeroHealth = 0.6f;

    /// <summary>Cached estimate for an offer, recomputed at most every <see cref="FeasibilityInterval"/> seconds.</summary>
    private Feasibility GetFeasibility(Order o)
    {
        float now = Time.unscaledTime;
        if (feasCache.TryGetValue(o.Id, out Feasibility f) && now - f.Stamp < FeasibilityInterval) return f;
        if (feasCache.Count > 8)
        {
            // forget closed orders
            feasStale.Clear();
            foreach (var kv in feasCache) if (!Contains(manager.Orders, kv.Value.OrderId)) feasStale.Add(kv.Key);
            foreach (int id in feasStale) feasCache.Remove(id);
        }
        f = ComputeFeasibility(o);
        f.Stamp = now;
        f.OrderId = o.Id;
        feasCache[o.Id] = f;
        return f;
    }

    private static bool Contains(IReadOnlyList<Order> list, int id)
    {
        for (int i = 0; i < list.Count; i++) if (list[i] != null && list[i].Id == id) return true;
        return false;
    }

    /// <summary>
    /// Rough supply of <paramref name="o"/>'s product within its deadline: stock, docks, belts, plant stores, plus the
    /// Fresh Cuts the farm can raise in time (stock, Butcher store and queue, hoppers, and pen units that reach their
    /// harvest weight on the current feed), converted through the plant recipe for processed products. Units other
    /// accepted orders still need are subtracted. Read-only, an estimate ("~").
    /// </summary>
    private Feasibility ComputeFeasibility(Order o)
    {
        var f = new Feasibility();
        string product = Order.ProductName(o.Product);
        int need = Mathf.Max(1, o.Remaining);
        if (o.Mandatory)
        {
            f.Chip = "No time limit";
            f.Icon = UIIcon.Check;
            f.Color = UITheme.Ok;
            f.Title = "Mandatory contract";
            f.Detail = "No deadline: deliver when the farm is ready.";
            f.Line = f.Detail;
            return f;
        }
        // Rule 3: the order's one clock runs from arrival
        float horizon = Mathf.Max(0f, o.TimeLeft);
        bool processed = OrderManager.IsProcessed(o.Product);
        if (processed && !ProcessingPlant.AnyExists)
        {
            f.Chip = "No plant";
            f.Icon = UIIcon.Blocked;
            f.Color = UITheme.Bad;
            f.Title = "Cannot be made";
            f.Detail = $"{product} needs a Processing Plant. Without one this order cannot be filled. Build one (3).";
            f.Line = $"Forecast: none - {product} needs a Processing Plant.";
            return f;
        }

        // Fresh Cuts the farm can have in hand within the horizon
        int meat = manager.Stock(ResourceType.Meat) + Butcher.TotalStoredMeat + ConveyorNetwork.CountOnBelts(ResourceType.Meat);
        foreach (Butcher b in Butcher.ActiveButchers)
        {
            if (b == null) continue;
            if (b.CurrentPig != null) meat += b.EstimateMeat(b.CurrentPig);
            foreach (LongPigData q in b.Queue) meat += b.EstimateMeat(q);
        }
        int penMeat = 0;
        float minKg = Butcher.MinSlaughterWeightKg;
        foreach (Pen pen in Pen.All)
        {
            if (pen == null || pen.IsPreview) continue;
            var sim = pen.GetComponent<PenSimulation>();
            float gain = sim != null && !sim.FeedShortage ? sim.GetFeedProfile(pen.Feed).weightGainPerMinute : 0f;
            float target = Mathf.Max(minKg, pen.AutoShipWeightKg);
            var pigs = pen.Pigs;
            for (int i = 0; i < pigs.Count; i++)
            {
                LongPigData pig = pigs[i];
                if (pig == null || !pig.Alive) continue;
                float secs = pig.Weight >= target ? 0f : gain > 0f ? (target - pig.Weight) / gain * 60f : float.PositiveInfinity;
                if (secs + HarvestMargin > horizon) continue;
                float kg = Mathf.Max(pig.Weight, target);
                float health = pig.Health <= 0f ? 1f : Mathf.Clamp01(pig.Health);
                penMeat += Mathf.Max(1, Mathf.FloorToInt(Mathf.Max(0f, kg - YieldBaseKg) * MeatPerKg * Mathf.Lerp(YieldAtZeroHealth, 1f, health)));
            }
        }
        meat += penMeat;

        int estimate;
        ProcessingPlant.Recipe recipe = null;
        if (!processed)
        {
            meat += ShippingDock.TotalHeld(ResourceType.Meat);
            estimate = meat - OtherDemandInMeat(o);
        }
        else
        {
            int direct = manager.Stock(o.Product) + ShippingDock.TotalHeld(o.Product) + ConveyorNetwork.CountOnBelts(o.Product);
            int lines = 0;
            float handLoad = 0f;
            foreach (ProcessingPlant p in ProcessingPlant.All)
            {
                if (p == null) continue;
                direct += p.StoredOf(o.Product);
                meat += p.InputMeat;
                if (recipe == null) recipe = p.GetRecipeFor(o.Product);
                if (p.Choice == PlantProduct.Auto || p.Product == o.Product) lines++;
                if (!p.HasInputBelt) handLoad = Mathf.Max(handLoad, p.HandLoadSeconds);   // BAL2: hand-loaded batches are slower
            }
            if (lines == 0) lines = 1; // a plant can be switched over
            int pool = Mathf.Max(0, meat - OtherDemandInMeat(o));
            int made = 0;
            if (recipe != null && recipe.MeatPerBatch > 0)
            {
                int byMeat = pool / recipe.MeatPerBatch;
                int byTime = Mathf.FloorToInt(Mathf.Max(0f, horizon - HarvestMargin) / Mathf.Max(0.1f, recipe.SecondsPerBatch + handLoad)) * lines;
                made = Mathf.Min(byMeat, byTime) * recipe.OutputPerBatch;
            }
            estimate = direct + made;
        }
        estimate = Mathf.Clamp(estimate, 0, 999);

        string time = Order.FormatTime(horizon);
        if (estimate >= need) { f.Icon = UIIcon.Check; f.Color = UITheme.Ok; }
        else if (estimate >= Mathf.CeilToInt(need * 0.6f)) { f.Icon = UIIcon.Warning; f.Color = UITheme.Warn; }
        else { f.Icon = UIIcon.Warning; f.Color = UITheme.Bad; }
        f.Chip = $"Make ~{estimate} in {time}";
        f.Title = "Forecast (estimate)";
        f.Line = $"Forecast: can make ~{estimate} of {need} {product} in {time}.";
        f.Detail = f.Line + " Counts stock, docks, belts, the Butcher, plant hoppers and pen units that reach their harvest weight in time on the current feed" +
                   (processed && recipe != null ? $", through the plant recipe ({recipe.MeatPerBatch} Fresh Cuts -> {recipe.OutputPerBatch} {ShortProduct(o.Product)}, {recipe.SecondsPerBatch:0.#}s a batch)" : "") +
                   ". Other accepted orders' needs are subtracted.";
        return f;
    }

    /// <summary>Fresh Cuts the OTHER accepted orders still need beyond their own product in stock.</summary>
    private int OtherDemandInMeat(Order self)
    {
        int sum = 0;
        foreach (Order other in manager.Orders)
        {
            if (other == null || other == self || other.State != OrderState.Accepted) continue;
            if (other.Product == ResourceType.Meat) { sum += other.Remaining; continue; }
            int shortfall = Mathf.Max(0, other.Remaining - manager.Stock(other.Product) - ShippingDock.TotalHeld(other.Product));
            if (shortfall <= 0) continue;
            ProcessingPlant.Recipe r = null;
            foreach (ProcessingPlant p in ProcessingPlant.All) if (p != null) { r = p.GetRecipeFor(other.Product); break; }
            if (r == null || r.OutputPerBatch <= 0) continue;
            sum += Mathf.CeilToInt(shortfall / (float)r.OutputPerBatch) * r.MeatPerBatch;
        }
        return sum;
    }

    private void OnDeclineClicked(Card c)
    {
        if (c.Order == null) return;
        bool limited = manager.DeclinesRemaining > 0;
        if (limited && c.DeclineConfirmUntil < Time.unscaledTime)
        {
            c.DeclineConfirmUntil = Time.unscaledTime + 3f;   // ask once: "Sure? Yes" for 3 s
            RefreshCard(c);
            return;
        }
        c.DeclineConfirmUntil = -1f;
        manager.Decline(c.Order);
    }

    private void DeliverAll()
    {
        var list = new List<Order>();
        foreach (var o in manager.Orders) if (o != null && o.State == OrderState.Accepted) list.Add(o);
        list.Sort((a, b) => a.TimeLeft.CompareTo(b.TimeLeft));
        int total = 0;
        foreach (var o in list) if (manager.Deliverable(o) > 0) total += manager.TryDeliver(o);
        if (total <= 0) deliverAll.Fail("Nothing to deliver yet.");
        RefreshAll();
    }

    private float NextOfferFor(Card c)
    {
        int emptyIndex = 0;
        foreach (var other in cards)
        {
            if (other == c) break;
            if (other.Order == null) emptyIndex++;
        }
        float t = manager.RefillIn(emptyIndex);
        return t >= 0f ? t : manager.NextOfferIn;
    }

    // ---- event feedback ----

    private void OnArrived(Order o)
    {
        SyncSlots();
        var c = FindCard(o);
        if (c != null) { c.Flash = 1f; c.FlashColor = UITheme.Brand; }
        Play(arriveClip);
        RefreshAll();
    }

    private void OnAccepted(Order o)
    {
        var c = FindCard(o);
        if (c != null) { c.Flash = 0.7f; c.FlashColor = UITheme.Info; }
        Play(acceptClip);
    }

    private void OnDelivered(Order o)
    {
        var c = FindCard(o);
        if (c != null) { c.Flash = 0.8f; c.FlashColor = UITheme.Ok; }
        Play(deliverClip);
    }

    private void OnFulfilled(Order o)
    {
        var c = FindCard(o);
        if (c != null)
        {
            c.Flash = 1f; c.FlashColor = UITheme.Ok;
            c.LastResult = $"Fulfilled  {UITheme.MoneyDelta(o.Reward)}"; c.LastResultStatus = UIStatus.Ready; c.LastResultTime = Time.unscaledTime;
        }
        Play(completeClip);
    }

    private void OnFailed(Order o)
    {
        var c = FindCard(o);
        if (c != null)
        {
            c.Flash = 1f; c.FlashColor = UITheme.Bad;
            c.LastResult = "CONTRACT BREACH LOGGED"; c.LastResultStatus = UIStatus.Missed; c.LastResultTime = Time.unscaledTime;
        }
        Play(missClip);
    }

    private void OnDeclined(Order o)
    {
        var c = FindCard(o);
        if (c != null) { c.LastResult = "Offer passed on."; c.LastResultStatus = UIStatus.Idle; c.LastResultTime = Time.unscaledTime; }
    }

    private void OnDeclineRefused(Order o)
    {
        var c = FindCard(o);
        if (c != null)
        {
            c.Flash = 1f; c.FlashColor = UITheme.Bad;
            if (c.Decline != null && c.Decline.isActiveAndEnabled) c.Decline.Fail(null);
        }
        Play(deniedClip);
    }

    private void Play(AudioClip clip)
    {
        if (audioSource != null && clip != null) audioSource.PlayOneShot(clip);
    }

    // ---- runtime UI construction ----

    private void Build()
    {
        if (font != null) UITheme.Font = font;
        RectTransform hud = UIRoot.Layer(UILayer.HUD);
        int slots = manager.SlotCount;
        float height = HeaderH + slots * (cardHeight + Gap) + 4f;

        var bg = UITheme.Panel(hud, "OrdersColumn", UIPanelStyle.Dark);
        panel = bg.rectTransform;
        UITheme.Place(panel, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-screenMargin.x, -screenMargin.y), new Vector2(panelWidth, height));
        UIRoot.Reserve(panel);

        header = UITheme.Label(panel, "ORDERS", UITheme.SizeH2, UITheme.Text, true, TextAlignmentOptions.TopLeft, "Header");
        UITheme.TopLeft(header.rectTransform, Pad, 4f, 200f, 24f);
        subHeader = UITheme.Label(panel, "", UITheme.SizeSmall, UITheme.Brand, false, TextAlignmentOptions.TopLeft, "Sub");
        UITheme.TopLeft(subHeader.rectTransform, Pad, 24f, 200f, 20f);
        subHeader.textWrappingMode = TextWrappingModes.NoWrap;
        subTip = UITheme.Tooltip(subHeader.gameObject, "Orders", "");
        subHeader.raycastTarget = true;

        // F02: persistent processing-line warning under the header (hidden until needed; see RefreshBoardWarning)
        boardWarn = UITheme.Label(panel, "", UITheme.SizeSmall, UITheme.Warn, true, TextAlignmentOptions.TopLeft, "PlantWarning", true);
        UITheme.TopLeft(boardWarn.rectTransform, Pad, HeaderH - 4f, panelWidth - 2 * Pad, 22f);
        boardWarnTip = UITheme.Tooltip(boardWarn.gameObject, "Processing line", "");
        var warnRelay = boardWarn.gameObject.AddComponent<UIPointerRelay>();
        warnRelay.Click = SelectOrPlacePlant;
        boardWarn.gameObject.SetActive(false);

        deliverAll = UITheme.Button(panel, "Deliver all", DeliverAll, UIIcon.None, GameKeys.Name(GameKeys.Action.DeliverAll), UIButtonStyle.Secondary,
            new Vector2(136f, 34f), "Hands farm stock to accepted orders, earliest deadline first.");
        UITheme.Place(deliverAll.Rect, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-8f, -5f), new Vector2(136f, 34f));

        for (int i = 0; i < slots; i++)
            cards.Add(BuildCard(i, 8f, HeaderH + i * (cardHeight + Gap)));

        built = true;
        boardWarnH = -1f;
        LayoutColumn(0f);
    }

    private Card BuildCard(int index, float x, float y)
    {
        var c = new Card();
        float w = CardW;
        c.Bg = UITheme.Box(panel, $"OrderCard{index + 1}", UITheme.Paper, UITheme.RadiusSmall, true);
        c.Root = c.Bg.rectTransform;
        UITheme.TopLeft(c.Root, x, y, w, cardHeight);
        c.CardTip = UITheme.Tooltip(c.Root.gameObject, "", "");

        var ol = UITheme.Rect(c.Root, "Outline");
        UITheme.Stretch(ol, -2f);
        c.Outline = ol.gameObject.AddComponent<Image>();
        c.Outline.sprite = UITheme.RoundedSprite(UITheme.RadiusMedium, 3);
        c.Outline.type = Image.Type.Sliced;
        c.Outline.raycastTarget = false;
        c.Outline.enabled = false;

        c.Empty = UITheme.Label(c.Root, "", UITheme.SizeBody, UITheme.TextDim, false, TextAlignmentOptions.Center, "Empty", true);
        UITheme.Stretch(c.Empty.rectTransform, 10f);
        c.Empty.richText = true;

        var content = UITheme.Rect(c.Root, "Content");
        UITheme.Stretch(content);
        c.Content = content.gameObject;
        float iw = w - 2 * Pad;

        // row 1
        c.ProductIcon = UITheme.Icon(content, UIIcon.Mince, 24f, UITheme.Ink);
        UITheme.TopLeft(c.ProductIcon.rectTransform, Pad, 13f, 24f, 24f);
        c.Product = UITheme.Label(content, "", UITheme.SizeH2, UITheme.Ink, true, TextAlignmentOptions.MidlineLeft, "Product");
        UITheme.TopLeft(c.Product.rectTransform, Pad + 30f, 12f, iw - 30f - 90f, 26f);
        c.Reward = UITheme.Label(content, "", UITheme.SizeH2, UITheme.BrandDeep, true, TextAlignmentOptions.MidlineRight, "Reward");
        UITheme.TopLeft(c.Reward.rectTransform, Pad + iw - 88f, 12f, 88f, 26f);
        c.Reward.color = Color.Lerp(UITheme.BrandDeep, UITheme.Ink, 0.35f); // readable on paper

        // row 2
        c.Client = UITheme.Label(content, "", UITheme.SizeSmall, UITheme.InkDim, false, TextAlignmentOptions.MidlineLeft, "Client");
        UITheme.TopLeft(c.Client.rectTransform, Pad, 42f, iw - 96f, 24f);
        c.Client.richText = true;
        c.Stock = UITheme.Chip(content, UIIcon.Check, "0/0", UITheme.Ok, true);
        var sr = (RectTransform)c.Stock.transform;
        sr.anchorMin = sr.anchorMax = sr.pivot = new Vector2(1f, 1f);
        sr.anchoredPosition = new Vector2(-Pad, -40f);
        UITheme.Tooltip(c.Stock.gameObject, "In stock / still needed", "Farm stock of this product against what the order still needs. Check = enough to complete.");

        c.Hint = UITheme.Chip(content, UIIcon.Warning, "", UITheme.Warn, true);
        var hr = (RectTransform)c.Hint.transform;
        hr.anchorMin = hr.anchorMax = hr.pivot = new Vector2(0f, 1f);
        hr.anchoredPosition = new Vector2(Pad, -40f);
        c.Hint.Background.raycastTarget = true;
        Card cap = c;
        var relay = c.Hint.gameObject.AddComponent<UIPointerRelay>();
        relay.Click = () => OnHintClicked(cap);
        UITheme.Tooltip(c.Hint.gameObject, "Nothing makes this product", "Click: select the plant (or start placing one). Set its production to this product or to Auto (follow open orders).");
        c.Hint.gameObject.SetActive(false);

        // row 2b: note line (stakes hint / memo)
        c.Note = UITheme.Label(content, "", UITheme.SizeSmall, UITheme.InkDim, false, TextAlignmentOptions.MidlineLeft, "Note");
        UITheme.TopLeft(c.Note.rectTransform, Pad, NoteY, iw, 20f);
        c.NoteTip = UITheme.Tooltip(c.Note.gameObject, "", "");

        // row 3
        c.Bar = UITheme.ProgressBar(content, 8f, UITheme.Info, iw - 96f);
        UITheme.TopLeft(c.Bar.Track.rectTransform, Pad, TimerY + 10f, iw - 96f, 8f);
        c.Bar.Track.color = UITheme.WithAlpha(UITheme.Ink, 0.15f);
        c.Feas = UITheme.Chip(content, UIIcon.Check, "", UITheme.Ok, true);
        var fr = (RectTransform)c.Feas.transform;
        fr.anchorMin = fr.anchorMax = fr.pivot = new Vector2(0f, 1f);
        fr.anchoredPosition = new Vector2(Pad, -TimerY);
        c.Feas.Background.raycastTarget = true;
        c.FeasTip = UITheme.Tooltip(c.Feas.gameObject, "Forecast (estimate)", "");
        c.Feas.gameObject.SetActive(false);
        c.TimerIcon = UITheme.Icon(content, UIIcon.Hourglass, 20f, UITheme.BadInk);
        UITheme.TopLeft(c.TimerIcon.rectTransform, Pad + iw - 86f, TimerY + 4f, 20f, 20f);
        c.TimerIcon.gameObject.SetActive(false);
        c.Timer = UITheme.Label(content, "", UITheme.SizeValue, UITheme.Ink, true, TextAlignmentOptions.MidlineRight, "Timer");
        UITheme.TopLeft(c.Timer.rectTransform, Pad + iw - 64f, TimerY, 64f, 28f);
        UITheme.Tooltip(c.Timer.gameObject, "Time left", "Time left to deliver. The clock starts when the order arrives and stops while the game is paused.");

        // row 4
        float by = ButtonsY;
        c.Accept = UITheme.Button(content, "Accept", () => { if (cap.Order != null) manager.Accept(cap.Order); }, UIIcon.Check,
            null, UIButtonStyle.Primary, new Vector2(172f, 36f), "Take the order. Paid on completion; a missed deadline is a breach.");
        UITheme.TopLeft(c.Accept.Rect, Pad, by, 172f, 36f);
        c.Decline = UITheme.Button(content, "Decline", () => OnDeclineClicked(cap), UIIcon.None, null, UIButtonStyle.Secondary,
            new Vector2(iw - 180f, 36f), "Pass on this offer.");
        UITheme.TopLeft(c.Decline.Rect, Pad + 180f, by, iw - 180f, 36f);

        c.Deliver = UITheme.Button(content, "Deliver", () => { if (cap.Order != null) manager.TryDeliver(cap.Order); }, UIIcon.None,
            null, UIButtonStyle.Secondary, new Vector2(iw, 36f));
        UITheme.TopLeft(c.Deliver.Rect, Pad, by, iw, 36f);
        c.Deliver.Tip.enabled = true;
        c.DockChip = UITheme.Chip(content, UIIcon.Truck, "Auto-ship from Dock", UITheme.Info, true);
        var dr = (RectTransform)c.DockChip.transform;
        dr.anchorMin = dr.anchorMax = dr.pivot = new Vector2(1f, 1f);
        dr.anchoredPosition = new Vector2(-Pad, -(by + 4f));
        UITheme.Tooltip(c.DockChip.gameObject, "Auto-ship from Dock", "");
        c.DockChip.gameObject.SetActive(false);

        content.gameObject.SetActive(false);
        return c;
    }
}
