using System;
using System.Collections.Generic;

// Shared contract between all tasks (see "Task Breakdown" in the GDD).
// Tasks talk to each other only through the types, events and access points in this file.
// Change this file only by agreement with the team.

public enum FeedType { Cheap, Standard, GrowMax }

public enum ResourceType { Money, FeedCheap, FeedStandard, FeedGrowMax, Meat, Mince, Fillet, Sausage }

public class LongPigData
{
    public int Id;
    public string Name;
    public float Weight;            // kg
    public float Health, Stress;    // 0..1
    public bool Alive = true;
}

public interface IPen
{
    IReadOnlyList<LongPigData> Pigs { get; }
    int Capacity { get; }
    FeedType Feed { get; set; }
    bool TryAddPig(LongPigData pig);
    void RemovePig(LongPigData pig);
}

public class CrisisInfo
{
    public string Title, Description;
    public string[] Options;
    public Action<int> Choose;      // called with the index of the chosen option
}

public struct RunSummary
{
    public int Processed, Died, CoveredUp, OrdersMet, OrdersMissed, ManagerNumber;
    public string[] FirstNames;
    public bool Promoted;
}

public interface IResources
{
    int Get(ResourceType type);
    void Add(ResourceType type, int amount);
    bool TrySpend(ResourceType type, int amount);
    event Action Changed;
}

public static class Services
{
    public static IResources Resources;
}

public static class GameState
{
    public static float TargetMultiplier = 1f;
    public static int Act = 1;
}

public static class GameEvents
{
    public static Action<LongPigData> PigSentToButcher, PigProcessed, PigDied;
    public static Action OrderReceived, OrderCompleted, OrderMissed, CoveredUp;
    public static Action<CrisisInfo> CrisisStarted;
    public static Action<int> ActChanged;   // 1..3 = act starts, 4 = time is up
    public static Action<RunSummary> GameOver, Promoted;
}

/// <summary>
/// What a Processing Plant is tooled for. Auto = "follow open orders": the plant picks the processed product with the
/// largest unmet accepted-order demand (see ProcessingPlant.Choice). Added for the automation package (AUT).
/// </summary>
public enum PlantProduct { Mince, Fillet, Sausage, Auto }
