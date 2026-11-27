using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Shipping Dock view (ui-spec 7.8 "Shipping Dock view", 11.5). What the bay holds and which order each product goes
/// to, the accepted orders it serves (with "Ship stock" per order), the surplus switch with the exact spot price,
/// shipped totals and the last shipments. Footer: Ship all now (farm stock to accepted orders, earliest deadline first).
/// </summary>
public class DockInspector : InspectorView
{
    public override BuildingKind Kind => BuildingKind.Dock;

    private static readonly ResourceType[] Goods = { ResourceType.Meat, ResourceType.Mince, ResourceType.Fillet, ResourceType.Sausage };

    private ShippingDock dock;
    private TextMeshProUGUI bayLine, autoLine, spotLine, totals, recentText, noOrders;
    private UIProgressBar bayBar;
    private readonly TextMeshProUGUI[] holdRows = new TextMeshProUGUI[4];
    private UIToggle surplus;
    private UIChip inChip;
    private Building inTarget;
    private RectTransform orderList;
    private readonly List<OrderRow> orderRows = new List<OrderRow>();
    private UIButton shipAll;
    private readonly List<ConveyorBelt> scratch = new List<ConveyorBelt>();
    private readonly List<Order> accepted = new List<Order>();
    private readonly StringBuilder sb = new StringBuilder(160);

    // last shipments: per dock (ShippingDock.RecentShipments), so a restart or a second dock starts clean
    private static string Line(ShippingDock.Shipment x) => x.ToOrder
        ? x.Units + " " + Order.ProductName(x.Product) + " -> order" + (x.Money > 0 ? " (complete, +" + UITheme.Money(x.Money) + ")" : " (partial)")
        : x.Units + " " + Order.ProductName(x.Product) + " sold as surplus, +" + UITheme.Money(x.Money);

    private class OrderRow
    {
        public RectTransform Root;
        public TextMeshProUGUI Text;
        public UIButton Ship;
        public Order Order;
    }

    protected override void Build()
    {
        var bay = Section("Loading bay", out _);
        bayLine = Text(bay, "", UITheme.SizeBody, UITheme.Text, true);
        bayBar = UITheme.ProgressBar(bay, 12f, UITheme.Info, 436f);
        for (int i = 0; i < 4; i++)
        {
            var row = HRow(bay, 24f);
            UITheme.Icon(row, InspectorNames.ProductIcon(Goods[i]), 20f, UITheme.Text);
            holdRows[i] = Text(row, "", UITheme.SizeSmall, UITheme.Text, false, false, -1f, 1f);
        }
        var inRow = HRow(bay, UITheme.ChipHeight);
        Text(inRow, "In:", UITheme.SizeSmall, UITheme.TextDim, false, false, 40f);
        inChip = RouteChip(inRow, () => inTarget);

        var orders = Section("Orders served", out _);
        autoLine = Text(orders, "", UITheme.SizeSmall, UITheme.Info, false, true);
        UITheme.Tooltip(autoLine.gameObject, "Auto-ship", "Crates in the bay go to accepted orders of the same product, earliest deadline first. " +
            "Partial deliveries count; the reward is paid when an order is complete.");
        orderList = UITheme.Rect(orders, "Orders");
        UITheme.VStack(orderList, UITheme.GapSmall);
        noOrders = Text(orders, "No accepted orders right now.", UITheme.SizeSmall, UITheme.TextDim);

        var sur = Section("Surplus", out _);
        surplus = UITheme.Toggle(sur, "Sell surplus at spot price", true, OnSurplus, GameKeys.Name(GameKeys.Action.LineToggle),
            "Goods no order needs are sold at the Shipping Dock for half price, after a few seconds. Off = they wait in the bay; goods an open order needs always get in, but a bay full of surplus blocks the belts.", 436f);
        spotLine = Text(sur, "", UITheme.SizeSmall, UITheme.TextDim, false, true);

        var tot = Section("Shipped", out _);
        totals = Text(tot, "", UITheme.SizeSmall, UITheme.Text, false, true);
        recentText = Text(tot, "", UITheme.SizeSmall, UITheme.TextDim, false, true);

        shipAll = UITheme.Button(Footer, "Ship all now", ShipAll, UIIcon.Truck, null, UIButtonStyle.Primary, null,
            "Delivers farm stock to every accepted order, earliest deadline first. Surplus stock is never sold from here.");
        Flex(shipAll);
    }

    public override void Bind(BuildingRef r) { base.Bind(r); dock = r.Dock; }
    public override void Unbind() { dock = null; base.Unbind(); }

    public override void Refresh()
    {
        if (dock == null) return;
        OrderManager om = OrderManager.Instance;

        bool blocking = dock.IsBlocking;
        Set(bayLine, dock.HeldTotal + " / " + dock.Capacity + " held" + (blocking ? " - FULL of surplus, belts back up" : dock.IsFull ? " - full: order goods still get in" : ""));
        SetColor(bayLine, blocking ? UITheme.Warn : UITheme.Text);
        bayBar.SetValue(dock.Capacity > 0 ? Mathf.Clamp01(dock.HeldTotal / (float)dock.Capacity) : 0f);
        bayBar.SetStatus(blocking ? UIStatus.Blocked : UIStatus.Working);
        for (int i = 0; i < 4; i++)
        {
            ResourceType t = Goods[i];
            int n = dock.Held(t);
            Order o = om != null ? om.EarliestOpenOrder(t) : null;
            string dest = n <= 0 ? "" : o != null ? "  -> order, " + o.Delivered + " of " + o.Amount + " delivered" : "  surplus";
            Set(holdRows[i], Order.ProductName(t) + ": " + n + dest);
            SetColor(holdRows[i], n > 0 ? (o != null ? UITheme.Text : UITheme.Warn) : UITheme.TextOff);
        }
        inTarget = dock.HasInputBelt ? BeltRun.SourceOf(Building, scratch) : null;
        if (dock.HasInputBelt) inChip.Set(UIIcon.Belt, "Belt from " + (inTarget != null ? InspectorNames.Short(inTarget) : "a belt"), UITheme.Info);
        else inChip.Set(UIIcon.Blocked, "No input belt - lay one into the dock", UITheme.Warn);

        // orders
        Set(autoLine, InspectorNames.Act <= 1 ? "Hands-free: crates ship to accepted orders by themselves, earliest deadline first."
                                              : "Automated: earliest deadline first, partial deliveries allowed.");
        accepted.Clear();
        if (om != null) foreach (var o in om.Orders) if (o != null && o.State == OrderState.Accepted && o.Remaining > 0) accepted.Add(o);
        accepted.Sort((a, b) => a.TimeLeft.CompareTo(b.TimeLeft));
        while (orderRows.Count < accepted.Count) orderRows.Add(CreateOrderRow());
        for (int i = 0; i < orderRows.Count; i++)
        {
            var row = orderRows[i];
            bool on = i < accepted.Count;
            if (row.Root.gameObject.activeSelf != on) row.Root.gameObject.SetActive(on);
            row.Order = on ? accepted[i] : null;
            if (!on) continue;
            Order o = row.Order;
            int stock = om.Stock(o.Product);
            Set(row.Text, o.Remaining + " " + Order.ProductName(o.Product) + " owed, " + (o.Mandatory ? "no deadline" : UITheme.Duration(o.TimeLeft) + " left") + "\n" +
                          dock.Held(o.Product) + " in bay, " + stock + " in stock");
            SetColor(row.Text, o.TimeLeft < 20f ? UITheme.Bad : UITheme.Text);
            int can = om.Deliverable(o);
            row.Ship.SetText(can > 0 ? "Ship " + can : "Ship");
            row.Ship.SetInteractable(can > 0, "No " + Order.ProductName(o.Product) + " in farm stock. The bay ships its crates by itself.");
        }
        SetActive(noOrders, accepted.Count == 0);

        // surplus
        if (surplus.IsOn != dock.SellSurplus) surplus.SetIsOn(dock.SellSurplus, false);
        sb.Clear();
        sb.Append("Surplus sells for half price: ");
        for (int i = 0; i < 4; i++)
        {
            if (i > 0) sb.Append(", ");
            int spot = ShippingDock.SpotPrice(Goods[i]);
            sb.Append(ShortName(Goods[i])).Append(' ').Append(UITheme.Money(spot)).Append(" (orders ").Append(UITheme.Money(spot * 2)).Append(')');
        }
        sb.Append(".\nSpot sales eat goods the next order may need: off keeps them in the bay.");
        Set(spotLine, sb.ToString());

        Set(totals, dock.UnitsToOrders + " to orders, " + dock.UnitsSold + " sold as surplus (+" + UITheme.Money(dock.SpotEarnings) + ").");
        sb.Clear();
        var recent = dock.RecentShipments;
        if (recent.Count == 0) sb.Append("No shipments yet.");
        else for (int i = 0; i < recent.Count; i++) { if (i > 0) sb.Append('\n'); sb.Append(Line(recent[i])); }
        Set(recentText, sb.ToString());

        bool anyStock = false;
        foreach (var o in accepted) if (om != null && om.Deliverable(o) > 0) { anyStock = true; break; }
        shipAll.SetInteractable(anyStock, accepted.Count == 0 ? "No accepted orders." : "Nothing in farm stock for the open orders.");
    }

    private static string ShortName(ResourceType t) =>
        t == ResourceType.Meat ? "Cuts" : t == ResourceType.Fillet ? "Fillet" : t == ResourceType.Sausage ? "Sausage" : "Mince";

    private OrderRow CreateOrderRow()
    {
        var row = new OrderRow();
        var bg = UITheme.Box(orderList, "Order row", UITheme.BgRow, UITheme.RadiusSmall, true);
        row.Root = bg.rectTransform;
        UITheme.HStack(row.Root, UITheme.Gap, new RectOffset(8, 6, 4, 4));
        UITheme.Layout(bg, -1f, UITheme.RowHeight, 1f, -1f, UITheme.RowHeight);
        row.Text = UITheme.Label(row.Root, "", UITheme.SizeSmall, UITheme.Text, false, TextAlignmentOptions.MidlineLeft, "Text", true);
        UITheme.Layout(row.Text, -1f, -1f, 1f);
        OrderRow captured = row;
        row.Ship = UITheme.Button(row.Root, "Ship", () => ShipOne(captured), UIIcon.None, null, UIButtonStyle.Secondary, new Vector2(96f, UITheme.SecondaryHeight),
            "Delivers farm stock to this order now.");
        return row;
    }

    private void ShipOne(OrderRow row)
    {
        OrderManager om = OrderManager.Instance;
        if (om == null || row.Order == null) return;
        int n = om.TryDeliver(row.Order);
        if (n <= 0) { Fail(row.Ship, "No " + Order.ProductName(row.Order.Product) + " in farm stock."); return; }
        Ok("Shipped " + n + " " + Order.ProductName(row.Order.Product) + ".");
        Shell.MarkDirty();
    }

    private void ShipAll()
    {
        if (dock == null) return;
        int n = dock.ShipStock();
        if (n <= 0) { Fail(shipAll, "Nothing in farm stock for the open orders."); return; }
        Ok("Shipped " + n + " from farm stock.");
        Shell.MarkDirty();
    }

    private void OnSurplus(bool on)
    {
        if (dock == null) return;
        dock.SellSurplus = on;
        Shell.MarkDirty();
    }

    public override bool HandleKey(Keyboard kb, bool shift) => false; // X is polled by ShippingDock while selected
}
