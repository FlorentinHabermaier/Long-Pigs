using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>What Marbles is reacting to. One entry per GameEvents trigger plus a few UI-only moments.</summary>
public enum MarblesTrigger
{
    ActStart,           // GameEvents.ActChanged(1..3); the set's act field = the act that starts
    TimeUp,             // GameEvents.ActChanged(4)
    OrderReceived,
    OrderCompleted,
    OrderMissed,
    PigSentToButcher,
    PigProcessed,
    PigDied,            // a single death
    PigDiedMany,        // several deaths inside the coalesce window ({count})
    CoveredUp,
    CrisisStarted,
    GameOver,
    Promoted,
    Idle,               // nothing said for a while: soft tips (Act 1) / unease (Act 3)
    FirstContract       // the run's mandatory first order arrives (no deadline, no decline)
}

/// <summary>How urgently a line wants the bubble. Higher priorities interrupt and push out lower ones.</summary>
public enum MarblesPriority { Chatter = 0, Normal = 1, Important = 2, Critical = 3 }

[Serializable]
public class MarblesLineSet
{
    public MarblesTrigger trigger;
    [Tooltip("0 = any act (fallback). 1..3 = only in that act. For ActStart: the act that starts.")]
    [Range(0, 3)] public int act;
    public MarblesPriority priority = MarblesPriority.Normal;
    [Tooltip("One line is picked at random (no immediate repeats). '||' splits a line into consecutive bubbles.\n" +
             "Tokens: {pig} (name in Act 1, #0347 later), {name}, {id}, {count}, {crisis}, {missed}, {maxMissed}, " +
             "{missedLeft}, {manager}, {processed}, {died}, {collectKey}")]
    [TextArea(2, 4)] public string[] lines = new string[0];

    public bool HasLines => lines != null && lines.Length > 0;
}

/// <summary>
/// Marbles' line table. Lookup: exact (trigger, act) -> (trigger, any act) -> built-in defaults (optional).
/// The game works without any asset: <see cref="MarblesUI"/> falls back to <see cref="CreateDefault"/>.
/// Create via Assets > Create > Long Pigs > Marbles Lines (it is pre-filled with the default lines).
/// </summary>
[CreateAssetMenu(fileName = "MarblesLines", menuName = "Long Pigs/Marbles Lines")]
public class MarblesLines : ScriptableObject
{
    [Tooltip("If a trigger/act has no lines in this asset, use the built-in default lines.")]
    public bool fillMissingFromDefaults = true;

    public List<MarblesLineSet> sets = new List<MarblesLineSet>();

    private static List<MarblesLineSet> defaults;

    private void Reset()
    {
        // New asset starts with the default table so designers edit instead of typing from scratch.
        sets = BuildDefaultSets();
    }

    /// <summary>Find the best line set. Never returns a set without lines; may return null.</summary>
    public MarblesLineSet Find(MarblesTrigger trigger, int act)
    {
        var s = FindIn(sets, trigger, act);
        if (s == null && fillMissingFromDefaults) s = FindDefault(trigger, act);
        return s;
    }

    public static MarblesLineSet FindDefault(MarblesTrigger trigger, int act)
    {
        if (defaults == null) defaults = BuildDefaultSets();
        return FindIn(defaults, trigger, act);
    }

    private static MarblesLineSet FindIn(List<MarblesLineSet> list, MarblesTrigger trigger, int act)
    {
        if (list == null) return null;
        MarblesLineSet any = null;
        foreach (var s in list)
        {
            if (s == null || s.trigger != trigger || !s.HasLines) continue;
            if (s.act == act) return s;
            if (s.act == 0 && any == null) any = s;
        }
        return any;
    }

    /// <summary>Runtime instance filled with the default lines (used when no asset is assigned).</summary>
    public static MarblesLines CreateDefault()
    {
        var so = CreateInstance<MarblesLines>();
        so.name = "MarblesLines (built-in)";
        so.sets = BuildDefaultSets();
        return so;
    }

    /// <summary>Default priority per trigger (used by the defaults).</summary>
    public static MarblesPriority DefaultPriority(MarblesTrigger t)
    {
        switch (t)
        {
            case MarblesTrigger.PigSentToButcher:
            case MarblesTrigger.PigProcessed:
            case MarblesTrigger.Idle:
                return MarblesPriority.Chatter;
            case MarblesTrigger.OrderReceived:
            case MarblesTrigger.OrderCompleted:
            case MarblesTrigger.PigDied:
            case MarblesTrigger.CoveredUp:
                return MarblesPriority.Normal;
            case MarblesTrigger.ActStart:
            case MarblesTrigger.TimeUp:
            case MarblesTrigger.OrderMissed:
            case MarblesTrigger.PigDiedMany:
            case MarblesTrigger.CrisisStarted:
                return MarblesPriority.Important;
            case MarblesTrigger.GameOver:
            case MarblesTrigger.Promoted:
                return MarblesPriority.Critical;
            default:
                return MarblesPriority.Normal;
        }
    }

    // ------------------------------------------------------------------ default lines
    // Voice rules: Marbles never says kill/dead/suffering. Act 1 warm and chummy, uses names.
    // Act 2 corporate, says "units" and IDs. Act 3 clipped, tired, the grin is cracking.

    private static MarblesLineSet S(MarblesTrigger t, int act, params string[] lines)
    {
        return new MarblesLineSet { trigger = t, act = act, priority = DefaultPriority(t), lines = lines };
    }

    public static List<MarblesLineSet> BuildDefaultSets()
    {
        return new List<MarblesLineSet>
        {
            // ---------------- act starts (act = the act that begins)
            S(MarblesTrigger.ActStart, 1,
                "Howdy, Manager! I'm Marbles, and welcome to Sunny Acres! Remember: every body was somebody!" +
                "||I'll walk you through your first harvest. Just follow the <b>Next step</b> note at the top of the screen!"),
            S(MarblesTrigger.ActStart, 2,
                "Quarter two! Corporate has raised the targets. That's how you know they believe in you!" +
                "||Small housekeeping note: we say \"units\" now. Names slow down the paperwork.",
                "Q2, Manager! New targets, same sunshine.||From here on they're units. It's kinder for the spreadsheet."),
            S(MarblesTrigger.ActStart, 3,
                "Q3. Maximum Yield. The targets went up again.||They always go up. Don't look at the pens. Look at the orders.",
                "Final quarter. Corporate wants more. Corporate always wants more.||Smile, Manager. I am."),

            S(MarblesTrigger.TimeUp, 0,
                "That's the fiscal year, Manager! Corporate is reviewing your numbers now...",
                "Time's up. Pens down. The review board has your figures."),

            // ---------------- orders
            S(MarblesTrigger.OrderReceived, 1,
                "Ooh, a new order! Accept it and let's get growing!",
                "Somebody out there is hungry! New order on the board.",
                "Ding ding! An order! Check the deadline before you say yes."),
            S(MarblesTrigger.FirstContract, 0,
                "Your first contract! No rush. Corporate is very patient. This once."),
            S(MarblesTrigger.OrderReceived, 2,
                "New order in. Decline it now or it's yours. Corporate notices both.",
                "Fresh demand, Manager. Demand is never the problem.",
                "Order received. Check the deadline against your units."),
            S(MarblesTrigger.OrderReceived, 3,
                "Another order. Accept. Accept. Accept.",
                "They keep ordering. We keep supplying. That's the deal.",
                "Order. Deadline's tight. They're all tight now."),

            S(MarblesTrigger.OrderCompleted, 1,
                "Order delivered! Somebody's having a lovely dinner tonight!",
                "Delivered! See? Hard work pays. Literally!",
                "Another happy customer! Spend that money on growing the farm!"),
            S(MarblesTrigger.OrderCompleted, 2,
                "Delivered. Units converted to revenue. Nice and tidy.",
                "Order fulfilled. Corporate has already raised the next one.",
                "Payment received. Reinvest it. Growth is the only direction."),
            S(MarblesTrigger.OrderCompleted, 3,
                "Good. More.",
                "Delivered. Nobody asked where it came from. Nobody ever does.",
                "Fulfilled. The number goes up. Keep it going up."),

            S(MarblesTrigger.OrderMissed, 1,
                "Oh dear, an order slipped by! Corporate keeps count: that's {missed} of {maxMissed}.",
                "Missed one! No harm done... mostly. {missedLeft} more and Corporate gets grumpy."),
            S(MarblesTrigger.OrderMissed, 2,
                "Missed delivery logged. {missed} of {maxMissed}. Corporate has... feelings about that.",
                "That's {missed} strikes, Manager. The contract allows {maxMissed}."),
            S(MarblesTrigger.OrderMissed, 3,
                "Another one missed. {missed} of {maxMissed}. They're counting. I'm counting.",
                "{missedLeft} left before they send the next manager. They already have one picked out."),

            // ---------------- pigs
            S(MarblesTrigger.PigSentToButcher, 1,
                "Off you go to processing, {pig}! You were a very good somebody.",
                "Bye-bye, {pig}! Time to harvest!",
                "{pig} is all grown up and off to the Butcher!"),
            S(MarblesTrigger.PigSentToButcher, 2,
                "Unit {pig} routed to processing.",
                "{pig}, harvested on schedule.",
                "Unit {pig} has reached target weight. Moving it along."),
            S(MarblesTrigger.PigSentToButcher, 3,
                "{pig}. Next.",
                "{pig} is going. They're all going.",
                "Processing {pig}. Don't look at it."),

            S(MarblesTrigger.PigProcessed, 1,
                "Processing complete! Fresh product, ready to pack.",
                "All processed! Nothing goes to waste at Sunny Acres!"),
            S(MarblesTrigger.PigProcessed, 2,
                "Yield secured.",
                "Processing complete. Clean, efficient, compliant."),
            S(MarblesTrigger.PigProcessed, 3,
                "Mince is mince.",
                "Processed. It gets quieter every time."),

            S(MarblesTrigger.PigDied, 1,
                "Oh! {pig} has experienced some shrinkage. It happens on even the sunniest farms!",
                "Aw, {pig} won't be making it to market. Keep an eye on feed and crowding!"),
            S(MarblesTrigger.PigDied, 2,
                "Shrinkage: unit {pig}. Remove it before it affects the others.",
                "Unit {pig} is no longer productive. Write it off."),
            S(MarblesTrigger.PigDied, 3,
                "{pig} stopped. Keep the line moving.",
                "Shrinkage. {pig}. I've stopped saying sorry."),

            S(MarblesTrigger.PigDiedMany, 1,
                "Oh my, {count} friends experienced shrinkage at once! Something in the pens isn't right!"),
            S(MarblesTrigger.PigDiedMany, 2,
                "{count} units of shrinkage. Check density and medication. It costs money either way.",
                "Shrinkage event: {count} units. Corporate will see this in the quarterly."),
            S(MarblesTrigger.PigDiedMany, 3,
                "{count} more. Just numbers, Manager. Just numbers.",
                "{count}. I counted. Somebody has to."),

            S(MarblesTrigger.CoveredUp, 1,
                "Quality assurance complete! What a tidy little farm.",
                "All sorted! Nothing to see, nothing to report!"),
            S(MarblesTrigger.CoveredUp, 2,
                "QA complete. The paperwork says everyone's fine. Paperwork is never wrong.",
                "Handled discreetly. Corporate appreciates discretion."),
            S(MarblesTrigger.CoveredUp, 3,
                "Covered. Like always. Smile, Manager.",
                "Another one for the quiet file. The file is very full."),

            S(MarblesTrigger.CrisisStarted, 1,
                "Uh-oh, a little hiccup: {crisis}! Every option is a learning opportunity!",
                "Oopsie! {crisis}. Pick whatever keeps the orders moving!"),
            S(MarblesTrigger.CrisisStarted, 2,
                "{crisis}. Pick the option that costs the least. They all cost something.",
                "Situation: {crisis}. Corporate needs a decision, not feelings."),
            S(MarblesTrigger.CrisisStarted, 3,
                "{crisis} again. You know the options. None of them are good. Pick.",
                "{crisis}. Of course. Choose. Quickly."),

            // ---------------- end of run
            S(MarblesTrigger.GameOver, 0,
                "Your contract has been terminated. A replacement manager has been assigned.||It was lovely working with you, Manager #{manager}. Every body was somebody!"),
            S(MarblesTrigger.Promoted, 0,
                "Promoted! Regional Manager!||Sunny Acres is now one of twelve farms in your care. Twelve, Manager! Every body was somebody!"),

            // ---------------- idle (only when nothing else is happening)
            S(MarblesTrigger.Idle, 1,
                "Tip: Press {collectKey} to collect everything your buildings made!",
                "Tip: Keep an eye on order deadlines. Late is the same as never, for Corporate!",
                "Tip: Happy, well-fed friends grow faster. Better feed costs more, though!",
                "Tip: Full-grown friends can be sent to the Butcher. Raw product becomes mince, fillet or sausage!"),
            S(MarblesTrigger.Idle, 2,
                "Reminder: idle pens are wasted density.",
                "Reminder: orders don't wait. Neither does Corporate.",
                "Reminder: the wellness additive keeps units productive. Mostly."),
            S(MarblesTrigger.Idle, 3,
                "Do you hear that? Me neither. Keep going.",
                "I used to know their names.",
                "Every body was... every body was..."),
        };
    }
}
