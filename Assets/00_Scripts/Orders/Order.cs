using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

/// <summary>Lifecycle of a single order.</summary>
public enum OrderState
{
    Offered,    // accept window open (the order's clock already runs)
    Accepted,   // the player's order: stock is allocated to it, it ships when every line is ready
    Completed,  // shipped, reward paid
    Missed,     // accepted and the clock ran out (fires GameEvents.OrderMissed, penalty)
    Declined,   // declined by the player, or withdrawn because the accept window ran out (Order.Expired)
}

/// <summary>One product line of an order ("4x Fresh Cut"). Ready = stock allocated to this line this frame.</summary>
public class OrderLine
{
    public ResourceType Product;
    public int Amount;
    /// <summary>Units of farm stock allocated to this line (0..Amount). Accepted orders only; offers stay at 0.</summary>
    public int Ready;

    public int Missing => Mathf.Max(0, Amount - Ready);
}

/// <summary>
/// One purchase order (1-2 product lines). Plain data + small helpers; all rules (timing, allocation, shipping,
/// payment, events) live in OrderManager.
/// </summary>
public class Order
{
    public int Id;
    public string Client;           // e.g. "Happy Table Diners"
    public string Memo;             // euphemistic one-liner (tooltip)
    /// <summary>Product lines, max 2, distinct products.</summary>
    public readonly List<OrderLine> Lines = new List<OrderLine>(2);
    public int Reward;              // money paid when shipped

    public float Deadline;          // seconds to complete, counted from arrival
    public float TimeLeft;          // the order's one clock: counts down from arrival, offered and accepted alike
    public float OfferWindow;       // accept window in seconds (0 = none, e.g. the mandatory first contract)
    public float OfferTimeLeft;     // counts down while Offered; at 0 the offer is withdrawn (Expired)
    /// <summary>True when the offer was withdrawn because nobody accepted it in time (State = Declined).</summary>
    public bool Expired;
    /// <summary>Money taken when this order was missed (set on Missed; 0 otherwise).</summary>
    public int PenaltyPaid;
    /// <summary>
    /// Mandatory (the predefined first contract of a run): no timer of any kind, no decline, can never be missed.
    /// It stays open until shipped; from Act 2 it no longer takes an order slot.
    /// </summary>
    public bool Mandatory;
    /// <summary>TimeLeft used for a mandatory order: large, so sorting and "due soon" checks treat it as least urgent.</summary>
    public const float NoDeadline = 99999f;

    public OrderState State = OrderState.Offered;

    public bool IsOpen => State == OrderState.Offered || State == OrderState.Accepted;
    /// <summary>True when every line has its full amount allocated (the order can ship if it is accepted).</summary>
    public bool AllLinesReady
    {
        get
        {
            if (Lines.Count == 0) return false;
            foreach (var l in Lines) if (l.Ready < l.Amount) return false;
            return true;
        }
    }

    /// <summary>The line of this product, or null.</summary>
    public OrderLine LineFor(ResourceType product)
    {
        foreach (var l in Lines) if (l.Product == product) return l;
        return null;
    }

    /// <summary>Units of this product the order asks for (0 if it has no such line).</summary>
    public int AmountOf(ResourceType product)
    {
        OrderLine l = LineFor(product);
        return l != null ? l.Amount : 0;
    }

    /// <summary>Player-facing product name (new design names: Fresh Cut, Mince, Sausage, Steak).</summary>
    public static string ProductName(ResourceType type) => LPNames.ProductName(type);

    /// <summary>Formats seconds as m:ss (ceil, so 0:00 only appears at the very end).</summary>
    public static string FormatTime(float seconds)
    {
        int s = Mathf.Max(0, Mathf.CeilToInt(seconds));
        return $"{s / 60}:{s % 60:00}";
    }
}
