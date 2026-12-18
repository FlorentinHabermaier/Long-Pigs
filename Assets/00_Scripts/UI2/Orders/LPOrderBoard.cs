using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Module "OrderBoard" (layer HudBack, plan 3.5): the two order clipboards (plan 1.4), slot assignment, tutorial targets
/// (<see cref="LPTargets.OrderAccept"/> / Decline / Ship per slot) and the "ship all ready" key (V).
/// Prefab layout: child modules "Clipboard 0" (top) and "Clipboard 1" (stacked below it), both in one column under the
/// products board; slot 0 is the last sibling so it draws above slot 1 (slot 1's clip and slide-in pass behind it).
/// An order keeps its slot until it closes; a new order takes the lowest free slot. The tutorial's single slot falls out of
/// OrderManager.SetSlotCount(1): only one order exists, so only slot 0 shows. Tolerates a missing OrderManager.
/// </summary>
[DisallowMultipleComponent]
public class LPOrderBoard : MonoBehaviour
{
    public static LPOrderBoard Instance { get; private set; }

    [SerializeField] private LPClipboard[] clipboards;

    /// <summary>Clipboard of a slot (null if out of range). For the tutorial pointer / other modules.</summary>
    public LPClipboard Clipboard(int slot) => slot >= 0 && slot < clipboards.Length ? clipboards[slot] : null;

    /// <summary>Slot that currently shows <paramref name="o"/>, or -1.</summary>
    public int SlotOf(Order o)
    {
        if (o == null) return -1;
        for (int i = 0; i < clipboards.Length; i++)
            if (clipboards[i].Order == o) return i;
        return -1;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => Instance = null;

    // ================================================================================================ lifecycle

    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
        Wire();
    }

    private void Wire()
    {
        for (int i = 0; i < clipboards.Length; i++)
        {
            var c = clipboards[i];
            c.AcceptClicked = OnAccept;
            c.DeclineClicked = OnDecline;
            c.ShipClicked = OnShip;
            c.ShipRefused = OnShipRefused;
            LPUI.RegisterTarget(LPTargets.OrderAccept(i), c.AcceptButton.Rect);
            LPUI.RegisterTarget(LPTargets.OrderDecline(i), c.DeclineButton.Rect);
            LPUI.RegisterTarget(LPTargets.OrderShip(i), c.ShipButton.Rect);
        }
    }

    private void OnDestroy()
    {
        if (Instance != this) return;
        Instance = null;
        for (int i = 0; i < clipboards.Length; i++)
        {
            LPUI.UnregisterTarget(LPTargets.OrderAccept(i));
            LPUI.UnregisterTarget(LPTargets.OrderDecline(i));
            LPUI.UnregisterTarget(LPTargets.OrderShip(i));
        }
    }

    // ================================================================================================ per frame

    private void Update()
    {
        OrderManager om = OrderManager.Instance;
        // Cheap enough to do every frame (2 slots, a handful of orders), so no Changed subscription is needed.
        SyncSlots(om);

        foreach (var c in clipboards)
            if (c.Order != null && !c.Leaving) c.Refresh();

        HandleKeys(om);
    }

    private static bool IsOpen(Order o) => o != null && (o.State == OrderState.Offered || o.State == OrderState.Accepted);

    private void SyncSlots(OrderManager om)
    {
        IReadOnlyList<Order> orders = om != null ? om.Orders : null;

        // 1) clipboards whose order closed (or vanished) slide up
        foreach (var c in clipboards)
        {
            if (c.Order == null || c.Leaving) continue;
            Order o = c.Order;
            bool listed = false;
            if (orders != null)
                for (int k = 0; k < orders.Count; k++)
                    if (orders[k] == o) { listed = true; break; }
            if (!listed || !IsOpen(o)) c.Hide(o.State == OrderState.Completed);
        }

        if (orders == null) return;

        // 2) open orders without a clipboard take the lowest free slot (mandatory first contract first)
        for (int pass = 0; pass < 2; pass++)
        {
            for (int k = 0; k < orders.Count; k++)
            {
                Order o = orders[k];
                if (!IsOpen(o) || (pass == 0) != o.Mandatory) continue;
                if (SlotOf(o) >= 0) continue;
                LPClipboard free = FirstFree();
                if (free == null) return;
                free.Show(o);
            }
        }
    }

    private LPClipboard FirstFree()
    {
        foreach (var c in clipboards)
            if (c.Free) return c;
        return null;
    }

    private void HandleKeys(OrderManager om)
    {
        if (om == null) return;
        var kb = Keyboard.current;
        if (kb == null) return;
        if (InputGate.HotkeysBlocked || LPConfirm.IsOpen || LPCrisis.IsOpen || LPUI.EndScreenShowing) return;
        Key key = GameKeys.Get(GameKeys.Action.ShipAll);
        if (key == Key.None) return;
        var ctrl = kb[key];
        if (ctrl == null || !ctrl.wasPressedThisFrame) return;
        if (kb.ctrlKey.isPressed || kb.leftCommandKey.isPressed || kb.rightCommandKey.isPressed) return;
        ShipAll(om);
    }

    /// <summary>V: ships every ready accepted order; with nothing ready the accepted clipboards shake.</summary>
    public void ShipAll(OrderManager om = null)
    {
        om = om != null ? om : OrderManager.Instance;
        if (om == null) return;
        int shipped = om.ShipAllReady();
        if (shipped > 0) return;
        bool anyAccepted = false;
        foreach (var c in clipboards)
        {
            if (c.Order == null || c.Leaving || c.Order.State != OrderState.Accepted) continue;
            anyAccepted = true;
            c.Shake();
        }
        LPUI.Banner(anyAccepted ? "NOTHING READY TO SHIP" : "NO ORDERS TO SHIP", LPBannerKind.Neutral, 1.6f);
    }

    // ================================================================================================ clicks

    private void OnAccept(LPClipboard c)
    {
        var om = OrderManager.Instance;
        if (om == null || c.Order == null) return;
        if (!om.Accept(c.Order)) c.Shake();
    }

    private void OnDecline(LPClipboard c)
    {
        var om = OrderManager.Instance;
        if (om == null || c.Order == null) return;
        if (c.Order.Mandatory || !om.Decline(c.Order)) c.Shake();
    }

    private void OnShip(LPClipboard c)
    {
        var om = OrderManager.Instance;
        if (om == null || c.Order == null) return;
        // Banner "+$240 SHIPPED" and the slide-up come from OrderManager.TryShip / the next sync.
        if (!om.TryShip(c.Order)) OnShipRefused(c);
    }

    private void OnShipRefused(LPClipboard c)
    {
        c.Shake();
        string missing = LPClipboard.MissingText(c.Order);
        LPUI.Banner(string.IsNullOrEmpty(missing) ? "NOT READY TO SHIP" : "MISSING: " + missing, LPBannerKind.Neutral);
    }
}
