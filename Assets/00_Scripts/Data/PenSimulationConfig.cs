using UnityEngine;

/// <summary>Per-pen simulation rates (all per minute of game time). Feed effects live on FeedDefinition.</summary>
[CreateAssetMenu(menuName = "Long Pigs/Data/Pen Simulation", fileName = "PenSimulationConfig")]
public class PenSimulationConfig : ScriptableObject
{
    [Header("Simulation")]
    [Tooltip("Seconds of game time between simulation ticks.")]
    [Min(0.05f)] public float tickInterval = 0.5f;

    [Header("Feeding")]
    [Tooltip("A fed pig stays fed this many game seconds, then it starves until fed again.")]
    [Min(5f)] public float fedDuration = 60f;
    [Tooltip("A pig counts as hungry (can be fed again) once less than this share of fedDuration is left.")]
    [Range(0f, 1f)] public float hungryAtShareLeft = 0.5f;
    [Tooltip("Feed units each pig eats per feeding.")]
    [Min(0)] public int rationsPerPig = 1;
    [Tooltip("If Services.Resources is missing (isolated testing), pigs are fed for free instead of starving.")]
    public bool freeFeedWithoutResources = true;

    [Header("GrowMax dose")]
    [Tooltip("Seconds of game time one GrowMax dose lasts.")]
    [Min(1f)] public float growMaxDoseSeconds = 60f;

    [Header("Malnutrition (Filler feed, legacy)")]
    [Tooltip("Minutes of Filler after which a pig counts as malnourished (Underweight look).")]
    [Min(0f)] public float malnourishedAfterMinutes = 2f;
    [Tooltip("How fast the malnutrition counter goes down per minute on other feed.")]
    [Min(0f)] public float malnutritionRecoveryPerMinute = 1f;

    [Header("Starvation (per minute, while starving)")]
    public float starvingWeightLossPerMinute = 10f;
    public float starvingHealthPerMinute = -0.25f;
    public float starvingStressPerMinute = 0.30f;

    [Header("Density")]
    [Tooltip("Occupancy (alive / capacity) below which crowding adds no stress.")]
    [Range(0f, 1f)] public float comfortableOccupancy = 0.9f;
    [Tooltip("Extra stress per minute at 100% occupancy (linear from comfortableOccupancy).")]
    public float crowdingStressPerMinute = 0.12f;
    [Tooltip("Upper limit of the crowding factor (1 = at capacity).")]
    [Min(1f)] public float maxCrowdingFactor = 1f;
    [Tooltip("Occupancy above which pigs get crushed / injured.")]
    [Range(0f, 3f)] public float crushOccupancy = 1.3f;
    [Tooltip("Occupancy at which crush damage is at its maximum.")]
    [Range(0.1f, 3f)] public float crushFullOccupancy = 1.5f;
    [Tooltip("Health loss per minute at crushFullOccupancy.")]
    public float crushHealthPerMinute = 0.04f;
    [Tooltip("Stress relief per minute below comfortable occupancy (never below the confinement floor).")]
    public float spaceReliefPerMinute = 0.05f;

    [Header("Confinement")]
    [Tooltip("The minimum stress rises by this per minute a pig has been held.")]
    public float confinementStressFloorPerMinute = 0.18f;
    [Tooltip("Upper limit of the confinement stress floor.")]
    [Range(0f, 1f)] public float confinementStressFloorMax = 0.78f;

    [Header("Fighting")]
    [Tooltip("Stress above which pigs fight each other.")]
    [Range(0f, 1f)] public float fightStressThreshold = 0.7f;
    [Tooltip("Health loss per minute caused by one pig at stress 1 (scales from the threshold).")]
    public float fightHealthPerMinute = 0.12f;
    [Tooltip("Share of an agitated pig's fight damage that goes to the lightest calm pen-mate.")]
    [Range(0f, 1f)] public float fightVictimShare = 0.5f;
    [Tooltip("Stress per minute a victim gains from each pig biting it.")]
    public float victimStressPerMinute = 0.3f;
    [Tooltip("Seconds a pig keeps the Injured look after fight or crush damage.")]
    [Min(0f)] public float injuredDisplaySeconds = 4f;

    [Header("Weight health effects")]
    [Tooltip("Health loss per minute per 10 kg above PigBalanceConfig.obeseKg.")]
    public float obesityHealthPer10KgPerMinute = 0.05f;
    [Tooltip("Health loss per minute while below PigBalanceConfig.underweightKg.")]
    public float underweightHealthPerMinute = 0.08f;

    private void OnValidate()
    {
        crushFullOccupancy = Mathf.Max(crushOccupancy, crushFullOccupancy);
    }
}
