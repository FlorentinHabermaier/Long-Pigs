using System;
using UnityEngine;

/// <summary>
/// Butch's texts and his "something new" triggers (plan 1.7, 3.4: Butch speaks only for first-time events and the
/// tutorial; everything else is a banner). Non-visual component on the Butch module root (part of the Butch
/// prefab); one instance per run (scene load), so every
/// "first" resets with a new run.
///
/// First-time triggers handled here (each says one line once per run):
///   first order offered, first order shipped, first order missed, first long pig died, first GrowMax dose,
///   first pen over capacity, first out of feed, first Butchery product.
/// While a sticky (tutorial) line is active the order lines are skipped (the tutorial explains orders itself) but still
/// count as said.
/// Lines owned elsewhere (same wording as the plan, LPButch drops identical text said within 20 s):
///   act change + review notice = ActManager, money-low warning = BrokeRule, starter long pigs + no-tutorial start = RunFlow,
///   tutorial steps = TutorialDirector. Their texts are available as constants below.
/// Texts are ASCII only ("..." not the ellipsis glyph), no seasons / quarter names, no "Marbles".
/// </summary>
[DisallowMultipleComponent]
public class LPButchLines : MonoBehaviour
{
    // ================================================================================================ texts (first-time)

    public const string FirstOrder = "A new order! Accept it with the green check, or turn it down with the red X.";
    public const string FirstShipped = "Shipped and paid. That's how we keep the lights on around here.";
    public const string FirstMissed = "That order ran out of time. Corporate doesn't pay for late meat.";
    public const string FirstDeath = "We lost one. Hungry, sick or crowded long pigs don't last. Corporate calls it shrinkage.";
    public const string FirstGrowMax = "GrowMax! They'll pack on the kilos fast for a while. Don't ask what's in it.";
    public const string FirstOverCapacity = "That Pen is packed past capacity. Crowded long pigs get stressed, sick and start fights.";
    public const string FirstOutOfFeed = "We're out of Feed! Click the Feed Store and buy some before they starve.";
    public const string FirstProduct = "Fresh from the Butchery. Mince, Sausage and Steak pay a lot more than Fresh Cut.";

    // ================================================================================================ texts (said by other modules)

    /// <summary>ActManager on act 2 / 3 start (plan 2.9).</summary>
    public const string TargetsRaised = "Corporate raised the targets. Bigger orders, less pay per piece.";
    /// <summary>ActManager 45 s advance notice (plan 2.9).</summary>
    public const string ReviewSoon = "Heads up: Corporate reviews the numbers in 45 seconds.";
    /// <summary>BrokeRule money-low warning (plan 2.8).</summary>
    public const string RunningOnFumes = "We're running on fumes, boss. Sell something.";
    /// <summary>RunFlow: run without tutorial (plan 2.9).</summary>
    public const string NoTutorialStart = "Build a Pen, a Feed Store and a Harvestry. The first order is on its way.";
    /// <summary>RunFlow: starter long pigs on the first Pen (plan 2.9).</summary>
    public const string StarterPigs = "Four fresh arrivals, courtesy of Corporate.";

    /// <summary>Tutorial lines (plan 2.10), in order. Moods: Regular, Laughing, Explaining x3, Cool, Explaining x3, Approving.</summary>
    public const string TutorialIntro =
        "Howdy Human, so you must be the replacement for our manager who had to... relocate? I'm Butch. I handle the knives around here.";
    public const string TutorialIntro2 = "Corporate wants meat. You want to keep your job. Let's build you a farm.";
    public const string TutorialPen = "Click the hammer and build a Pen.";
    public const string TutorialFeedStore = "They'll get hungry. Build a Feed Store.";
    public const string TutorialBuyFeed = "Click the Feed Store and buy some Feed.";
    public const string TutorialHarvestry = "Now the fun part: build a Harvestry.";
    public static string TutorialHarvest =>
        $"Click the Pen. Long pigs at {GameConfig.Instance.PigBalance.marketKg:0} kg are ready: press HARVEST.";
    public const string TutorialAccept = "An order! Accept it with the green check.";
    public const string TutorialShip = "When all numbers turn green, press the check to ship it.";
    public static string TutorialDone =>
        "That's the job. From now on Corporate sends two orders at a time. Don't go broke, and make it to "
        + LPMenu.Clock(GameConfig.Instance.RunSchedule.TotalRunSeconds) + ".";

    // ================================================================================================ state

    private bool saidOrder, saidShipped, saidMissed, saidDeath, saidGrowMax, saidOverCapacity, saidOutOfFeed, saidProduct;
    private OrderManager hookedOrders;
    private bool runEnded;

    private void OnEnable()
    {
        GameEvents.PigDied += OnPigDied;
        GameEvents.OrderMissed += OnOrderMissed;
        GameEvents.GameOver += OnRunEnded;
        GameEvents.Promoted += OnRunEnded;
        LPGameEvents.OrderShipped += OnOrderShipped;
        LPGameEvents.GrowMaxDosed += OnGrowMaxDosed;
        LPGameEvents.PenOverCapacity += OnPenOverCapacity;
        LPGameEvents.OutOfFeed += OnOutOfFeed;
        LPGameEvents.ProductMade += OnProductMade;
        HookOrders();
    }

    private void OnDisable()
    {
        GameEvents.PigDied -= OnPigDied;
        GameEvents.OrderMissed -= OnOrderMissed;
        GameEvents.GameOver -= OnRunEnded;
        GameEvents.Promoted -= OnRunEnded;
        LPGameEvents.OrderShipped -= OnOrderShipped;
        LPGameEvents.GrowMaxDosed -= OnGrowMaxDosed;
        LPGameEvents.PenOverCapacity -= OnPenOverCapacity;
        LPGameEvents.OutOfFeed -= OnOutOfFeed;
        LPGameEvents.ProductMade -= OnProductMade;
        UnhookOrders();
    }

    private void OnDestroy() => OnDisable();

    private void Update()
    {
        // OrderManager may be created after Butch: hook it as soon as it exists.
        if (hookedOrders == null || hookedOrders != OrderManager.Instance) HookOrders();
    }

    private void HookOrders()
    {
        OrderManager om = OrderManager.Instance;
        if (om == hookedOrders) return;
        UnhookOrders();
        if (om == null) return;
        hookedOrders = om;
        om.OrderArrived += OnOrderArrived;
    }

    private void UnhookOrders()
    {
        if (hookedOrders != null) hookedOrders.OrderArrived -= OnOrderArrived;
        hookedOrders = null;
    }

    private void OnRunEnded(RunSummary _) => runEnded = true;

    // ================================================================================================ triggers

    private void SayOnce(ref bool said, string text, LPMood mood, int priority = 1, bool skipDuringTutorial = false)
    {
        if (said || runEnded) return;
        said = true;
        if (skipDuringTutorial && LPButch.StickyActive) return;
        LPUI.Say(text, mood, priority);
    }

    private void OnOrderArrived(Order o) => SayOnce(ref saidOrder, FirstOrder, LPMood.Explaining, 1, true);
    private void OnOrderShipped(Order o, int reward) => SayOnce(ref saidShipped, FirstShipped, LPMood.Approving, 1, true);
    private void OnOrderMissed() => SayOnce(ref saidMissed, FirstMissed, LPMood.Annoyed, 2);
    private void OnPigDied(LongPigData pig) => SayOnce(ref saidDeath, FirstDeath, LPMood.Annoyed, 1);
    private void OnGrowMaxDosed(Pen pen, int doses) => SayOnce(ref saidGrowMax, FirstGrowMax, LPMood.Laughing, 1);
    private void OnPenOverCapacity(Pen pen) => SayOnce(ref saidOverCapacity, FirstOverCapacity, LPMood.Thinking, 1);
    private void OnOutOfFeed() => SayOnce(ref saidOutOfFeed, FirstOutOfFeed, LPMood.Annoyed, 2);
    private void OnProductMade(ResourceType product) => SayOnce(ref saidProduct, FirstProduct, LPMood.Cool, 1);
}
