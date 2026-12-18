using UnityEngine;

/// <summary>Conveyors, Dispatchery and pen belt output.</summary>
[CreateAssetMenu(menuName = "Long Pigs/Data/Automation", fileName = "AutomationConfig")]
public class AutomationConfig : ScriptableObject
{
    [Header("Belts")]
    [Tooltip("Belt speed in tiles per second.")]
    [Min(0.01f)] public float beltSpeed = 1.5f;
    [Tooltip("Minimum distance between two items on a belt, in tiles.")]
    [Range(0.05f, 1f)] public float itemSpacing = 0.5f;
    [Tooltip("Seconds a fault must last before a tile counts as jammed.")]
    [Min(0f)] public float jamAfterSeconds = 8f;
    [Tooltip("Seconds a blocked tile waits before it flashes.")]
    [Min(0f)] public float blockedFlashAfterSeconds = 0.4f;
    [Tooltip("Items on tiles blocked at least this long no longer count as flowing (ConveyorNetwork.FlowingItemCount).")]
    [Min(0f)] public float flowingStuckAfterSeconds = 10f;
    [Tooltip("Seconds between two long pigs stepping from a pen onto its output belt.")]
    [Min(0.1f)] public float penAutoShipInterval = 0.8f;

    [Header("Dispatchery")]
    [Tooltip("Surplus sold at the Dispatchery earns this share of the act's order price per unit.")]
    [Range(0f, 1f)] public float spotPriceFactor = 0.5f;
    [Tooltip("Ship every fulfilled accepted order by itself (initial state).")]
    public bool dockAutoShip = true;
    [Tooltip("Seconds (game time) between two auto-ship checks.")]
    [Min(0.05f)] public float dockAutoShipInterval = 0.5f;
}
