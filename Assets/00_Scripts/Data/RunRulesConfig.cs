using UnityEngine;

/// <summary>Run rules: order slots, starter long pigs and the broke = fired rule.</summary>
[CreateAssetMenu(menuName = "Long Pigs/Data/Run Rules", fileName = "RunRulesConfig")]
public class RunRulesConfig : ScriptableObject
{
    [Header("Order slots")]
    [Tooltip("Order slots while the tutorial runs.")]
    [Range(1, 2)] public int tutorialOrderSlots = 1;
    [Tooltip("Order slots in a normal run (and after the tutorial).")]
    [Range(1, 2)] public int runOrderSlots = 2;

    [Header("Starter long pigs (first Pen of the run)")]
    public bool giveStarterPigs = true;
    [Min(0)] public int starterPigCount = 4;
    [Tooltip("Mean weight (kg) of a starter pig.")]
    [Min(1f)] public float starterPigWeightKg = 75f;
    [Tooltip("Starter weight varies by +/- this many kg.")]
    [Min(0f)] public float starterWeightSpreadKg = 3f;

    [Header("Broke rule")]
    [Tooltip("Money below this = cannot buy anything.")]
    [Min(1)] public int brokeMinAffordable = 5;
    [Tooltip("Seconds of game time the broke conditions must hold before the run ends.")]
    [Min(0f)] public float brokeHoldSeconds = 3f;
    [Tooltip("Seconds of game time between two broke checks.")]
    [Min(0.05f)] public float brokeCheckInterval = 0.5f;
}
