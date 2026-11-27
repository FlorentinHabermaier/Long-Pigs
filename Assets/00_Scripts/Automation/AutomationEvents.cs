using System;
using UnityEngine;

/// <summary>
/// Numbers of the automation layer (conveyor belts, shipping dock). One place so the design note
/// (Docs/Design/automation.md) and the balance sim (Docs/Prototype/Balance/sim_automation.py) can name them.
/// </summary>
public static class AutomationBalance
{
    /// <summary>Price of one conveyor tile.</summary>
    public const int BeltCost = 5;
    /// <summary>Price of a Shipping Dock (2x2).</summary>
    public const int DockCost = 50; // ECO1: 75 -> 50 (eco1 payback: dock + ~6 belt tiles pay back in ~3-4 min at a 10 s chore round)
    /// <summary>Belt speed in tiles per second.</summary>
    public const float BeltSpeed = 1.5f;
    /// <summary>Minimum distance between two items on a belt, in tiles (2 items per tile at most).</summary>
    public const float ItemSpacing = 0.5f;
    /// <summary>Spot price of surplus goods as a share of the act's order price per unit.</summary>
    public const float SpotPriceFactor = 0.5f;
    /// <summary>Most Meat a Butcher puts into one crate.</summary>
    public const int MeatPerCrate = 5;
}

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
    /// A Shipping Dock shipped goods: product, units, money paid right now (spot sale, or the reward of an order this
    /// delivery completed; 0 for a partial delivery) and whether they went to an order (false = sold as surplus).
    /// </summary>
    public static event Action<ResourceType, int, int, bool> ItemShipped;
    /// <summary>A Processing Plant changed its product choice (plant, new choice).</summary>
    public static event Action<ProcessingPlant, PlantProduct> ProductionChoiceChanged;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        BeltPlaced = null;
        AutoShipEnabled = null;
        UnitAutoShipped = null;
        ItemShipped = null;
        ProductionChoiceChanged = null;
    }

    internal static void RaiseBeltPlaced(int placed, int rerouted) => Safe(() => BeltPlaced?.Invoke(placed, rerouted));
    internal static void RaiseAutoShipEnabled(Pen pen) => Safe(() => AutoShipEnabled?.Invoke(pen));
    internal static void RaiseUnitAutoShipped(Pen pen, LongPigData pig) => Safe(() => UnitAutoShipped?.Invoke(pen, pig));
    internal static void RaiseItemShipped(ResourceType product, int units, int money, bool toOrder) =>
        Safe(() => ItemShipped?.Invoke(product, units, money, toOrder));
    internal static void RaiseProductionChoiceChanged(ProcessingPlant plant, PlantProduct choice) =>
        Safe(() => ProductionChoiceChanged?.Invoke(plant, choice));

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
