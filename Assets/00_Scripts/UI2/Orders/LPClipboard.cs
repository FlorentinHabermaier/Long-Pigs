using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// One order clipboard (plan 1.4), child module of <see cref="LPOrderBoard"/> ("Clipboard 0", "Clipboard 1").
/// Pure view: the board assigns the order, every rule lives in OrderManager.
/// Prefab layout: the module object is a design frame stretched over the board; inside it the inactive "Slide" rect sits at
/// the SHOWN pose (top-right anchor, pivot top-left, drawn at scale 0.85) and carries the CanvasGroup. It slides
/// up by <see cref="hiddenLift"/> behind the products board to hide and back down to its baked pose to show.
/// "Slide" > "Body" (centre pivot; shaken / punched) > paper, two product rows, reward, offer and accepted widgets.
/// Body layout = design px relative to the clipboard's top-left (262 x 367, Clipboard.png at scale 0.571).
/// </summary>
[DisallowMultipleComponent]
public class LPClipboard : MonoBehaviour
{
    // ------------------------------------------------------------------------------------------------ behaviour
    private const float SlideInSeconds = 0.35f, SlideOutSeconds = 0.28f;
    /// <summary>[added] the accepted timer turns red below this many seconds.</summary>
    private const float HurrySeconds = 15f;

    // ------------------------------------------------------------------------------------------------ baked references
    [SerializeField] private RectTransform slide;
    [SerializeField] private CanvasGroup group;
    [SerializeField] private RectTransform body;
    [SerializeField] private Image paper;
    [SerializeField] private TextMeshProUGUI[] rowTexts;
    [SerializeField] private Image[] rowIcons;
    [SerializeField] private TextMeshProUGUI reward;
    [SerializeField] private TextMeshProUGUI offerTimer;
    [SerializeField] private LPButton decline;
    [SerializeField] private LPButton accept;
    [SerializeField] private LPBar offerBar;
    [SerializeField] private TextMeshProUGUI acceptedTimer;
    [SerializeField] private LPButton ship;
    [Tooltip("Design px the clipboard rises from its baked (shown) pose to hide behind the products board.")]
    [SerializeField] private float hiddenLift = 345f;

    // ------------------------------------------------------------------------------------------------ runtime state
    private LPRestPose slideRest;          // captured on the first Show: the slide never moves before that
    private bool slideRestCaptured;
    private Color[] rowRestColors;
    private Color acceptedTimerRestColor;
    private ResourceType[] rowProducts;
    private string[] lastRowKeys;
    private string lastOfferTimer, lastAcceptedTimer;
    private int lastReward = int.MinValue;
    private bool shownAccepted;
    private bool shipLookReady;

    public Order Order { get; private set; }
    /// <summary>True while sliding up (the shown order is on its way out).</summary>
    public bool Leaving { get; private set; }
    /// <summary>True when the slot holds nothing and the clipboard is fully up: the board may assign a new order.</summary>
    public bool Free => Order == null && !Leaving;

    public LPButton AcceptButton => accept;
    public LPButton DeclineButton => decline;
    public LPButton ShipButton => ship;

    /// <summary>Raised when the player clicks a button (the board forwards to OrderManager).</summary>
    public Action<LPClipboard> AcceptClicked, DeclineClicked, ShipClicked, ShipRefused;

    // ================================================================================================ runtime

    private void Awake()
    {
        Wire();
    }

    private void Wire()
    {
        rowRestColors = new Color[rowTexts.Length];
        for (int k = 0; k < rowTexts.Length; k++) rowRestColors[k] = rowTexts[k].color;
        acceptedTimerRestColor = acceptedTimer.color;
        rowProducts = new ResourceType[rowTexts.Length];
        lastRowKeys = new string[rowTexts.Length];

        decline.OnClick = () => DeclineClicked?.Invoke(this);
        accept.OnClick = () => AcceptClicked?.Invoke(this);
        ship.OnClick = OnShipClick;
        LPTooltip.Attach(paper.gameObject, TooltipText);
        LPTooltip.Attach(ship.gameObject, () => Order == null ? null
            : shipLookReady ? "Ship this order (" + GameKeys.Name(GameKeys.ShipAll) + " ships all ready)" : "Not ready - missing " + MissingText(Order));

        SetInteractive(false);
        slide.gameObject.SetActive(false);
    }

    // ================================================================================================ show / hide

    /// <summary>Puts <paramref name="o"/> on this clipboard and slides it down (0.35 s, ease-out back).</summary>
    public void Show(Order o)
    {
        Order = o;
        Leaving = false;
        for (int k = 0; k < lastRowKeys.Length; k++) lastRowKeys[k] = null;
        lastOfferTimer = lastAcceptedTimer = null;
        lastReward = int.MinValue;
        shownAccepted = o != null && o.State == OrderState.Accepted;
        SetAcceptedLayout(shownAccepted);
        Refresh(true);
        if (!slideRestCaptured)
        {
            slideRest = LPRestPose.Of(slide);
            slideRestCaptured = true;
        }
        slide.gameObject.SetActive(true);
        SetInteractive(true);
        LPAnim.SlideIn(slide, slideRest, new Vector2(0f, hiddenLift), SlideInSeconds);
    }

    /// <summary>Slides the clipboard up behind the board (a completed order punches first); the slot is free once it is up.</summary>
    public void Hide(bool completed)
    {
        if (Leaving) return;
        Leaving = true;
        SetInteractive(false);
        LPTooltip.HideNow();
        Action slideUp = () =>
        {
            if (this == null) return;
            LPAnim.SlideOut(slide, slideRest, new Vector2(0f, hiddenLift), SlideOutSeconds, LPEase.InBack, () =>
            {
                if (this == null) return;
                Order = null;
                Leaving = false;
                slide.gameObject.SetActive(false);
            });
        };
        if (completed)
        {
            LPAnim.Punch(body, 1.08f, 0.22f);
            LPAnim.Delay(this, 0.22f, slideUp);
        }
        else slideUp();
    }

    /// <summary>Short horizontal shake of the clipboard (refused ship, V with nothing ready).</summary>
    public void Shake()
    {
        if (!slide.gameObject.activeInHierarchy) return;
        LPAnim.Shake(body, 8f, 0.35f);
    }

    private void SetInteractive(bool on)
    {
        group.blocksRaycasts = on;
        group.interactable = on;
    }

    // ================================================================================================ per-frame view

    /// <summary>Called by the board every frame while an order is shown.</summary>
    public void Refresh(bool force = false)
    {
        Order o = Order;
        if (o == null || Leaving) return;

        bool accepted = o.State == OrderState.Accepted;
        if (accepted != shownAccepted)
        {
            shownAccepted = accepted;
            SetAcceptedLayout(accepted);
            for (int k = 0; k < lastRowKeys.Length; k++) lastRowKeys[k] = null;
            LPAnim.Punch(body, 1.05f, 0.18f);
            force = true;
        }

        RefreshRows(o, accepted, force);

        // ---- reward
        if (force || o.Reward != lastReward)
        {
            lastReward = o.Reward;
            reward.text = "Pays " + LPNames.Money(o.Reward);
        }

        // ---- timers / buttons
        bool timed = !o.Mandatory;
        if (!accepted)
        {
            SetActive(offerTimer, timed);
            SetActive(offerBar, timed && o.OfferWindow > 0f);
            SetActive(decline, timed);
            if (timed)
            {
                string t = LPNames.Time(o.TimeLeft);
                if (t != lastOfferTimer) { lastOfferTimer = t; offerTimer.text = t; }
                if (o.OfferWindow > 0f) offerBar.Value = Mathf.Clamp01(o.OfferTimeLeft / o.OfferWindow);
            }
        }
        else
        {
            SetActive(acceptedTimer, timed);
            if (timed)
            {
                string t = LPNames.Time(o.TimeLeft);
                if (t != lastAcceptedTimer)
                {
                    lastAcceptedTimer = t;
                    acceptedTimer.text = t;
                    acceptedTimer.color = o.TimeLeft <= HurrySeconds ? LPStyle.Bad : acceptedTimerRestColor;
                }
            }

            bool canShip = OrderManager.Instance != null && OrderManager.Instance.CanShip(o);
            if (force || canShip != shipLookReady)
            {
                bool becameReady = canShip && !shipLookReady;
                shipLookReady = canShip;
                ship.SetSprite(canShip ? LPSprites.BtnAcceptShip : LPSprites.BtnShipGrey);
                if (becameReady && !force) ship.Pulse();
            }
        }
    }

    /// <summary>Product rows: "5x" while offered (baked colour), "ready/needed" in good / bad colour once accepted.</summary>
    private void RefreshRows(Order o, bool accepted, bool force)
    {
        var lines = o.Lines;
        int n = lines != null ? Mathf.Min(lines.Count, rowTexts.Length) : 0;
        for (int k = 0; k < rowTexts.Length; k++)
        {
            bool on = k < n;
            SetActive(rowTexts[k], on);
            SetActive(rowIcons[k], on);
            if (!on) continue;
            OrderLine line = lines[k];
            if (force || rowProducts[k] != line.Product)
            {
                rowProducts[k] = line.Product;
                LPKit.SwapSprite(rowIcons[k], LPNames.ProductIcon(line.Product));
            }

            string txt;
            Color color;
            if (accepted)
            {
                int ready = Mathf.Clamp(line.Ready, 0, line.Amount);
                bool done = ready >= line.Amount;
                txt = ready + "/" + line.Amount;
                color = done ? LPStyle.Good : LPStyle.Bad;
            }
            else
            {
                txt = line.Amount + "x";
                color = rowRestColors[k];
            }
            string key = txt + (accepted ? "|a" : "|o");
            if (key == lastRowKeys[k]) continue;
            lastRowKeys[k] = key;
            rowTexts[k].text = txt;
            rowTexts[k].color = color;
        }
    }

    private void SetAcceptedLayout(bool accepted)
    {
        SetActive(offerTimer, !accepted);
        SetActive(offerBar, !accepted);
        SetActive(decline, !accepted);
        SetActive(accept, !accepted);
        SetActive(acceptedTimer, accepted);
        SetActive(ship, accepted);
        shipLookReady = false;
        if (accepted) ship.SetSprite(LPSprites.BtnShipGrey);
    }

    private static void SetActive(Component c, bool on)
    {
        if (c.gameObject.activeSelf != on) c.gameObject.SetActive(on);
    }

    // ================================================================================================ input

    private void OnShipClick()
    {
        Order o = Order;
        if (o == null || Leaving) return;
        var om = OrderManager.Instance;
        if (om != null && om.CanShip(o)) ShipClicked?.Invoke(this);
        else
        {
            Shake();
            ShipRefused?.Invoke(this);
        }
    }

    // ================================================================================================ texts

    /// <summary>"2 SAUSAGE, 1 STEAK" - what is still missing to ship (amount - ready per line).</summary>
    public static string MissingText(Order o)
    {
        if (o == null || o.Lines == null) return "";
        var sb = new System.Text.StringBuilder();
        foreach (OrderLine line in o.Lines)
        {
            int miss = line.Amount - Mathf.Clamp(line.Ready, 0, line.Amount);
            if (miss <= 0) continue;
            if (sb.Length > 0) sb.Append(", ");
            sb.Append(miss).Append(' ').Append(LPNames.ProductName(line.Product).ToUpperInvariant());
        }
        return sb.ToString();
    }

    private string TooltipText()
    {
        Order o = Order;
        if (o == null) return null;
        var sb = new System.Text.StringBuilder();
        if (!string.IsNullOrEmpty(o.Client)) sb.Append("<b>").Append(o.Client).Append("</b>");
        if (!string.IsNullOrEmpty(o.Memo))
        {
            if (sb.Length > 0) sb.Append('\n');
            sb.Append("<i>").Append(o.Memo).Append("</i>");
        }
        if (sb.Length > 0) sb.Append('\n');
        sb.Append("Pays ").Append(LPNames.Money(o.Reward)).Append(" when shipped");
        if (o.Mandatory) sb.Append("\nFirst contract: no deadline");
        return sb.ToString();
    }
}
