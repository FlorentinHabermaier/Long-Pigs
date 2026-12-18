using UnityEngine;

/// <summary>Harvestry (class Butcher): processing time and Fresh Cut yield per long pig.</summary>
[CreateAssetMenu(menuName = "Long Pigs/Data/Harvestry", fileName = "HarvestryConfig")]
public class HarvestryConfig : ScriptableObject
{
    [Header("Processing")]
    [Tooltip("Fixed seconds per unit, independent of weight.")]
    [Min(0.1f)] public float baseSecondsPerPig = 3f;
    [Tooltip("Additional seconds per kg of live weight.")]
    [Min(0f)] public float secondsPerKg = 0.04f;
    [Tooltip("Speed bonus per building level above 1 (0.25 = +25% per level).")]
    [Min(0f)] public float speedBonusPerLevel = 0.25f;

    [Header("Yield")]
    [Tooltip("Live weight (kg) that yields nothing. Fresh Cut = (weight - this) * meatPerKg * health factor.")]
    [Min(0f)] public float yieldBaseKg = 50f;
    [Tooltip("Fresh Cut per kg above yieldBaseKg.")]
    [Min(0f)] public float meatPerKg = 0.12f;
    [Tooltip("Yield multiplier at Health 0 (lerps to 1 at Health 1).")]
    [Range(0f, 1f)] public float yieldAtZeroHealth = 0.6f;
    [Tooltip("Below this health-based yield factor at least 1 Fresh Cut is trimmed.")]
    [Range(0f, 1f)] public float trimVisibleBelowFactor = 0.9f;
    [Tooltip("Minimum Fresh Cut per unit at or above PigBalanceConfig.minSlaughterKg.")]
    [Min(0)] public int minMeatPerPig = 1;

    [Header("Automation")]
    [Tooltip("Units waiting in line before an input belt has to hold the next one.")]
    [Min(1)] public int beltQueueLimit = 3;
}
