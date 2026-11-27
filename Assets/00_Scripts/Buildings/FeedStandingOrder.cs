using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Feed automation (fix round 2): the last recurring chore of a belted farm.
///
/// <b>Standing order</b> (Feed Store inspector toggle): every few game seconds, each feed that a pen eats is topped up
/// to <see cref="TargetMinutes"/> of burn, one sack at a time, at the normal sack price. The farm never starves while
/// you look away; an empty budget stops it.
///
/// <b>Top up now</b> (Shift + Restock key, status-bar feed chips): the same top-up at the plain price, once.
/// Needs a Feed Store on the farm (<see cref="FeedStore.Primary"/>).
/// </summary>
public static class FeedStandingOrder
{
    public const int MinTargetMinutes = 1, MaxTargetMinutes = 6;
    private const float TickSeconds = 2f;
    /// <summary>At most this many automatic sacks per feed per tick (a big farm catches up within a few ticks).</summary>
    private const int MaxSacksPerTick = 3;

    public static bool Enabled;
    private static int targetMinutes = 1; // ECO1: 2 -> 1 min (a 2 min buffer tied up the cash a packed farm runs on)
    private static float tickT;
    private static int sacksThisRun, spentThisRun;
    private static float nextAlertT;
    private static int pendingAlertSacks, pendingAlertSpent;
    private static readonly HashSet<FeedType> inUse = new HashSet<FeedType>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        Enabled = false;
        targetMinutes = 1;
        tickT = 0f;
        sacksThisRun = spentThisRun = 0;
        nextAlertT = 0f;
        pendingAlertSacks = pendingAlertSpent = 0;
    }

    /// <summary>Called on every scene (re)load so a restarted run starts without a standing order.</summary>
    public static void ResetForNewRun() => ResetStatics();

    public static int TargetMinutes
    {
        get => targetMinutes;
        set => targetMinutes = Mathf.Clamp(value, MinTargetMinutes, MaxTargetMinutes);
    }

    public static int SacksThisRun => sacksThisRun;
    public static int SpentThisRun => spentThisRun;

    /// <summary>Sack price the standing order pays (the normal price).</summary>
    public static int StandingPrice(FeedStore store, FeedType f) =>
        store != null ? store.GetSackPrice(store.IndexOf(f)) : 0;

    /// <summary>Driven by the primary Feed Store (game time: a pause pauses the standing order).</summary>
    public static void Tick(FeedStore store, float dt)
    {
        if (!Enabled || store == null || dt <= 0f) return;
        tickT -= dt;
        if (tickT > 0f) return;
        tickT = TickSeconds;
        int sacks = TopUp(store, targetMinutes, MaxSacksPerTick, out int spent, out _);
        if (sacks > 0)
        {
            sacksThisRun += sacks;
            spentThisRun += spent;
            pendingAlertSacks += sacks;
            pendingAlertSpent += spent;
        }
        if (pendingAlertSacks > 0 && Time.time >= nextAlertT)
        {
            nextAlertT = Time.time + 30f;
            AlertFeedUI.Post($"Standing order: {pendingAlertSacks} sack{(pendingAlertSacks == 1 ? "" : "s")} of feed for {UITheme.Money(pendingAlertSpent)}",
                UIStatus.Automated, (Building)null, 6f, "feedstanding");
            pendingAlertSacks = pendingAlertSpent = 0;
        }
    }

    /// <summary>
    /// Buys sacks so every feed in use lasts at least <paramref name="minutes"/> at the current burn. Returns the sacks
    /// bought; <paramref name="fail"/> says why it stopped early (null = done).
    /// </summary>
    public static int TopUp(FeedStore store, float minutes, int maxSacksPerFeed, out int spent, out string fail)
    {
        spent = 0;
        fail = null;
        if (store == null) { fail = "No Feed Store on the farm. Build one (4)."; return 0; }
        IResources res = store.GetResources();
        if (res == null) { fail = "The ledger is offline."; return 0; }

        inUse.Clear();
        foreach (Pen p in Pen.All) if (p != null && !p.IsPreview && p.AliveCount > 0) inUse.Add(p.Feed);
        if (inUse.Count == 0) { fail = "No pen eats anything right now."; return 0; }

        int bought = 0;
        foreach (FeedType f in inUse)
        {
            int idx = store.IndexOf(f);
            FeedStore.FeedOffer offer = store.GetOffer(idx);
            if (offer == null) continue;
            float perMin = FeedStats.BurnPerMinute(f);
            if (perMin <= 0.001f) continue;
            int want = Mathf.CeilToInt(perMin * minutes) - res.Get(FeedStore.ToResource(f));
            if (want <= 0) continue;
            int sacks = Mathf.Min(maxSacksPerFeed, Mathf.CeilToInt(want / (float)Mathf.Max(1, offer.sackSize)));
            int price = store.GetSackPrice(idx);
            for (int i = 0; i < sacks; i++)
            {
                if (!res.TrySpend(ResourceType.Money, price))
                {
                    fail = "Budget ran out (" + UITheme.Money(price) + " per sack of " + InspectorNames.Feed(f) + ").";
                    break;
                }
                res.Add(FeedStore.ToResource(f), offer.sackSize);
                spent += price;
                bought++;
            }
            if (fail != null) break;
        }
        inUse.Clear();
        return bought;
    }

    /// <summary>Shift + Restock: top every feed in use up to the standing-order target (min. 3 min), plain price.</summary>
    public static void TopUpNow(UIButton feedbackAt)
    {
        FeedStore store = FeedStore.Primary;
        float minutes = Mathf.Max(3, targetMinutes);
        int n = TopUp(store, minutes, 50, out int spent, out string fail);
        if (n > 0)
            AlertFeedUI.Post($"Feed restocked: {n} sack{(n == 1 ? "" : "s")} for {UITheme.Money(spent)} ({minutes:0} min for every pen)",
                UIStatus.Working, (Building)null, 6f, "feedrestock");
        else if (fail == null) fail = "Every feed in use already lasts " + minutes.ToString("0") + " min or more.";
        if (fail != null)
        {
            if (feedbackAt != null) feedbackAt.Fail(fail);
            else InspectorUI.Log(fail, true);
        }
    }
}
