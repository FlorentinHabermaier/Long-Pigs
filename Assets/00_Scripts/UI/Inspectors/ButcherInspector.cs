using System.Collections.Generic;
using TMPro;
using UnityEngine;

/// <summary>
/// Butcher view (ui-spec 7.8 "Butcher view"; audit A1-1, A3-2, C3-1, D10-1). Line (current unit, progress, queue,
/// where units come from), throughput, cold store (bar + Full chip), output route, and a Collect button - collecting is
/// a button, never a side effect of looking.
/// </summary>
public class ButcherInspector : InspectorView
{
    public override BuildingKind Kind => BuildingKind.Butcher;

    private Butcher butcher;
    private TextMeshProUGUI current, queue, throughput, store;
    private UIProgressBar lineBar, storeBar;
    private UIChip fullChip, inChip, outChip;
    private Building inTarget, outTarget;
    private UIButton collect;
    private readonly List<ConveyorBelt> scratch = new List<ConveyorBelt>();

    // farm-wide throughput (GameEvents.PigProcessed has no butcher argument)
    private static readonly Queue<float> processedTimes = new Queue<float>();
    private static bool hooked;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() { processedTimes.Clear(); hooked = false; }

    private static void OnProcessed(LongPigData pig)
    {
        processedTimes.Enqueue(Time.time);
        while (processedTimes.Count > 500) processedTimes.Dequeue();
    }

    protected override void Build()
    {
        if (!hooked) { GameEvents.PigProcessed += OnProcessed; hooked = true; }

        var line = Section("Line", out _);
        current = Text(line, "", UITheme.SizeBody, UITheme.Text, true);
        lineBar = UITheme.ProgressBar(line, 12f, UITheme.Info, 436f);
        queue = Text(line, "", UITheme.SizeSmall, UITheme.TextDim, false, true);
        UITheme.Tooltip(queue.gameObject, "Queue", "Units sent by hand join the least busy Butcher. Input belts add units while fewer than 3 wait.");
        var inRow = HRow(line, UITheme.ChipHeight);
        Text(inRow, "In:", UITheme.SizeSmall, UITheme.TextDim, false, false, 40f);
        inChip = RouteChip(inRow, () => inTarget);

        var tp = Section("Throughput", out _);
        throughput = Text(tp, "", UITheme.SizeSmall, UITheme.TextDim, false, true);

        var cs = Section("Cold store", out _);
        var csRow = HRow(cs, UITheme.ChipHeight);
        store = Text(csRow, "", UITheme.SizeBody, UITheme.Text, true, false, -1f, 1f);
        fullChip = UITheme.Chip(csRow, UIStatus.Blocked);
        storeBar = UITheme.ProgressBar(cs, 12f, UITheme.Ok, 436f);
        UITheme.Tooltip(store.gameObject, "Cold store", "When it is full the line halts until you collect (or an output belt carries crates away).");
        var outRow = HRow(cs, UITheme.ChipHeight);
        Text(outRow, "Out:", UITheme.SizeSmall, UITheme.TextDim, false, false, 40f);
        outChip = RouteChip(outRow, () => outTarget);

        collect = UITheme.Button(Footer, "Collect", Collect, UIIcon.FreshCuts, null, UIButtonStyle.Primary);
        Flex(collect);
    }

    public override void Dispose()
    {
        if (hooked) { GameEvents.PigProcessed -= OnProcessed; hooked = false; }
    }

    public override void Bind(BuildingRef r) { base.Bind(r); butcher = r.Butcher; }
    public override void Unbind() { butcher = null; base.Unbind(); }

    public override string Title => InspectorNames.Of(Ref);

    public override void Refresh()
    {
        if (butcher == null) return;
        LongPigData pig = butcher.CurrentPig;
        if (pig != null) Set(current, (InspectorNames.Act <= 1 ? "Harvesting " : "Processing ") + LongPigNames.DisplayName(pig) + " (" + Mathf.RoundToInt(pig.Weight) + " kg, "
            + UITheme.Duration(butcher.SecondsLeft) + " left, ~" + butcher.EstimateMeat(pig) + " Fresh Cuts)");
        else Set(current, butcher.IsStorageFull ? "Line halted - cold store full" : InspectorNames.Act <= 1 ? "Ready for the next guest" : "Awaiting units");
        SetColor(current, butcher.IsStorageFull ? UITheme.Warn : UITheme.Text);
        lineBar.SetValue(butcher.Progress01);
        lineBar.SetStatus(butcher.IsStorageFull ? UIStatus.Blocked : UIStatus.Working);

        int holding = Butcher.UnassignedCount;
        string q = butcher.QueueLength > 0 ? butcher.QueueLength + " waiting in line" : "Nobody waiting";
        if (butcher.QueueLength > 0)
        {
            var names = new System.Text.StringBuilder();
            int shown = 0;
            foreach (LongPigData w in butcher.Queue)
            {
                if (w == null) continue;
                if (shown == 3) { names.Append(", ..."); break; }
                names.Append(shown == 0 ? ": " : ", ").Append(LongPigNames.DisplayName(w));
                shown++;
            }
            q += names.ToString();
        }
        if (holding > 0) q += ", +" + holding + " in holding";
        Set(queue, q);

        inTarget = butcher.HasInputBelt ? BeltRun.SourceOf(Building, scratch) : null;
        if (butcher.HasInputBelt) inChip.Set(UIIcon.Belt, "Belt from " + (inTarget != null ? InspectorNames.Short(inTarget) : "a belt"), UITheme.Info);
        else inChip.Set(UIIcon.Unit, "Manual sends only", UITheme.TextDim);

        float now = Time.time;
        while (processedTimes.Count > 0 && now - processedTimes.Peek() > 300f) processedTimes.Dequeue();
        int last5 = processedTimes.Count;
        int last1 = 0;
        foreach (float t in processedTimes) if (now - t <= 60f) last1++;
        Set(throughput, last1 + " " + InspectorNames.Unit(last1 != 1) + " processed in the last minute, " + last5 + " in 5 min (whole farm, "
            + Plural(Butcher.ActiveButchers.Count, "station", "stations") + ").");

        Set(store, butcher.StoredMeat + " / " + butcher.StorageCapacity + " Fresh Cuts");
        storeBar.SetValue(butcher.StorageCapacity > 0 ? butcher.StoredMeat / (float)butcher.StorageCapacity : 0f);
        storeBar.SetStatus(butcher.IsStorageFull ? UIStatus.Blocked : UIStatus.Ready);
        SetActive(fullChip, butcher.IsStorageFull);

        outTarget = butcher.HasOutputBelt ? BeltRun.DestinationOf(Building, scratch) : null;
        if (butcher.HasOutputBelt) outChip.Set(UIIcon.Belt, "Crates -> " + (outTarget != null ? InspectorNames.Short(outTarget) : "belt end"), UITheme.Info);
        else outChip.Set(UIIcon.Sack, "Stock (no belt) - collect by hand", UITheme.TextDim);

        int n = butcher.StoredMeat;
        collect.SetText(n > 0 ? "Collect " + n + " Fresh Cuts" : "Collect");
        collect.SetInteractable(n > 0, butcher.HasOutputBelt ? "Nothing waiting: the belt carries the crates away." : "Nothing waiting in the cold store.");
        collect.Tip.Title = "Collect into farm stock";
        collect.Tip.Body = "Moves the cold store into stock, where orders and plants can use it.";
        collect.Tip.enabled = true;
    }

    private void Collect()
    {
        if (butcher == null) return;
        int n = butcher.Collect();
        if (n <= 0) { Fail(collect, "Nothing waiting in the cold store."); return; }
        Ok("+" + n + " Fresh Cuts collected from " + InspectorNames.Of(Ref) + ".");
        Shell.MarkDirty();
    }
}
