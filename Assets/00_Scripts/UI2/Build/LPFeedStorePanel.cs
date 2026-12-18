using System;
using TMPro;
using UnityEngine;

/// <summary>
/// Feed Store panel (plan 1.6, design "UI - Interaction.png"): two rows inside the Interaction_Box, Feed on top, GrowMax
/// below. Each row = a dark price tile (icon + unit price from the FeedCatalog) and three honey buttons 1x / 5x / 10x that buy that many units
/// through <see cref="FeedStore.TryBuy(FeedType,int)"/> (partial buy when money is short; with not even one unit
/// affordable the HUD shows "NOT ENOUGH MONEY" via ResourceManager.SpendFailed). Feed is never bought automatically.
/// Baked child "FeedStore" of the BuildingPanel prefab (absolute 1920x1080 design px).
/// Tutorial targets: <see cref="LPTargets.FeedBuy"/> ("panel.feed.feed.5", "panel.feed.growmax.1" ...).
/// </summary>
public class LPFeedStorePanel : LPBuildingPanel
{
    private static readonly FeedType[] Feeds = { FeedType.Standard, FeedType.GrowMax };
    /// <summary>Units per button (index = button of a row).</summary>
    private static readonly int[] Amounts = { 1, 5, 10 };

    /// <summary>The floating "+5" rises this far (canvas px) from its baked spot while it fades.</summary>
    private const float GainRise = 36f;

    [Serializable]
    private sealed class Row
    {
        public FeedType Feed;
        public RectTransform Tile;
        public TextMeshProUGUI Price;
        public LPButton[] Buttons;          // index = Amounts
        public TextMeshProUGUI Gain;
        public CanvasGroup GainGroup;

        [NonSerialized] public LPRestPose GainRest;
        [NonSerialized] public int ShownPrice = -1;
    }

    [SerializeField] private Row[] rows;
    private int lastMoney = int.MinValue;

    public override BuildingKind Kind => BuildingKind.FeedStore;

    protected override void Wire()
    {
        foreach (var row in rows)
        {
            FeedType feed = row.Feed;
            row.GainRest = LPRestPose.Of(row.Gain.rectTransform);
            LPTooltip.Attach(row.Tile.gameObject, () => TileTooltip(feed));
            for (int i = 0; i < row.Buttons.Length; i++)
            {
                LPButton b = row.Buttons[i];
                int n = Amounts[i];
                b.OnClick = () => Buy(feed, n);
                b.OnDisabledClick = () => Buy(feed, n);   // still try: the shortfall feedback comes from the purchase
                LPTooltip.Attach(b.gameObject, () => ButtonTooltip(feed, n));
                LPUI.RegisterTarget(LPTargets.FeedBuy(feed, n), b.Rect);
            }
        }
    }

    // ------------------------------------------------------------------------------------------------ life cycle

    public override void Bind(Building building)
    {
        lastMoney = int.MinValue;
        foreach (var row in rows)
        {
            row.ShownPrice = -1;
            StopGain(row);
        }
        Tick();
    }

    public override void Tick()
    {
        FeedStore store = Store;
        int money = Services.Resources != null ? Services.Resources.Get(ResourceType.Money) : 0;
        bool moneyChanged = money != lastMoney;
        lastMoney = money;

        foreach (var row in rows)
        {
            int price = store != null ? store.UnitPrice(row.Feed) : 0;
            if (price != row.ShownPrice)
            {
                row.ShownPrice = price;
                row.Price.text = LPNames.Money(price);
                moneyChanged = true;
            }
            if (!moneyChanged) continue;
            // a button is "live" while at least one unit is affordable (more than that = partial buy)
            bool any = store != null && price > 0 ? money >= price : store != null;
            foreach (var b in row.Buttons) b.Interactable = any;
        }
    }

    public override void Unbind()
    {
        foreach (var row in rows) StopGain(row);
    }

    // ------------------------------------------------------------------------------------------------ buying

    private FeedStore Store
    {
        get
        {
            if (Ref != null && Ref.Store != null) return Ref.Store;
            return FeedStore.Primary;
        }
    }

    private void Buy(FeedType feed, int units)
    {
        FeedStore store = Store;
        if (store == null) return;
        FeedStore.PurchaseResult r = store.TryBuy(feed, units);
        bool ok = r.Status == FeedStore.PurchaseStatus.Bought || r.Status == FeedStore.PurchaseStatus.PartiallyBought;
        Row row = RowOf(feed);
        if (row == null) return;
        if (ok)
        {
            LPAnim.Punch(row.Tile, 1.1f, 0.25f);
            ShowGain(row, "+" + r.Units);
        }
        else
        {
            LPAnim.Shake(row.Tile, 6f, 0.3f);
        }
        lastMoney = int.MinValue;   // refresh affordability now
    }

    private static void StopGain(Row row)
    {
        LPAnim.Stop(row.GainGroup);
        row.GainRest.Apply(row.Gain.rectTransform);
        row.GainGroup.alpha = 0f;
    }

    private Row RowOf(FeedType feed)
    {
        foreach (var row in rows) if (row.Feed == feed) return row;
        return null;
    }

    private static void ShowGain(Row row, string text)
    {
        row.Gain.text = text;
        RectTransform rt = row.Gain.rectTransform;
        row.GainRest.Apply(rt);
        row.GainGroup.alpha = 1f;
        LPAnim.Slide(rt, row.GainRest.Position + new Vector2(0f, GainRise), 0.8f, LPEase.OutQuad);
        LPAnim.Fade(row.GainGroup, 0f, 0.8f, null, LPEase.InQuad);
    }

    // ------------------------------------------------------------------------------------------------ tooltips

    private string TileTooltip(FeedType feed)
    {
        int stock = Services.Resources != null ? Services.Resources.Get(LPNames.FeedResource(feed)) : 0;
        string name = LPNames.FeedName(feed);
        if (feed == FeedType.GrowMax)
            return "In stock: " + stock + ". One dose per long pig, given with the " + name + " button in a Pen.";
        int burn = Mathf.CeilToInt(FeedStats.BurnPerMinute(feed));
        return "In stock: " + stock + ". Your pens eat " + burn + " " + name + " a minute.";
    }

    private string ButtonTooltip(FeedType feed, int units)
    {
        FeedStore store = Store;
        int price = store != null ? store.UnitPrice(feed) : 0;
        return "Buy " + units + " " + LPNames.FeedName(feed) + " for " + LPNames.Money(units * price) + ".";
    }
}
