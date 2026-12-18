using System.Collections.Generic;
using UnityEngine;

/// <summary>All feed types. Single source for feed names, prices, growth profiles and crisis modifiers.</summary>
[CreateAssetMenu(menuName = "Long Pigs/Data/Feed Catalog", fileName = "FeedCatalog")]
public class FeedCatalog : ScriptableObject
{
    [Tooltip("Feed definitions. Store offers keep this order (Feed first, then GrowMax).")]
    public List<FeedDefinition> feeds = new List<FeedDefinition>();
    [Tooltip("Feed Store price multiplier per act (index 0 = Act 1).")]
    public float[] priceMultiplierByAct = { 1f, 1f, 1f };

    [System.NonSerialized] private Dictionary<FeedType, FeedDefinition> fallbacks;

    /// <summary>Definition of a feed type. Never null: a type missing from the list uses the code default (warning once).</summary>
    public FeedDefinition Get(FeedType type)
    {
        if (feeds != null)
            foreach (FeedDefinition f in feeds)
                if (f != null && f.feedType == type) return f;
        fallbacks ??= new Dictionary<FeedType, FeedDefinition>();
        if (!fallbacks.TryGetValue(type, out FeedDefinition d))
        {
            Debug.LogWarning($"[FeedCatalog] {name}: no FeedDefinition for {type}, using code defaults.", this);
            d = FeedDefinition.CreateDefault(type);
            d.hideFlags = HideFlags.DontSave;
            fallbacks[type] = d;
        }
        return d;
    }

    /// <summary>Definition stored as the given resource, or null when no feed uses it.</summary>
    public FeedDefinition GetByResource(ResourceType resource)
    {
        if (feeds != null)
            foreach (FeedDefinition f in feeds)
                if (f != null && f.resource == resource) return f;
        return null;
    }

    /// <summary>Feeds offered in the Feed Store, in list order.</summary>
    public List<FeedDefinition> StoreOffers()
    {
        var list = new List<FeedDefinition>();
        if (feeds != null)
            foreach (FeedDefinition f in feeds)
                if (f != null && f.soldInStore) list.Add(f);
        return list;
    }

    /// <summary>Feed Store price multiplier for a 1-based act.</summary>
    public float PriceMultiplier(int act) => DataUtil.PerAct(priceMultiplierByAct, act, 1f);

    /// <summary>Runtime catalog with the code defaults (Feed, GrowMax, Filler).</summary>
    public static FeedCatalog CreateDefault()
    {
        var c = CreateInstance<FeedCatalog>();
        c.name = "FeedCatalog (default)";
        c.feeds.Add(FeedDefinition.CreateDefault(FeedType.Standard));
        c.feeds.Add(FeedDefinition.CreateDefault(FeedType.GrowMax));
        c.feeds.Add(FeedDefinition.CreateDefault(FeedType.Cheap));
        return c;
    }

    private void OnValidate()
    {
        if (priceMultiplierByAct == null || priceMultiplierByAct.Length == 0) priceMultiplierByAct = new[] { 1f };
        for (int i = 0; i < priceMultiplierByAct.Length; i++) priceMultiplierByAct[i] = Mathf.Max(0f, priceMultiplierByAct[i]);
    }
}
