using UnityEngine;

/// <summary>Weight / health thresholds of a long pig, shared by simulation, pen, panels and visuals.</summary>
[CreateAssetMenu(menuName = "Long Pigs/Data/Pig Balance", fileName = "PigBalanceConfig")]
public class PigBalanceConfig : ScriptableObject
{
    [Header("Weight thresholds (kg)")]
    [Tooltip("Market weight: a pig at or above this is ready (ring, panel, default Auto-ship weight).")]
    [Min(1f)] public float marketKg = 90f;
    [Tooltip("Below this weight a pig is underweight (thin, loses health).")]
    [Min(1f)] public float underweightKg = 35f;
    [Tooltip("Above this weight a pig is obese (heart strain).")]
    [Min(1f)] public float obeseKg = 120f;
    [Tooltip("Hard upper weight limit.")]
    [Min(1f)] public float maxWeightKg = 180f;
    [Tooltip("Living pigs below this weight are refused by the Harvestry and condemned (0 Fresh Cut) if they reach it.")]
    [Min(0f)] public float minSlaughterKg = 60f;

    [Header("Health")]
    [Tooltip("Health below which a pig counts as sick.")]
    [Range(0f, 1f)] public float sickHealthThreshold = 0.4f;

    [Header("New pigs")]
    [Tooltip("Weight given to a pig that enters a pen without one.")]
    [Min(1f)] public float startWeightKg = 45f;
    [Tooltip("Health given to a pig that enters a pen without one.")]
    [Range(0.01f, 1f)] public float startHealth = 1f;
    [Tooltip("Weight range (kg) of a newly bought / spawned pig.")]
    public Vector2 spawnWeightRangeKg = new Vector2(40f, 50f);
    [Tooltip("Health range of a newly bought pig.")]
    public Vector2 newPigHealthRange = new Vector2(0.9f, 1f);
    [Tooltip("Stress range of a newly bought pig.")]
    public Vector2 newPigStressRange = new Vector2(0.05f, 0.15f);

    [Header("Auto-ship weight (per-pen stepper)")]
    [Min(1f)] public float autoShipWeightMinKg = 60f;
    [Min(1f)] public float autoShipWeightMaxKg = 130f;

    private void OnValidate()
    {
        underweightKg = Mathf.Max(1f, underweightKg);
        marketKg = Mathf.Max(underweightKg, marketKg);
        obeseKg = Mathf.Max(marketKg, obeseKg);
        maxWeightKg = Mathf.Max(obeseKg, maxWeightKg);
        autoShipWeightMaxKg = Mathf.Max(autoShipWeightMinKg, autoShipWeightMaxKg);
        spawnWeightRangeKg = DataUtil.Ordered(spawnWeightRangeKg, 1f, float.MaxValue);
        newPigHealthRange = DataUtil.Ordered(newPigHealthRange, 0f, 1f);
        newPigStressRange = DataUtil.Ordered(newPigStressRange, 0f, 1f);
    }
}
