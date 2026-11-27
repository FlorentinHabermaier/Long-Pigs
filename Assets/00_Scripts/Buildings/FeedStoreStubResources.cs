using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// T03 - local fallback budget used by the Feed Store ONLY while Services.Resources is null
/// (isolated testing before the real resource task exists). It is never assigned to
/// Services.Resources, so it cannot shadow the real implementation.
/// </summary>
public sealed class FeedStoreStubResources : IResources
{
    public const int StartingMoney = 300;

    private static FeedStoreStubResources instance;
    public static FeedStoreStubResources Instance
    {
        get
        {
            if (instance == null)
            {
                instance = new FeedStoreStubResources();
                Debug.LogWarning("[FeedStore] Services.Resources is null - using a local stub budget " +
                                 $"(${StartingMoney}). Feed bought now is NOT visible to other systems.");
            }
            return instance;
        }
    }

    private readonly Dictionary<ResourceType, int> amounts = new Dictionary<ResourceType, int>();

    public event Action Changed;

    private FeedStoreStubResources()
    {
        amounts[ResourceType.Money] = StartingMoney;
    }

    public int Get(ResourceType type) => amounts.TryGetValue(type, out int v) ? v : 0;

    public void Add(ResourceType type, int amount)
    {
        if (amount == 0)
            return;
        amounts[type] = Mathf.Max(0, Get(type) + amount);
        Changed?.Invoke();
    }

    public bool TrySpend(ResourceType type, int amount)
    {
        if (amount < 0 || Get(type) < amount)
            return false;
        amounts[type] = Get(type) - amount;
        Changed?.Invoke();
        return true;
    }

#if UNITY_EDITOR
    // Reset between play sessions when domain reload is disabled.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => instance = null;
#endif
}
