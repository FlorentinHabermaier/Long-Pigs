using System;
using UnityEngine;

/// <summary>
/// Hooks of the automation layer for Marbles, the tutorial and the run tracker. All events are raised on the main
/// thread from the automation code; listeners must not throw (exceptions are caught and logged).
/// </summary>
public static class AutomationEvents
{
    /// <summary>A drag of conveyor tiles was committed (number of NEW tiles placed, tiles re-routed).</summary>
    public static event Action<int, int> BeltPlaced;
    /// <summary>A pen's "Auto-ship at market weight" was switched on.</summary>
    public static event Action<Pen> AutoShipEnabled;
    /// <summary>A unit left a pen on a belt ("hands-free processing").</summary>
    public static event Action<Pen, LongPigData> UnitAutoShipped;
    /// <summary>
    /// A Dispatchery shipped goods: product, units, money paid right now (spot sale, or the reward of an order this
    /// delivery completed; 0 for a partial delivery) and whether they went to an order (false = sold as surplus).
    /// </summary>
    public static event Action<ResourceType, int, int, bool> ItemShipped;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        BeltPlaced = null;
        AutoShipEnabled = null;
        UnitAutoShipped = null;
        ItemShipped = null;
    }

    internal static void RaiseBeltPlaced(int placed, int rerouted) => Safe(() => BeltPlaced?.Invoke(placed, rerouted));
    internal static void RaiseAutoShipEnabled(Pen pen) => Safe(() => AutoShipEnabled?.Invoke(pen));
    internal static void RaiseUnitAutoShipped(Pen pen, LongPigData pig) => Safe(() => UnitAutoShipped?.Invoke(pen, pig));
    internal static void RaiseItemShipped(ResourceType product, int units, int money, bool toOrder) =>
        Safe(() => ItemShipped?.Invoke(product, units, money, toOrder));

    private static void Safe(Action a)
    {
        try { a(); }
        catch (Exception e) { Debug.LogException(e); }
    }
}

/// <summary>A building that takes items from a belt that points into its footprint (an INPUT port).</summary>
public interface IBeltConsumer
{
    /// <summary>Takes the item (true) or refuses it (false: the item waits at the end of the belt).</summary>
    bool TryAcceptFromBelt(BeltItem item, ConveyorBelt from);
}
