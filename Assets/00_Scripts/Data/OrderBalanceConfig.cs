using UnityEngine;

/// <summary>
/// Order generation, timing, penalties and rounding. Per-act values (deadline, pay factor, two-line chance) live on
/// RunScheduleConfig.ActDefinition; products, prices and act weights on ProductDefinition; slot counts on RunRulesConfig.
/// </summary>
[CreateAssetMenu(menuName = "Long Pigs/Data/Order Balance", fileName = "OrderBalanceConfig")]
public class OrderBalanceConfig : ScriptableObject
{
    [Header("Timing (seconds)")]
    [Tooltip("Orders only start arriving once the run was started (main menu / RunFlow).")]
    public bool waitForRunStart = true;
    [Min(0f)] public float firstOrderDelay = 12f;
    [Tooltip("Delay between the first and second order of a run.")]
    [Min(0f)] public float initialStagger = 40f;
    [Tooltip("Seconds until a freed slot gets its next offer.")]
    [Min(0f)] public float refillDelay = 8f;
    [Tooltip("Accept window: an offer not accepted within this many seconds is withdrawn.")]
    [Min(0f)] public float offerWindow = 25f;
    [Tooltip("Extra deadline factor for an order with two product lines.")]
    [Min(0f)] public float twoLineDeadlineBonus = 0.25f;
    [Tooltip("Extra time for the first timed order of a run.")]
    [Min(0f)] public float firstOrderBonusTime = 90f;
    [Tooltip("Accept window of the first timed offer.")]
    [Min(0f)] public float firstOfferWindow = 45f;

    [Header("Mandatory first contract (no timer)")]
    public ResourceType firstContractProduct = ResourceType.Meat;
    [Min(1)] public int firstContractAmount = 4;
    [Min(5)] public int firstContractReward = 160;

    [Header("Generation")]
    [Tooltip("+/- fraction of random variation on amount and deadline.")]
    [Range(0f, 0.5f)] public float variation = 0.15f;
    [Tooltip("Share of the variation applied to the deadline.")]
    [Range(0f, 1f)] public float deadlineVariationScale = 0.5f;
    [Tooltip("The first N offers of a run are always Fresh Cut.")]
    [Min(0)] public int tutorialMeatOffers = 2;
    [Tooltip("Lower bound of GameState.TargetMultiplier used for amounts.")]
    [Min(0.01f)] public float minTargetMultiplier = 0.1f;

    [Header("Missed order")]
    [Tooltip("Share of the reward taken as a penalty when an accepted order runs out.")]
    [Range(0f, 1f)] public float missPenaltyShare = 0.2f;
    [Min(0)] public int missPenaltyMin = 10;

    [Header("Rounding")]
    [Tooltip("Rewards and penalties are rounded to this many dollars.")]
    [Min(1)] public int moneyRoundTo = 5;
    [Tooltip("Smallest reward of a generated order.")]
    [Min(1)] public int minReward = 5;
    [Tooltip("Deadlines are rounded to this many seconds.")]
    [Min(1f)] public float deadlineRoundTo = 5f;

    /// <summary>Penalty for a missed reward (share, rounded, at least missPenaltyMin).</summary>
    public int Penalty(int reward) => Mathf.Max(missPenaltyMin, DataUtil.RoundToInt(reward * missPenaltyShare, moneyRoundTo));

    /// <summary>Reward for an order value after the act's pay factor (rounded, at least minReward).</summary>
    public int Reward(float valueAfterPayFactor) => Mathf.Max(minReward, DataUtil.RoundToInt(valueAfterPayFactor, moneyRoundTo));
}
