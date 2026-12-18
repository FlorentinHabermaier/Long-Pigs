using System;
using UnityEngine;

/// <summary>Per-minute effects of a feed while a pig is fed.</summary>
[Serializable]
public struct FeedGrowthProfile
{
    [Tooltip("kg gained per minute while fed.")] public float weightGainPerMinute;
    [Tooltip("Health change per minute while fed (negative = damage).")] public float healthPerMinute;
    [Tooltip("Stress change per minute while fed.")] public float stressPerMinute;

    public FeedGrowthProfile(float weightGain, float health, float stress)
    {
        weightGainPerMinute = weightGain;
        healthPerMinute = health;
        stressPerMinute = stress;
    }
}

/// <summary>One feed type: store offer, growth profile and crisis modifiers.</summary>
[CreateAssetMenu(menuName = "Long Pigs/Data/Feed Definition", fileName = "Feed")]
public class FeedDefinition : ScriptableObject
{
    [Header("Identity")]
    public FeedType feedType = FeedType.Standard;
    [Tooltip("Stock resource this feed is stored as.")]
    public ResourceType resource = ResourceType.FeedStandard;
    [Tooltip("Name shown to the player.")]
    public string displayName = "Feed";
    [Tooltip("Short description (tooltips).")]
    [TextArea(2, 3)] public string description = "Everyday feed. Every long pig eats one ration every few seconds.";
    [Tooltip("Sprite path under Resources/UI (LPSprites).")]
    public string iconPath = LPSprites.Feed;

    [Header("Feed Store")]
    [Tooltip("Offered in the Feed Store.")]
    public bool soldInStore = true;
    [Tooltip("Price of one sack.")]
    [Min(0)] public int pricePerSack = 3;
    [Tooltip("Feed units one sack adds.")]
    [Min(1)] public int sackSize = 1;

    [Header("Growth (per minute, while fed)")]
    public FeedGrowthProfile profile = new FeedGrowthProfile(12f, 0f, 0.02f);

    [Header("Crisis modifiers")]
    [Tooltip("Extra fight pressure on pens with this feed.")]
    [Min(0f)] public float fightPressureBonus = 0f;
    [Tooltip("Extra disease pressure on pens with this feed.")]
    [Min(0f)] public float diseasePressureBonus = 0f;
    [Tooltip("Unrest per minute per act (index 0 = Act 1) on pens with this feed, at any occupancy.")]
    public float[] unrestPerMinuteByAct = { 0f, 0f, 0f };
    [Tooltip("Treatment price factor for pens with this feed.")]
    [Min(1f)] public float treatmentCostFactor = 1f;

    /// <summary>Unrest per minute in a 1-based act.</summary>
    public float UnrestPerMinute(int act) => DataUtil.PerAct(unrestPerMinuteByAct, act, 0f);

    /// <summary>A new definition with the current code values of the given feed.</summary>
    public static FeedDefinition CreateDefault(FeedType type)
    {
        var d = CreateInstance<FeedDefinition>();
        d.feedType = type;
        switch (type)
        {
            case FeedType.GrowMax:
                d.name = "GrowMax";
                d.resource = ResourceType.FeedGrowMax;
                d.displayName = "GrowMax";
                d.description = "One dose makes a long pig grow much faster for a while, at the expense of its welfare.";
                d.iconPath = LPSprites.GrowMax;
                d.soldInStore = true;
                d.pricePerSack = 15;
                d.sackSize = 1;
                d.profile = new FeedGrowthProfile(22f, -0.06f, 0.25f);
                d.fightPressureBonus = 0.15f;
                d.diseasePressureBonus = 0.1f;
                d.unrestPerMinuteByAct = new[] { 0f, 0.6f, 0.9f };
                d.treatmentCostFactor = 1.5f;
                break;
            case FeedType.Cheap:
                d.name = "Filler";
                d.resource = ResourceType.FeedCheap;
                d.displayName = "Filler";
                d.description = "";
                d.iconPath = LPSprites.Feed;
                d.soldInStore = false;
                d.pricePerSack = 0;
                d.sackSize = 1;
                d.profile = new FeedGrowthProfile(7f, -0.07f, 0.03f);
                d.diseasePressureBonus = 0.25f;
                break;
            default:
                d.name = "Feed"; // field initializers hold the Feed values
                break;
        }
        return d;
    }

    private void OnValidate()
    {
        if (unrestPerMinuteByAct == null || unrestPerMinuteByAct.Length == 0) unrestPerMinuteByAct = new[] { 0f };
    }
}
