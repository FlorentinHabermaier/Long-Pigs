using UnityEngine;

/// <summary>Run start stock, demolish refund and undo window (building prices live on the BuildingData assets).</summary>
[CreateAssetMenu(menuName = "Long Pigs/Data/Economy", fileName = "EconomyConfig")]
public class EconomyConfig : ScriptableObject
{
    [Header("Run start stock")]
    [Min(0)] public int startMoney = 1000;
    [Tooltip("Feed units at run start.")]
    [Min(0)] public int startFeed = 40;
    [Tooltip("GrowMax doses at run start.")]
    [Min(0)] public int startGrowMax = 4;
    [Tooltip("Filler units at run start (legacy feed).")]
    [Min(0)] public int startFiller = 0;

    [Header("Demolish / undo")]
    [Tooltip("Share of the paid building cost refunded on demolish.")]
    [Range(0f, 1f)] public float demolishRefundShare = 0.5f;
    [Tooltip("Seconds in which the last placement can be undone.")]
    [Min(0f)] public float undoWindowSeconds = 10f;

    /// <summary>Run start amount of a resource (0 for types not listed).</summary>
    public int StartAmount(ResourceType type)
    {
        switch (type)
        {
            case ResourceType.Money: return startMoney;
            case ResourceType.FeedStandard: return startFeed;
            case ResourceType.FeedGrowMax: return startGrowMax;
            case ResourceType.FeedCheap: return startFiller;
            default: return 0;
        }
    }
}
