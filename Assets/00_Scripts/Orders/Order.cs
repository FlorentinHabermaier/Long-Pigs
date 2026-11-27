using UnityEngine;

/// <summary>Lifecycle of a single order.</summary>
public enum OrderState
{
    Offered,    // decline window open (the delivery clock already runs)
    Accepted,   // the player's order: products can be delivered
    Completed,  // fully delivered, reward paid
    Missed,     // the clock ran out (fires GameEvents.OrderMissed)
    Declined,   // declined by the player inside the decline window (uses the quarter's quota, no strike)
}

/// <summary>
/// One purchase order from a Sunny Acres client. Plain data + small helpers;
/// all rules (timing, payment, events) live in OrderManager.
/// </summary>
public class Order
{
    public int Id;
    public string Client;           // e.g. "Happy Table Diners"
    public string Memo;             // Marbles' euphemistic one-liner
    public ResourceType Product;
    public int Amount;              // total units requested
    public int Delivered;           // units delivered so far (partial deliveries allowed)
    public int Reward;              // money paid on completion

    public float Deadline;          // seconds to deliver, counted from arrival (rule 3)
    public float TimeLeft;          // the order's one clock: counts down from arrival, offered and accepted alike
    public float OfferWindow;       // decline window in seconds (0 = arrived accepted)
    public float OfferTimeLeft;     // counts down while Offered; at 0 the order is the player's
    public bool ShowStakesHint;     // early offers explain: paid on completion, missed deadline = breach
    /// <summary>
    /// Mandatory (the predefined first contract of a run): no timer of any kind, no decline, can never be missed.
    /// It stays open until delivered; from Act 2 it no longer takes an order slot.
    /// </summary>
    public bool Mandatory;
    /// <summary>TimeLeft used for a mandatory order: large, so sorting and "due soon" checks treat it as least urgent.</summary>
    public const float NoDeadline = 99999f;

    public OrderState State = OrderState.Offered;

    public int Remaining => Mathf.Max(0, Amount - Delivered);
    public bool IsOpen => State == OrderState.Offered || State == OrderState.Accepted;
    /// <summary>True while the order is accepted and still owes units of <paramref name="product"/> (automation).</summary>
    public bool Wants(ResourceType product) => State == OrderState.Accepted && Product == product && Remaining > 0;

    /// <summary>0..1, 1 = full time left on the order's clock (offered and accepted alike). A mandatory order has no timer and reports 1.</summary>
    public float TimeFraction
    {
        get
        {
            if (Mandatory) return 1f;
            if (State == OrderState.Offered || State == OrderState.Accepted)
                return Deadline > 0f ? Mathf.Clamp01(TimeLeft / Deadline) : 0f;
            return 0f;
        }
    }

    /// <summary>"m:ss" time left, or "no deadline" for a mandatory order.</summary>
    public string DueText => Mandatory ? "no deadline" : FormatTime(TimeLeft);

    /// <summary>Player-facing product name (corporate catalogue wording).</summary>
    public static string ProductName(ResourceType type)
    {
        switch (type)
        {
            case ResourceType.Meat: return "Fresh Cuts";
            case ResourceType.Mince: return "Mince";
            case ResourceType.Fillet: return "Premium Fillet";
            case ResourceType.Sausage: return "Sunny Sausages";
            default: return type.ToString();
        }
    }

    /// <summary>Formats seconds as m:ss (ceil, so 0:00 only appears at the very end).</summary>
    public static string FormatTime(float seconds)
    {
        int s = Mathf.Max(0, Mathf.CeilToInt(seconds));
        return $"{s / 60}:{s % 60:00}";
    }
}
