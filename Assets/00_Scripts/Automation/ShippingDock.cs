using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;

/// <summary>
/// Dispatchery (UI 1.0, plan 2.6; class name kept: ShippingDock). Lives on the building's MODEL next to BuildingModel.
///
/// - <see cref="AutoShip"/> (on by default): every <see cref="AutoShipInterval"/> s of game time it ships every accepted order
///   whose lines are all ready (<see cref="OrderManager.CanShip"/>) with <see cref="OrderManager.TryShip"/>, most urgent
///   (least TimeLeft) first. This is the Dispatchery's automation value; shipping by hand on the clipboard never needs one.
/// - <see cref="SellFromStock"/>: sells farm stock at the spot price (<see cref="OrderManager.SpotPricePerUnit"/>, half the
///   act's order price), but never the units accepted orders need (<see cref="Sellable"/>).
/// - Takes no conveyors (Harvestry and Butchery put their goods straight into stock): <see cref="TryAcceptFromBelt"/> is
///   always false and the old loading bay is always empty, so demolishing moves nothing.
///
/// The UI is <see cref="LPDispatcheryPanel"/>. World feedback: a short floating "+$40" text over the building.
/// </summary>
[DisallowMultipleComponent]
public class ShippingDock : MonoBehaviour, IBeltConsumer
{
    // ------------------------------------------------------------------ registry

    private static readonly List<ShippingDock> all = new List<ShippingDock>();
    public static IReadOnlyList<ShippingDock> All => all;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => all.Clear();

    // ------------------------------------------------------------------ tunables

    [SerializeField] private Color colorNormal = new Color(0.86f, 0.90f, 0.95f);
    [SerializeField] private Color colorMoney = new Color(1.00f, 0.86f, 0.45f);

    /// <summary>The four goods (display order of the panel: Fresh Cut, Mince, Sausage, Steak).</summary>
    public static readonly ResourceType[] Goods = { ResourceType.Meat, ResourceType.Mince, ResourceType.Sausage, ResourceType.Fillet };

    // ------------------------------------------------------------------ public API

    /// <summary>Auto-ship switched, an order shipped or stock sold.</summary>
    public event Action Changed;
    /// <summary>Goods left the farm: product, units, money paid now, true = to an order (false = spot sale).</summary>
    public event Action<ResourceType, int, int, bool> Shipped;

    /// <summary>Ships fulfilled accepted orders by itself (default on).</summary>
    public bool AutoShip
    {
        get => autoShip;
        set
        {
            if (autoShip == value) return;
            autoShip = value;
            autoTimer = 0f;
            SpawnPopup(value ? "Auto-ship on" : "Auto-ship off", colorNormal);
            RaiseChanged();
        }
    }

    /// <summary>Seconds (game time) between two auto-ship checks (AutomationConfig.dockAutoShipInterval).</summary>
    public float AutoShipInterval => config != null ? config.dockAutoShipInterval : GameConfig.Instance.Automation.dockAutoShipInterval;

    /// <summary>True for the goods a Dispatchery ships and sells (Fresh Cut and the three products).</summary>
    public static bool Takes(ResourceType type) => Array.IndexOf(Goods, type) >= 0;

    /// <summary>Spot price per unit right now (what one sold unit earns).</summary>
    public static int SpotPrice(ResourceType type) =>
        OrderManager.Instance != null ? OrderManager.Instance.SpotPricePerUnit(type) : 0;

    /// <summary>Units of a product that ACCEPTED orders ask for (never sold).</summary>
    public static int ReservedForOrders(ResourceType type) =>
        OrderManager.Instance != null ? OrderManager.Instance.OpenDemand(type, false) : 0;

    /// <summary>Farm stock of a product.</summary>
    public static int Stock(ResourceType type) => Services.Resources != null ? Services.Resources.Get(type) : 0;

    /// <summary>Units of a product that can be sold now: stock minus what accepted orders need.</summary>
    public static int Sellable(ResourceType type) => Mathf.Max(0, Stock(type) - ReservedForOrders(type));

    /// <summary>Orders shipped by this Dispatchery (auto-ship) and units sold at the spot price this run.</summary>
    public int OrdersShipped { get; private set; }
    public int UnitsToOrders { get; private set; }
    public int UnitsSold { get; private set; }
    public int SpotEarnings { get; private set; }

    /// <summary>The building this Dispatchery belongs to.</summary>
    public Building OwnerBuilding => building;

    // ------------------------------------------------------------------ state

    private Building building;
    private Camera cam;
    private bool live;
    private float autoTimer;
    private AutomationConfig config;
    // Runtime toggle; starts at AutomationConfig.dockAutoShip.
    private bool autoShip = true;
    private Vector3 anchor;
    private readonly List<Order> shipScratch = new List<Order>();

    // ------------------------------------------------------------------ lifecycle

    private void Awake()
    {
        config = GameConfig.Instance.Automation;
        autoShip = config.dockAutoShip;
    }

    private void Start()
    {
        building = GetComponentInParent<Building>();
        if (building == null || GetComponentInParent<BuildingPreview>(true) != null) { enabled = false; return; }
        live = true;
        if (!all.Contains(this)) all.Add(this);
        cam = Camera.main;
        anchor = building.GetUIAnchorPosition();
    }

    private void OnDestroy()
    {
        all.Remove(this);
    }

    private void Update()
    {
        if (!live) return;
        autoTimer -= Time.deltaTime;   // game time: paused = no auto-ship
        if (autoTimer > 0f) return;
        autoTimer = AutoShipInterval;
        if (autoShip) AutoShipReady();
    }

    // ------------------------------------------------------------------ belts (none)

    /// <summary>The Dispatchery takes no conveyors (plan 2.6).</summary>
    public bool TryAcceptFromBelt(BeltItem item, ConveyorBelt from) => false;

    // ------------------------------------------------------------------ auto-ship

    /// <summary>
    /// Ships every accepted order that can ship now, least time left first (only the FIRST live Dispatchery with
    /// auto-ship on does it, so two Dispatcheries never double the popups). Returns the orders shipped.
    /// </summary>
    private int AutoShipReady()
    {
        for (int i = 0; i < all.Count; i++)
        {
            ShippingDock d = all[i];
            if (d == null || !d.live || !d.autoShip) continue;
            if (d != this) return 0;
            break;
        }
        return ShipReady();
    }

    private int ShipReady()
    {
        OrderManager om = OrderManager.Instance;
        if (om == null) return 0;

        shipScratch.Clear();
        foreach (Order o in om.Orders)
            if (o != null && om.CanShip(o)) shipScratch.Add(o);
        if (shipScratch.Count == 0) return 0;
        shipScratch.Sort((a, b) => a.TimeLeft.CompareTo(b.TimeLeft));

        int shipped = 0;
        foreach (Order o in shipScratch)
        {
            if (!om.TryShip(o)) continue;   // TryShip pays, banners "+$240 SHIPPED" and raises the events
            shipped++;
            OrdersShipped++;
            int units = 0;
            for (int i = 0; i < o.Lines.Count; i++)
            {
                OrderLine l = o.Lines[i];
                units += l.Amount;
                // reward is reported once, with the first line
                Ship(l.Product, l.Amount, i == 0 ? o.Reward : 0, true, false);
            }
            UnitsToOrders += units;
            SpawnPopup("+" + LPNames.Money(o.Reward), colorMoney);
        }
        shipScratch.Clear();
        if (shipped > 0) RaiseChanged();
        return shipped;
    }

    // ------------------------------------------------------------------ spot sales

    /// <summary>
    /// Sells up to <paramref name="units"/> units of a product from farm stock at the spot price. Never sells units
    /// accepted orders need. Returns the units sold (0 = nothing to sell / no order system).
    /// </summary>
    public int SellFromStock(ResourceType product, int units)
    {
        if (!Takes(product) || units <= 0) return 0;
        IResources res = Services.Resources;
        int price = SpotPrice(product);
        if (res == null || price <= 0) return 0;

        int n = Mathf.Min(units, Sellable(product));
        if (n <= 0) return 0;

        bool spent = res is ResourceManager rm ? rm.TrySpendSilent(product, n) : res.TrySpend(product, n);
        if (!spent) return 0;

        int money = n * price;
        res.Add(ResourceType.Money, money);
        UnitsSold += n;
        SpotEarnings += money;
        Ship(product, n, money, false, true);
        RaiseChanged();
        return n;
    }

    // ------------------------------------------------------------------ shipments

    /// <summary>One shipment of this Dispatchery (newest first, max 5).</summary>
    public struct Shipment { public ResourceType Product; public int Units; public int Money; public bool ToOrder; }

    private readonly List<Shipment> recentShipments = new List<Shipment>();
    public IReadOnlyList<Shipment> RecentShipments => recentShipments;

    private void Ship(ResourceType type, int units, int money, bool toOrder, bool popup)
    {
        recentShipments.Insert(0, new Shipment { Product = type, Units = units, Money = money, ToOrder = toOrder });
        if (recentShipments.Count > 5) recentShipments.RemoveAt(recentShipments.Count - 1);
        if (popup)
            SpawnPopup("+" + LPNames.Money(money) + "  (" + units + " " + LPNames.ProductName(type) + ")",
                money > 0 ? colorMoney : colorNormal);
        try { Shipped?.Invoke(type, units, money, toOrder); }
        catch (Exception e) { Debug.LogException(e, this); }
        AutomationEvents.RaiseItemShipped(type, units, money, toOrder);
    }

    private void RaiseChanged()
    {
        try { Changed?.Invoke(); }
        catch (Exception e) { Debug.LogException(e, this); }
    }

    /// <summary>Status line (panel tooltip / debug).</summary>
    public string StatusText
    {
        get
        {
            if (!autoShip) return "Auto-ship is off. Ship orders on their clipboards.";
            return OrdersShipped > 0
                ? $"Shipped {OrdersShipped} order{(OrdersShipped == 1 ? "" : "s")} by itself, sold {UnitsSold} unit{(UnitsSold == 1 ? "" : "s")}."
                : "Ships every ready order by itself.";
        }
    }

    // ------------------------------------------------------------------ world popup

    private void SpawnPopup(string text, Color color)
    {
        if (!live) return;
        var go = new GameObject("DockPopup");
        go.transform.position = anchor + Vector3.up * 1.6f;
        var tmp = go.AddComponent<TextMeshPro>();
        tmp.text = text;
        tmp.fontSize = 3f;
        tmp.alignment = TextAlignmentOptions.Center;
        tmp.textWrappingMode = TextWrappingModes.NoWrap;
        tmp.color = color;
        tmp.outlineWidth = 0.2f;
        tmp.outlineColor = new Color32(20, 24, 32, 255);
        go.AddComponent<DockPopup>().Init(cam);
    }

    private sealed class DockPopup : MonoBehaviour
    {
        private const float Lifetime = 1.4f;
        private TMP_Text text;
        private Camera cam;
        private Color baseColor;
        private float age;

        public void Init(Camera camera)
        {
            cam = camera != null ? camera : Camera.main;
            text = GetComponent<TMP_Text>();
            baseColor = text.color;
        }

        private void Update()
        {
            age += Time.unscaledDeltaTime;
            transform.position += Vector3.up * (0.9f * Time.unscaledDeltaTime);
            if (cam != null) transform.rotation = cam.transform.rotation;
            Color c = baseColor;
            c.a = 1f - Mathf.Clamp01((age - Lifetime * 0.5f) / (Lifetime * 0.5f));
            if (text != null) text.color = c;
            if (age >= Lifetime) Destroy(gameObject);
        }
    }
}
