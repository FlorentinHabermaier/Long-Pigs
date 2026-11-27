using System;
using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

/// <summary>
/// Shipping Dock (2x2): the end of the line ("Verkauf"). Lives on the dock's MODEL next to BuildingModel.
///
/// - Takes crates (Meat, Mince, Fillet, Sausage) from input belts into its loading bay, per product:
///   * goods an open (accepted or offered) order still needs ALWAYS come in, full bay or not - the dock never blocks
///     the belt for something an order is waiting for;
///   * surplus comes in while the bay has room and that product holds at most half the bay (one product never
///     fills it);
///   * with no room left, surplus is sold at the spot price on arrival when <see cref="SellSurplus"/> is on (the
///     default), or refused when it is off (the belt backs up; <see cref="IsBlocking"/> raises the alert whose
///     one-click fix is <see cref="SellSurplusNow"/>).
/// - Every dispatch tick it delivers held goods to ACCEPTED orders of the same product, earliest deadline first.
/// - Goods beyond what open orders want are sold at the spot price (<see cref="AutomationBalance.SpotPriceFactor"/> of
///   the act's order price) when <see cref="SellSurplus"/> is on, after a short hold; otherwise they stay in the bay.
/// - "Ship stock" (<see cref="ShipStock"/>, also a left click on the dock) delivers farm stock to accepted orders.
/// Demolishing the dock moves its bay into farm stock.
/// </summary>
[DisallowMultipleComponent]
public class ShippingDock : MonoBehaviour, IBeltConsumer
{
    // ------------------------------------------------------------------ registry

    private static readonly List<ShippingDock> all = new List<ShippingDock>();
    public static IReadOnlyList<ShippingDock> All => all;

    /// <summary>Units of a product held in all docks' loading bays.</summary>
    public static int TotalHeld(ResourceType type)
    {
        int n = 0;
        foreach (var d in all) if (d != null) n += d.Held(type);
        return n;
    }

    public static int TotalHeldAll
    {
        get { int n = 0; foreach (var d in all) if (d != null) n += d.HeldTotal; return n; }
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => all.Clear();

    // ------------------------------------------------------------------ tunables

    [Tooltip("Units the loading bay holds before the input belts back up.")]
    [SerializeField, Min(1)] private int capacity = 40;
    [Tooltip("Sell goods no open order wants at the spot price.")]
    [SerializeField] private bool sellSurplus = true; // on by default: a dock must never jam an automated line
    [Tooltip("Seconds a surplus product waits in the bay before it is sold (an order may still arrive).")]
    [SerializeField, Min(0f)] private float surplusHoldSeconds = 6f;
    [SerializeField, Min(0.05f)] private float dispatchInterval = 0.4f;
    [Tooltip("Key that switches 'Sell surplus' while the dock is selected.")]
    [SerializeField] private Key toggleSurplusKey = Key.X;

    [SerializeField] private Color colorNormal = new Color(0.86f, 0.90f, 0.95f);
    [SerializeField] private Color colorMoney = new Color(1.00f, 0.86f, 0.45f);
    [SerializeField] private Color colorMuted = new Color(0.60f, 0.66f, 0.74f);
    [SerializeField] private Color colorWarning = new Color(0.95f, 0.55f, 0.45f);

    // ------------------------------------------------------------------ public API

    /// <summary>Any change of the bay, the surplus switch or after a shipment.</summary>
    public event Action Changed;
    /// <summary>Goods left the dock: product, units, money paid now, true = to an order (false = surplus sale).</summary>
    public event Action<ResourceType, int, int, bool> Shipped;

    public int Capacity => capacity;
    public int HeldTotal { get; private set; }
    public bool IsFull => HeldTotal >= capacity;
    public int Held(ResourceType type) => held.TryGetValue(type, out int n) ? n : 0;
    /// <summary>True while the dock refuses crates (bay full of held surplus, Sell surplus off): the belt backs up.</summary>
    public bool IsBlocking => live && Time.time - lastRefusedTime < 1.0f;
    /// <summary>Product of the last refused crate (valid while <see cref="IsBlocking"/>).</summary>
    public ResourceType LastRefused { get; private set; }
    /// <summary>True for the goods a dock takes from belts (Fresh Cuts and the three products).</summary>
    public static bool Takes(ResourceType type) => Array.IndexOf(Goods, type) >= 0;

    /// <summary>Units of a product still owed to open orders (accepted and offered).</summary>
    public static int OpenDemand(ResourceType type) =>
        OrderManager.Instance != null ? OrderManager.Instance.OpenDemand(type, true) : 0;
    /// <summary>Units of this product in the bay that no open order wants.</summary>
    public int SurplusHeld(ResourceType type) => Mathf.Max(0, Held(type) - OpenDemand(type));
    public int SurplusHeldTotal { get { int n = 0; foreach (ResourceType t in Goods) n += SurplusHeld(t); return n; } }
    /// <summary>Most surplus units of ONE product the bay keeps (half the bay), so one product never fills it.</summary>
    private int SurplusShare => Mathf.Max(1, capacity / 2);
    /// <summary>Units delivered to orders and sold as surplus by this dock this run.</summary>
    public int UnitsToOrders { get; private set; }
    public int UnitsSold { get; private set; }
    public int SpotEarnings { get; private set; }
    public bool HasInputBelt => building != null && ConveyorNetwork.HasInput(building);

    public bool SellSurplus
    {
        get => sellSurplus;
        set
        {
            if (sellSurplus == value) return;
            sellSurplus = value;
            SpawnPopup(value ? "Surplus: sell at spot price" : "Surplus: hold for orders", colorNormal);
            RaiseChanged();
        }
    }

    /// <summary>Spot price per unit right now (what a surplus unit earns).</summary>
    public static int SpotPrice(ResourceType type) =>
        OrderManager.Instance != null ? OrderManager.Instance.SpotPricePerUnit(type) : 0;

    // ------------------------------------------------------------------ state

    private static readonly ResourceType[] Goods = { ResourceType.Meat, ResourceType.Mince, ResourceType.Fillet, ResourceType.Sausage };
    private readonly Dictionary<ResourceType, int> held = new Dictionary<ResourceType, int>();
    private readonly Dictionary<ResourceType, float> surplusSince = new Dictionary<ResourceType, float>();
    private Building building;
    private BuildingSelection selection;
    private BuildingSystem buildingSystem;
    private Camera cam;
    private bool live;
    private float dispatchTimer;
    private TextMeshPro label;
    private Vector3 anchor;
    private float lastShipTime = -10f;
    private float lastRefusedTime = -10f;
    private string lastShipText;

    // ------------------------------------------------------------------ lifecycle

    private void Start()
    {
        building = GetComponentInParent<Building>();
        if (building == null || GetComponentInParent<BuildingPreview>(true) != null) { enabled = false; return; }
        live = true;
        if (!all.Contains(this)) all.Add(this);
        selection = FindFirstObjectByType<BuildingSelection>();
        buildingSystem = FindFirstObjectByType<BuildingSystem>();
        cam = Camera.main;
        anchor = building.GetUIAnchorPosition();
        BuildLabel();
    }

    private void OnDestroy()
    {
        all.Remove(this);
        if (!live || !gameObject.scene.isLoaded) return;
        // Demolished: the loading bay goes into farm stock.
        if (Services.Resources != null)
            foreach (ResourceType t in Goods)
            {
                int n = Held(t);
                if (n > 0) Services.Resources.Add(t, n);
            }
        held.Clear();
        HeldTotal = 0;
    }

    private void Update()
    {
        if (!live) return;
        HandleInput();
        dispatchTimer -= Time.deltaTime;
        if (dispatchTimer <= 0f)
        {
            dispatchTimer = dispatchInterval;
            Dispatch();
        }
        RefreshLabel();
    }

    // ------------------------------------------------------------------ belt input

    public bool TryAcceptFromBelt(BeltItem item, ConveyorBelt from)
    {
        if (!live || item == null || item.IsUnit) return false;
        if (!Takes(item.Resource)) return false;
        ResourceType t = item.Resource;
        int amount = Mathf.Max(0, item.Amount);

        // 1. An open order still needs this product: it always comes in (shipped on the next dispatch tick).
        if (OpenDemand(t) - Held(t) > 0) { Add(t, amount); return true; }

        // 2. Surplus with room for it (and this product keeps at most half the bay).
        bool room = HeldTotal == 0 || (HeldTotal + amount <= capacity && SurplusHeld(t) + amount <= SurplusShare);
        if (room) { Add(t, amount); return true; }

        // 3. No room: sell on arrival so the line keeps moving, or (Sell surplus off) refuse and let the belt back up.
        if (sellSurplus)
        {
            SellAtSpot(t, amount);
            return true;
        }
        lastRefusedTime = Time.time;
        LastRefused = t;
        return false;
    }

    /// <summary>Sells units at the spot price right now (they never enter the bay or left it already).</summary>
    private int SellAtSpot(ResourceType type, int units)
    {
        if (units <= 0) return 0;
        OrderManager om = OrderManager.Instance;
        int price = om != null ? om.SpotPricePerUnit(type) : 0;
        int money = units * price;
        if (money > 0 && Services.Resources != null) Services.Resources.Add(ResourceType.Money, money);
        UnitsSold += units;
        SpotEarnings += money;
        Ship(type, units, money, false);
        RaiseChanged();
        return money;
    }

    /// <summary>
    /// One-click fix for a blocked bay: sells every unit no open order wants at the spot price now (ignores the
    /// short hold). Returns the units sold.
    /// </summary>
    public int SellSurplusNow()
    {
        int total = 0;
        foreach (ResourceType t in Goods)
        {
            int n = Take(t, SurplusHeld(t));
            if (n <= 0) continue;
            surplusSince.Remove(t);
            SellAtSpot(t, n);
            total += n;
        }
        if (total == 0) SpawnPopup("No surplus in the bay", colorMuted);
        lastRefusedTime = -10f;
        RaiseChanged();
        return total;
    }

    private void Add(ResourceType type, int amount)
    {
        if (amount <= 0) return;
        held[type] = Held(type) + amount;
        HeldTotal += amount;
        RaiseChanged();
    }

    private int Take(ResourceType type, int amount)
    {
        int n = Mathf.Min(amount, Held(type));
        if (n <= 0) return 0;
        held[type] = Held(type) - n;
        HeldTotal = Mathf.Max(0, HeldTotal - n);
        return n;
    }

    // ------------------------------------------------------------------ dispatch

    private void Dispatch()
    {
        OrderManager om = OrderManager.Instance;
        if (om == null || !om.Running) return;
        ShipStockMeatToOrders(om);
        if (HeldTotal <= 0) return;

        bool changed = false;
        foreach (ResourceType type in Goods)
        {
            int have = Held(type);
            if (have <= 0) { surplusSince.Remove(type); continue; }

            // 1. Accepted orders, earliest deadline first.
            int guard = 4;
            while (have > 0 && guard-- > 0)
            {
                Order order = om.EarliestOpenOrder(type);
                if (order == null) break;
                int units = om.DeliverFrom(order, have, "Shipping Dock");
                if (units <= 0) break;
                Take(type, units);
                have -= units;
                UnitsToOrders += units;
                bool completed = order.State == OrderState.Completed;
                int paid = completed ? order.Reward : 0;
                Ship(type, units, paid, true);
                changed = true;
            }

            // 2. Surplus: units beyond what open orders (accepted or offered) still want. Goods an offered order
            //    needs stay; only the excess is sold at the spot price after a short hold, or kept.
            if (have <= 0) { surplusSince.Remove(type); continue; }
            int excess = Mathf.Max(0, have - om.OpenDemand(type, true));
            if (excess <= 0) { surplusSince.Remove(type); continue; }
            if (!sellSurplus) continue;
            if (!surplusSince.TryGetValue(type, out float since)) { surplusSince[type] = Time.time; continue; }
            if (Time.time - since < surplusHoldSeconds) continue;

            int sold = Take(type, excess);
            surplusSince.Remove(type);
            SellAtSpot(type, sold);
            changed = true;
        }
        if (changed) RaiseChanged();
    }

    /// <summary>
    /// A belted dock also ships Fresh Cuts from farm stock to accepted Meat orders (the Auto plant passes Meat crates
    /// into stock), so a fully belted chain is hands-free for Meat orders too. Only the first belted dock does it.
    /// </summary>
    private void ShipStockMeatToOrders(OrderManager om)
    {
        if (!HasInputBelt || Services.Resources == null || Services.Resources.Get(ResourceType.Meat) <= 0) return;
        for (int i = 0; i < all.Count; i++)
        {
            ShippingDock d = all[i];
            if (d == null || !d.live || !d.HasInputBelt) continue;
            if (d != this) return;
            break;
        }
        int guard = 3;
        while (guard-- > 0)
        {
            Order o = om.EarliestOpenOrder(ResourceType.Meat);
            if (o == null || om.Deliverable(o) <= 0) return;
            int units = om.TryDeliver(o);
            if (units <= 0) return;
            UnitsToOrders += units;
            Ship(ResourceType.Meat, units, o.State == OrderState.Completed ? o.Reward : 0, true);
            RaiseChanged();
        }
    }

    /// <summary>One shipment of this dock (for the inspector's "Recent" list).</summary>
    public struct Shipment { public ResourceType Product; public int Units; public int Money; public bool ToOrder; }

    private readonly List<Shipment> recentShipments = new List<Shipment>();
    /// <summary>The last shipments of THIS dock, newest first (max 5). Per instance, so a restart starts empty.</summary>
    public IReadOnlyList<Shipment> RecentShipments => recentShipments;

    private void Ship(ResourceType type, int units, int money, bool toOrder)
    {
        recentShipments.Insert(0, new Shipment { Product = type, Units = units, Money = money, ToOrder = toOrder });
        if (recentShipments.Count > 5) recentShipments.RemoveAt(recentShipments.Count - 1);
        string name = Order.ProductName(type);
        lastShipText = toOrder
            ? (money > 0 ? $"{units} {name} shipped. Order fulfilled +${money}" : $"{units} {name} shipped to order")
            : $"{units} {name} sold at spot +${money}";
        lastShipTime = Time.time;
        SpawnPopup(toOrder ? $"-> {units} {name}" + (money > 0 ? $"  +${money}" : "") : $"+${money} spot ({units} {name})",
            money > 0 ? colorMoney : colorNormal);
        try { Shipped?.Invoke(type, units, money, toOrder); }
        catch (Exception e) { Debug.LogException(e, this); }
        AutomationEvents.RaiseItemShipped(type, units, money, toOrder);
    }

    /// <summary>
    /// "Ship stock": delivers farm stock (Services.Resources) to accepted orders, earliest deadline first.
    /// Returns the units delivered. Surplus stock is never sold from here.
    /// </summary>
    public int ShipStock()
    {
        OrderManager om = OrderManager.Instance;
        if (om == null) return 0;
        int total = 0;
        List<Order> open = new List<Order>();
        foreach (Order o in om.Orders) if (o != null && o.State == OrderState.Accepted) open.Add(o);
        open.Sort((a, b) => a.TimeLeft.CompareTo(b.TimeLeft));
        foreach (Order o in open)
        {
            if (om.Deliverable(o) <= 0) continue;
            int units = om.TryDeliver(o);
            if (units <= 0) continue;
            total += units;
            UnitsToOrders += units;
            Ship(o.Product, units, o.State == OrderState.Completed ? o.Reward : 0, true);
        }
        if (total == 0) SpawnPopup(open.Count == 0 ? "No accepted orders" : "Nothing in stock for open orders", colorMuted);
        RaiseChanged();
        return total;
    }

    private void RaiseChanged()
    {
        try { Changed?.Invoke(); }
        catch (Exception e) { Debug.LogException(e, this); }
    }

    // ------------------------------------------------------------------ input

    private bool IsSelected => selection != null && building != null && selection.SelectedBuilding == building;

    private void HandleInput()
    {
        if (InputGate.HotkeysBlocked) return;
        bool placing = buildingSystem != null && buildingSystem.isPlacing;
        // World clicks only select (audit A1-1): "Ship all now" is a button in the dock inspector.
        Keyboard kb = Keyboard.current;
        if (kb != null && IsSelected && !placing && kb[GameKeys.LineToggle].wasPressedThisFrame)
            SellSurplus = !SellSurplus;
    }

    private bool Clicked(Mouse mouse)
    {
        if (cam == null) cam = Camera.main;
        if (cam == null) return false;
        Ray ray = cam.ScreenPointToRay(mouse.position.ReadValue());
        if (!Physics.Raycast(ray, out RaycastHit hit, Mathf.Infinity, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            return false;
        return hit.collider.GetComponentInParent<Building>() == building;
    }

    // ------------------------------------------------------------------ indicator

    /// <summary>Status line for the selection panel.</summary>
    public string StatusText
    {
        get
        {
            if (HeldTotal <= 0) return HasInputBelt ? "Loading bay empty. Awaiting goods." : "No input belt. Use Ship all now to ship farm stock.";
            if (IsBlocking) return $"Bay full of held surplus ({HeldSummary()}): belts back up. Turn Sell surplus on.";
            return $"Bay {HeldTotal}/{capacity}: {HeldSummary()}" + (sellSurplus ? "" : "  (holding surplus)");
        }
    }

    public string HeldSummary()
    {
        var sb = new StringBuilder();
        foreach (ResourceType t in Goods)
        {
            int n = Held(t);
            if (n <= 0) continue;
            if (sb.Length > 0) sb.Append(", ");
            sb.Append(n).Append(' ').Append(Order.ProductName(t));
        }
        return sb.ToString();
    }

    private void BuildLabel()
    {
        var go = new GameObject("DockLabel");
        go.transform.SetParent(building.transform, false);
        label = go.AddComponent<TextMeshPro>();
        label.alignment = TextAlignmentOptions.Bottom;
        label.textWrappingMode = TextWrappingModes.NoWrap;
        label.fontSize = 2.6f;
        label.rectTransform.sizeDelta = new Vector2(8f, 3f);
        label.rectTransform.pivot = new Vector2(0.5f, 0f);
        label.outlineWidth = 0.2f;
        label.outlineColor = new Color32(20, 24, 32, 255);
        go.transform.position = anchor + Vector3.up * 0.9f;
    }

    private void RefreshLabel()
    {
        if (label == null) return;
        // The world status badge replaces the text label (ui-spec 10).
        if (label.gameObject.activeSelf) label.gameObject.SetActive(false);
        if (!label.gameObject.activeSelf) return;
        if (cam == null) cam = Camera.main;
        if (cam != null) label.transform.rotation = cam.transform.rotation;

        var sb = new StringBuilder(120);
        int act = Mathf.Clamp(GameState.Act, 1, 3);
        if (HeldTotal > 0)
        {
            sb.Append("<b>").Append(HeldSummary()).Append("</b>");
            sb.Append("\n<size=75%><color=#").Append(ColorUtility.ToHtmlStringRGB(IsBlocking ? colorWarning : colorMuted)).Append('>')
              .Append(IsBlocking ? "BAY FULL - belts backing up" : sellSurplus ? "Surplus sells at spot price" : "Holding surplus for orders")
              .Append("</color></size>");
        }
        else if (Time.time - lastShipTime < 4f && !string.IsNullOrEmpty(lastShipText))
        {
            sb.Append("<size=80%><color=#").Append(ColorUtility.ToHtmlStringRGB(colorMoney)).Append('>').Append(lastShipText).Append("</color></size>");
        }
        else if (IsSelected)
        {
            sb.Append("<size=70%><color=#").Append(ColorUtility.ToHtmlStringRGB(colorMuted)).Append('>')
              .Append(act == 1 ? "Hands-free shipping! Belt goods in, or click to ship stock" : "Click: ship stock   [X] sell surplus " + (sellSurplus ? "on" : "OFF"))
              .Append("</color></size>");
        }
        label.text = sb.ToString();
    }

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
            age += Time.deltaTime;
            transform.position += Vector3.up * (0.9f * Time.deltaTime);
            if (cam != null) transform.rotation = cam.transform.rotation;
            Color c = baseColor;
            c.a = 1f - Mathf.Clamp01((age - Lifetime * 0.5f) / (Lifetime * 0.5f));
            if (text != null) text.color = c;
            if (age >= Lifetime) Destroy(gameObject);
        }
    }
}
