using UnityEngine;

/// <summary>Buying long pigs and pen capacity.</summary>
[CreateAssetMenu(menuName = "Long Pigs/Data/Pig Economy", fileName = "PigEconomyConfig")]
public class PigEconomyConfig : ScriptableObject
{
    [Header("Buying")]
    [Tooltip("Price of one long pig in Act 1.")]
    [Min(0)] public int pigBasePrice = 40;
    [Tooltip("Price increase per act after Act 1 (0.0625 = +6.25% per act).")]
    [Min(0f)] public float priceRisePerAct = 0.0625f;
    [Tooltip("Shift + Buy buys this many at once.")]
    [Min(1)] public int bulkBuyCount = 5;

    [Header("Pen capacity")]
    [Tooltip("Long pigs that fit comfortably on one footprint cell.")]
    [Min(1)] public int pigsPerCell = 1;
    [Tooltip("Hard stocking limit as a multiple of capacity (1.5 = up to 150%).")]
    [Range(1f, 3f)] public float maxDensity = 1.5f;
    [Tooltip("Cells used when a pen model has no BuildingShapeUnit children.")]
    [Min(1)] public int fallbackCells = 1;

    /// <summary>Price of one pig in the given act (callers clamp the act to the run's acts, as before: 1..3).</summary>
    public int PigPrice(int act) => Mathf.RoundToInt(pigBasePrice * (1f + (Mathf.Max(1, act) - 1) * priceRisePerAct));
}
