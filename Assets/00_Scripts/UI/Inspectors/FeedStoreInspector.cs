using TMPro;
using UnityEngine;

/// <summary>
/// Feed Store view (ui-spec 7.8 "Feed Store view"; replaces the bottom-centre shop: audit A1-4, B2-1, B8-1, B8-3, D5-1).
/// One row per feed: name, exact effect, stock + how long it lasts at the current burn, price per sack with the act's
/// supplier adjustment, and +1 / +5 / +10 sack buttons. Digits no longer buy here (they belong to the build bar).
/// </summary>
public class FeedStoreInspector : InspectorView
{
    public override BuildingKind Kind => BuildingKind.FeedStore;
    public override bool HasFooter => false;

    private FeedStore store;
    private TextMeshProUGUI adjust;
    private readonly FeedRow[] rows = new FeedRow[3];
    private UIToggle standing;
    private UIStepper standingMinutes;
    private TextMeshProUGUI standingLine;
    private UIButton topUpNow;

    private class FeedRow
    {
        public FeedType Type;
        public TextMeshProUGUI Name, Price, Effect, Stock;
        public UIButton Buy1, Buy5, Buy10;
    }

    protected override void Build()
    {
        var head = Section("Feed sacks", out _);
        adjust = Text(head, "", UITheme.SizeSmall, UITheme.Warn, false, true);
        UITheme.Tooltip(adjust.gameObject, "Supplier adjustment", "Feed prices rise with every quarter. Part of the targets Corporate sets.");
        for (int i = 0; i < 3; i++) rows[i] = CreateRow(head, (FeedType)i);
        Text(head, "Pens eat from farm stock. Choose each pen's feed in its inspector.", UITheme.SizeSmall, UITheme.TextDim, false, true);

        // Standing order (feed automation): the farm never starves while you look away.
        var auto = Section("Standing order", out _);
        standing = UITheme.Toggle(auto, "Keep every pen fed", FeedStandingOrder.Enabled, on => { FeedStandingOrder.Enabled = on; Shell.MarkDirty(); },
            null, "Buys a sack whenever a feed that a pen eats would run out within the time below. " +
                  "Buys sacks at the normal price. Stops when the budget is empty.", 436f);
        var row = HRow(auto, UITheme.SecondaryHeight);
        Text(row, "Keep stock for", UITheme.SizeSmall, UITheme.TextDim, false, false, -1f, 1f);
        standingMinutes = UITheme.Stepper(row, FeedStandingOrder.TargetMinutes, FeedStandingOrder.MinTargetMinutes, FeedStandingOrder.MaxTargetMinutes, 1f,
            v => { FeedStandingOrder.TargetMinutes = Mathf.RoundToInt(v); Shell.MarkDirty(); }, v => Mathf.RoundToInt(v) + " min");
        standingLine = Text(auto, "", UITheme.SizeSmall, UITheme.TextDim, false, true);
        topUpNow = UITheme.Button(auto, "Top up all now", () => FeedStandingOrder.TopUpNow(topUpNow), UIIcon.Plus,
            "Shift+" + GameKeys.Name(GameKeys.Action.RestockAll), UIButtonStyle.Secondary, null,
            "Buys every feed in use up to the time above (at least 3 min) once, at the plain sack price.");
    }

    private FeedRow CreateRow(Transform parent, FeedType type)
    {
        var row = new FeedRow { Type = type };
        var box = UITheme.Box(parent, "Feed " + type, UITheme.BgRow, UITheme.RadiusSmall, true);
        UITheme.VStack(box.rectTransform, 4f, new RectOffset(10, 10, 8, 8));
        UITheme.Tooltip(box.gameObject, InspectorNames.Feed(type), () => FeedStats.Effect(type) + "\n" + FeedStats.SideEffect(type)
            + "\nFarm burn: " + Mathf.RoundToInt(FeedStats.BurnPerMinute(type)) + " rations/min");

        var top = HRow(box.transform, 28f);
        UITheme.Icon(top, UIIcon.Sack, UITheme.IconInline, type == FeedType.GrowMax ? UITheme.Ok : UITheme.Text);
        row.Name = Text(top, InspectorNames.Feed(type), UITheme.SizeH2, UITheme.Text, true, false, -1f, 1f);
        row.Price = Text(top, "", UITheme.SizeBody, UITheme.Text, true, false, 140f, -1f, TextAlignmentOptions.MidlineRight);

        row.Effect = Text(box.transform, "", UITheme.SizeSmall, UITheme.TextDim, false, true);

        var bottom = HRow(box.transform, 36f, 6f);
        row.Stock = Text(bottom, "", UITheme.SizeSmall, UITheme.Text, false, false, -1f, 1f);
        row.Buy1 = UITheme.Button(bottom, "+1", () => Buy(row, 1, row.Buy1), UIIcon.None, null, UIButtonStyle.Secondary, new Vector2(60f, 36f));
        row.Buy5 = UITheme.Button(bottom, "+5", () => Buy(row, 5, row.Buy5), UIIcon.None, null, UIButtonStyle.Secondary, new Vector2(60f, 36f));
        row.Buy10 = UITheme.Button(bottom, "+10", () => Buy(row, 10, row.Buy10), UIIcon.None, null, UIButtonStyle.Secondary, new Vector2(64f, 36f));
        return row;
    }

    public override void Bind(BuildingRef r) { base.Bind(r); store = r.Store; }
    public override void Unbind() { store = null; base.Unbind(); }

    public override void Refresh()
    {
        if (store == null) return;
        float mult = store.PriceMultiplier;
        bool up = mult > 1.001f;
        SetActive(adjust, up);
        if (up) Set(adjust, "+" + Mathf.RoundToInt((mult - 1f) * 100f) + "% supplier adjustment this quarter");
        int money = Money;
        foreach (var row in rows)
        {
            int idx = store.IndexOf(row.Type);
            var offer = store.GetOffer(idx);
            int price = store.GetSackPrice(idx);
            int units = offer != null ? offer.sackSize : 10;
            Set(row.Price, UITheme.Money(price) + " / sack");
            Set(row.Effect, "+" + units + " rations per sack. " + store.GetDescription(idx));
            int stock = FeedStats.Stock(row.Type);
            float secs = FeedStats.SecondsLeft(row.Type);
            Set(row.Stock, stock + " in stock, " + FeedStats.TimeLeftText(secs));
            SetColor(row.Stock, stock <= 0 && !float.IsInfinity(secs) ? UITheme.Bad : secs < 120f ? UITheme.Warn : UITheme.Text);
            SetBuy(row.Buy1, 1, price, units, money, row.Type);
            SetBuy(row.Buy5, 5, price, units, money, row.Type);
            SetBuy(row.Buy10, 10, price, units, money, row.Type);
        }

        if (standing.IsOn != FeedStandingOrder.Enabled) standing.SetIsOn(FeedStandingOrder.Enabled, false);
        if (!Mathf.Approximately(standingMinutes.Value, FeedStandingOrder.TargetMinutes)) standingMinutes.SetValue(FeedStandingOrder.TargetMinutes, false);
        var sbl = new System.Text.StringBuilder();
        sbl.Append("Auto price: ");
        for (int i = 0; i < 3; i++)
        {
            if (i > 0) sbl.Append(", ");
            FeedType ft = (FeedType)i;
            sbl.Append(InspectorNames.FeedShort(ft)).Append(' ').Append(UITheme.Money(FeedStandingOrder.StandingPrice(store, ft)));
        }
        sbl.Append(" per sack.");
        if (FeedStandingOrder.SacksThisRun > 0)
            sbl.Append("\nAuto-bought this run: ").Append(FeedStandingOrder.SacksThisRun).Append(" sacks, ").Append(UITheme.Money(FeedStandingOrder.SpentThisRun)).Append('.');
        Set(standingLine, sbl.ToString());
    }

    private static void SetBuy(UIButton b, int sacks, int price, int units, int money, FeedType type)
    {
        b.SetInteractable(money >= price, "Need " + UITheme.Money(price - money) + " more for one sack.");
        b.Tip.Title = "+" + sacks + (sacks == 1 ? " sack of " : " sacks of ") + InspectorNames.Feed(type);
        b.Tip.Body = "+" + units * sacks + " rations for " + UITheme.Money(price * sacks) + (sacks > 1 ? ". Buys as many as the budget covers." : ".");
        b.Tip.enabled = true;
    }

    private void Buy(FeedRow row, int sacks, UIButton at)
    {
        if (store == null) return;
        var r = store.TryBuy(row.Type, sacks);
        switch (r.Status)
        {
            case FeedStore.PurchaseStatus.Bought:
                Ok("+" + r.Units + " " + InspectorNames.Feed(row.Type) + " (-" + UITheme.Money(r.Spent) + ").");
                break;
            case FeedStore.PurchaseStatus.PartiallyBought:
                Ok("+" + r.Units + " " + InspectorNames.Feed(row.Type) + " (-" + UITheme.Money(r.Spent) + "). Budget covered " + r.Sacks + " of " + sacks + ".");
                break;
            case FeedStore.PurchaseStatus.TooPoor:
                Fail(at, "Need " + UITheme.Money(Mathf.Max(1, r.Shortfall)) + " more.");
                break;
            default:
                Fail(at, "The supplier is not answering.");
                break;
        }
        Shell.MarkDirty();
    }
}
