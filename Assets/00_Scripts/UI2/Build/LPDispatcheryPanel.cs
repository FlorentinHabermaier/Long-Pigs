using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Dispatchery panel (plan 1.6 [added], mechanics 2.6). Title, an Auto-ship toggle (honey frame showing Accept_Ship when
/// on, Ship_grey when off) and one row per good (Fresh Cut, Mince, Sausage, Steak): icon, stock, spot price "$20 each" and
/// Sell 1 / Sell 5 buttons (Shift + Sell 5 = sell everything sellable). Units that accepted orders need are never sold
/// (<see cref="ShippingDock.Sellable"/>). Bottom line: what the Dispatchery does right now.
/// Baked child "Dispatchery" of the BuildingPanel prefab (absolute 1920x1080 design px).
/// </summary>
public class LPDispatcheryPanel : LPBuildingPanel
{
    [Serializable]
    private sealed class Row
    {
        public ResourceType Product;
        public Image Icon;
        public TextMeshProUGUI Stock;
        public TextMeshProUGUI Price;
        public LPButton Sell1, Sell5;

        [NonSerialized] public float StockRestAlpha;
        [NonSerialized] public int ShownStock = int.MinValue, ShownSellable = int.MinValue, ShownPrice = int.MinValue;
    }

    [SerializeField] private Row[] rows;                 // one per LPNames.Products entry
    [SerializeField] private LPButton toggle;
    [SerializeField] private Image toggleIcon;           // max box of the on / off art; the art keeps its aspect
    [SerializeField] private TextMeshProUGUI status;

    private int shownAuto = -1;
    private string shownStatus;

    public override BuildingKind Kind => BuildingKind.Dock;

    protected override void Wire()
    {
        toggle.OnClick = ToggleAutoShip;
        LPTooltip.Attach(toggle.gameObject, ToggleTooltip);
        foreach (var row in rows)
        {
            ResourceType product = row.Product;
            row.StockRestAlpha = row.Stock.alpha;
            row.Sell1.OnClick = () => Sell(product, 1, false);
            row.Sell5.OnClick = () => Sell(product, 5, LPButton.ShiftHeld);
            LPTooltip.Attach(row.Sell1.gameObject, () => SellTooltip(product, 1, false));
            LPTooltip.Attach(row.Sell5.gameObject, () => SellTooltip(product, 5, true));
        }
    }

    // ------------------------------------------------------------------------------------------------ life cycle

    public override void Bind(Building building)
    {
        shownAuto = -1;
        shownStatus = null;
        foreach (var row in rows)
        {
            row.ShownStock = row.ShownSellable = row.ShownPrice = int.MinValue;
        }
        Tick();
    }

    public override void Tick()
    {
        ShippingDock dock = Dock;

        int auto = dock != null && dock.AutoShip ? 1 : 0;
        if (auto != shownAuto)
        {
            shownAuto = auto;
            LPKit.SwapSprite(toggleIcon, auto == 1 ? LPSprites.BtnAcceptShip : LPSprites.BtnShipGrey);
            toggle.Interactable = dock != null;
        }

        foreach (var row in rows)
        {
            int stock = ShippingDock.Stock(row.Product);
            int sellable = ShippingDock.Sellable(row.Product);
            int price = ShippingDock.SpotPrice(row.Product);

            bool stockChanged = stock != row.ShownStock || sellable != row.ShownSellable;
            bool priceChanged = price != row.ShownPrice;
            if (stockChanged)
            {
                // all of it held for accepted orders = dimmed number (the held part is in the Sell tooltips)
                row.Stock.text = stock.ToString();
                row.Stock.alpha = row.StockRestAlpha * (sellable > 0 || stock == 0 ? 1f : 0.6f);
                row.ShownStock = stock;
                row.ShownSellable = sellable;
            }
            if (priceChanged)
            {
                row.ShownPrice = price;
                row.Price.text = price > 0 ? LPNames.Money(price) + " each" : "no buyer";
            }
            if (stockChanged || priceChanged)
            {
                bool can = dock != null && sellable > 0 && price > 0;
                row.Sell1.Interactable = can;
                row.Sell5.Interactable = can;
            }
        }

        string s = StatusLine(dock);
        if (s != shownStatus)
        {
            shownStatus = s;
            status.text = s;
        }
    }

    // ------------------------------------------------------------------------------------------------ actions

    private ShippingDock Dock => Ref != null ? Ref.Dock : null;

    private void ToggleAutoShip()
    {
        ShippingDock dock = Dock;
        if (dock == null) return;
        dock.AutoShip = !dock.AutoShip;
        LPAnim.Punch(toggleIcon.transform, 1.2f, 0.25f);
    }

    private void Sell(ResourceType product, int units, bool all)
    {
        ShippingDock dock = Dock;
        if (dock == null) return;
        int want = all ? ShippingDock.Sellable(product) : units;
        int sold = dock.SellFromStock(product, want);
        Row row = RowOf(product);
        if (row == null) return;
        if (sold > 0) LPAnim.Punch(row.Icon.transform, 1.2f, 0.25f);
        else LPAnim.Shake(row.Stock.rectTransform, 5f, 0.3f);
    }

    private Row RowOf(ResourceType product)
    {
        foreach (var row in rows) if (row.Product == product) return row;
        return null;
    }

    // ------------------------------------------------------------------------------------------------ texts

    private static string StatusLine(ShippingDock dock)
    {
        if (dock == null) return "";
        string head = dock.AutoShip ? "Ready orders ship by themselves." : "Auto-ship is off: ship on the clipboards.";
        return dock.OrdersShipped > 0 || dock.UnitsSold > 0
            ? head + " Shipped " + dock.OrdersShipped + ", sold " + dock.UnitsSold + "."
            : head + " Surplus sells at half the order price.";
    }

    private string ToggleTooltip()
    {
        ShippingDock dock = Dock;
        bool on = dock != null && dock.AutoShip;
        return on
            ? "Auto-ship ON: every accepted order with all goods ready ships by itself. Click to turn off."
            : "Auto-ship OFF: ship orders with the check on their clipboards. Click to turn on.";
    }

    private static string SellTooltip(ResourceType product, int units, bool shiftAll)
    {
        string name = LPNames.ProductName(product);
        int price = ShippingDock.SpotPrice(product);
        int stock = ShippingDock.Stock(product);
        int sellable = ShippingDock.Sellable(product);
        int held = stock - sellable;
        string text = "Sell " + units + " " + name + " for " + LPNames.Money(units * price) + ".";
        if (shiftAll) text += " Shift: sell all " + sellable + ".";
        if (held > 0) text += " " + held + " held for accepted orders.";
        if (stock == 0) text += " None in stock.";
        return text;
    }
}
