using System.Collections.Generic;
using System.Globalization;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// Pen view (ui-spec 7.8 "Pen view", 11.3; audit A4-1, A6-2, A10-2, B2-1, B5-1, B8-1, D2-1, D11-1).
/// Occupancy + density word; feed selector with stock, burn time and exact effects in tooltips, inline
/// "+1 / +5 sacks" and "Use for all pens"; Auto-ship toggle with its route; the roster (stable order by Id) with a
/// condition icon per unit, weight, trend, plain condition words and a Process button (disabled with the reason under
/// 60 kg); footer: buy x1 (B) / x5 (Shift+B), process all ready (G). The budget is never shown here (status bar has it).
/// </summary>
public class PenInspector : InspectorView
{
    public override BuildingKind Kind => BuildingKind.Pen;

    private Pen pen;
    private PenVisuals visuals;
    private PenPanelUI logic;

    // occupancy
    private TextMeshProUGUI occupancy, summaryLine, upkeepLine;
    private UIChip densityChip;
    // feed
    private UISegmented feedSelector;
    private TextMeshProUGUI feedLine;
    private UIButton buyFeed1, buyFeed5, feedAll;
    // automation
    private UIToggle autoShip;
    private UIStepper shipWeight;
    private TextMeshProUGUI autoLine;
    private UIChip routeChip;
    private Building routeTarget;
    // roster
    private TextMeshProUGUI rosterHeading, emptyHint;
    private RectTransform weightRow; // "Harvest from N kg" (F07): sits under the at-a-glance line, always visible
    private TextMeshProUGUI weightLabel;
    private RectTransform rosterList;
    private readonly List<Row> rows = new List<Row>();
    private readonly List<LongPigData> sorted = new List<LongPigData>();
    // footer
    private UIButton buyOne, buyFive, processAll;

    private readonly StringBuilder sb = new StringBuilder(128);
    private readonly List<ConveyorBelt> scratch = new List<ConveyorBelt>();

    private class Row
    {
        public RectTransform Root;
        public Image Background, Icon;
        public TextMeshProUGUI Name, Detail;
        public UIButton Button;
        public LongPigData Pig;
    }

    private PenPanelUI Logic
    {
        get
        {
            if (logic == null) logic = PenPanelUI.Instance;
            if (logic == null) logic = Object.FindAnyObjectByType<PenPanelUI>();
            return logic;
        }
    }

    // ------------------------------------------------------------------ build

    protected override void Build()
    {
        // 1. Occupancy
        var occ = Section("Occupancy", out _);
        var occRow = HRow(occ, 30f);
        occupancy = Text(occRow, "", UITheme.SizeH2, UITheme.Text, true, false, -1f, 1f);
        UITheme.Tooltip(occupancy.gameObject, "Occupancy", OccupancyTooltip);
        densityChip = UITheme.Chip(occRow, UIIcon.OverCapacity, "", UITheme.TextDim);
        // Roster at a glance (the Residents list sits below the fold): ready / unwell / dead, always visible.
        summaryLine = Text(occ, "", UITheme.SizeSmall, UITheme.Text);
        UITheme.Tooltip(summaryLine.gameObject, "At a glance", "Ready = at market weight. Unwell = sick, injured or starving. " +
            "Not moving = salvage them. The full list is under Residents (scroll).");
        // Upkeep before the purchase (balance round 2): what this pen eats per minute and how long the budget lasts.
        // Market weight stepper (flow review F07): the same value drives "Harvest all" (G) and hands-free shipping,
        // so it lives up here with the ready count instead of hiding in the Automation section.
        weightRow = HRow(occ, UITheme.SecondaryHeight);
        weightLabel = Text(weightRow, "Harvest from", UITheme.SizeSmall, UITheme.TextDim, false, false, -1f, 1f);
        shipWeight = UITheme.Stepper(weightRow, 90f, Pen.AutoShipWeightMin, Pen.AutoShipWeightMax, 5f,
            v => { if (pen != null) pen.AutoShipWeightKg = v; }, v => Mathf.RoundToInt(v) + " kg");
        UITheme.Tooltip(weightLabel.gameObject, "Market weight", WeightTooltip);
        UITheme.Tooltip(shipWeight.gameObject, "Market weight", WeightTooltip);
        upkeepLine = Text(occ, "", UITheme.SizeSmall, UITheme.TextDim);
        UITheme.Tooltip(upkeepLine.gameObject, "Feed upkeep", () => UpkeepTooltip());

        // 2. Feed
        var feed = Section("Feed", out _);
        feedSelector = UITheme.Segmented(feed, new[] { InspectorNames.FeedShort(FeedType.Cheap), InspectorNames.FeedShort(FeedType.Standard), InspectorNames.FeedShort(FeedType.GrowMax) },
            new[] { UIIcon.Sack, UIIcon.Sack, UIIcon.Sack }, 1, OnFeedChosen, 436f);
        feedLine = Text(feed, "", UITheme.SizeSmall, UITheme.TextDim, false, true);
        var buyRow = HRow(feed, UITheme.SecondaryHeight);
        buyFeed1 = UITheme.Button(buyRow, "+1 sack", () => BuyFeed(1, buyFeed1), UIIcon.Plus);
        buyFeed5 = UITheme.Button(buyRow, "+5 sacks", () => BuyFeed(5, buyFeed5), UIIcon.Plus);
        feedAll = UITheme.Button(buyRow, "Use for all pens", UseFeedForAll, UIIcon.None, null, UIButtonStyle.Ghost, null,
            "Sets this feed in every pen on the farm (batch action).");
        Flex(feedAll);

        // 3. Automation
        var auto = Section("Automation", out _);
        autoShip = UITheme.Toggle(auto, "Hands-free harvesting", false, OnAutoShipChanged, GameKeys.Name(GameKeys.Action.AutoToggle),
            "Ready units walk onto this pen's output belt by themselves, heaviest first.", 436f);
        var autoRow = HRow(auto, UITheme.ChipHeight);
        autoLine = Text(autoRow, "", UITheme.SizeSmall, UITheme.TextDim, false, false, -1f, 1f);
        routeChip = RouteChip(autoRow, () => routeTarget);
        UITheme.Tooltip(routeChip.gameObject, "Route", RouteTooltip);

        // 4. Roster
        var roster = Section("Residents", out rosterHeading);
        rosterList = UITheme.Rect(roster, "Roster");
        UITheme.VStack(rosterList, UITheme.GapSmall);
        emptyHint = Text(roster, "", UITheme.SizeSmall, UITheme.TextDim, false, true);

        // Footer (fixed positions: buy left, bulk, primary right)
        buyOne = UITheme.Button(Footer, "Welcome", () => Buy(1, buyOne), UIIcon.None, GameKeys.Name(GameKeys.Action.Buy));
        Flex(buyOne);
        buyFive = UITheme.Button(Footer, "x5", () => Buy(BulkCount, buyFive), UIIcon.None, "Shift+" + GameKeys.Name(GameKeys.Action.Buy), UIButtonStyle.Secondary, new Vector2(96f, UITheme.SecondaryHeight));
        processAll = UITheme.Button(Footer, "Harvest all", ProcessAll, UIIcon.None, GameKeys.Name(GameKeys.Action.ProcessAll), UIButtonStyle.Primary);
        Flex(processAll);
    }

    private static string WeightTooltip() =>
        "Units at or above this weight count as ready for " + (InspectorNames.Act <= 1 ? "Harvest all" : "Process all")
        + " (" + GameKeys.Name(GameKeys.Action.ProcessAll) + ") and hands-free shipping. "
        + "Lighter units ship sooner but yield fewer cuts.";

    private int BulkCount => Logic != null ? Logic.BulkBuyCount : 5;

    // ------------------------------------------------------------------ bind / refresh

    public override void Bind(BuildingRef r)
    {
        base.Bind(r);
        pen = r.Pen;
        visuals = r.Building.GetComponentInChildren<PenVisuals>();
        foreach (var row in rows) row.Pig = null;
    }

    public override void Unbind()
    {
        pen = null;
        visuals = null;
        base.Unbind();
    }

    public override void Refresh()
    {
        if (pen == null) return;
        int act = InspectorNames.Act;
        int alive = pen.AliveCount, cap = pen.Capacity, total = pen.Pigs.Count;
        float market = pen.AutoShipWeightKg;

        // occupancy
        Set(occupancy, alive + " / " + cap + " " + InspectorNames.Unit(true));
        float ratio = alive / (float)Mathf.Max(1, cap);
        string dw = PenPanelUI.DensityWord(alive, cap);
        if (ratio > 1f) densityChip.Set(UIIcon.OverCapacity, dw, UITheme.Warn);
        else if (alive == 0) densityChip.Set(UIIcon.Idle, dw, UITheme.TextDim);
        else densityChip.Set(UIIcon.Check, dw, UITheme.Ok);

        // at a glance + upkeep
        RefreshSummary();
        RefreshUpkeep(out float perUnitCost, out float farmCost);

        // feed
        FeedType f = pen.Feed;
        if (feedSelector.Selected != (int)f) feedSelector.SetSelected((int)f, false);
        FeedStore store = FeedStore.Primary;
        for (int i = 0; i < 3; i++)
        {
            FeedType ft = (FeedType)i;
            int stock = FeedStats.Stock(ft);
            feedSelector.SetSegmentText(i, InspectorNames.FeedShort(ft) + " " + stock);
            int price = store != null ? store.GetSackPrice(store.IndexOf(ft)) : 0;
            feedSelector.SetSegmentTooltip(i, FeedStats.Effect(ft) + "\n" + FeedStats.SideEffect(ft) + "\nIn stock: " + stock + " rations, "
                + FeedStats.TimeLeftText(FeedStats.SecondsLeft(ft)) + (store != null ? "\nSack: " + UITheme.Money(price) : "\nNo Feed Store built."));
        }
        int curStock = FeedStats.Stock(f);
        int perFeeding = Ref.Sim != null ? Ref.Sim.RationsNeededPerFeeding : alive;
        sb.Clear();
        sb.Append(InspectorNames.Feed(f)).Append(": ").Append(curStock).Append(" in stock, ");
        if (curStock <= 0) sb.Append("OUT - ").Append(InspectorNames.Unit(true)).Append(" go hungry");
        else if (perFeeding > 0) sb.Append(curStock / perFeeding).Append(" feedings for this pen (").Append(FeedStats.TimeLeftText(FeedStats.SecondsLeft(f))).Append(" farm-wide)");
        else sb.Append(FeedStats.TimeLeftText(FeedStats.SecondsLeft(f)));
        Set(feedLine, sb.ToString());
        SetColor(feedLine, curStock <= 0 || (Ref.Sim != null && Ref.Sim.FeedShortage) ? UITheme.Bad : Ref.Sim != null && Ref.Sim.StockLowForNextFeeding ? UITheme.Warn : UITheme.TextDim);
        RefreshFeedButtons(store, f);

        // automation
        string autoWord = act == 1 ? "Hands-free harvesting" : act == 2 ? "Auto-dispatch" : "OUTFLOW";
        Set(autoShip.Label, autoWord);
        if (autoShip.IsOn != pen.AutoShip) autoShip.SetIsOn(pen.AutoShip, false);
        if (shipWeight != null && !Mathf.Approximately(shipWeight.Value, market)) shipWeight.SetValue(market, false);
        bool hasBelt = pen.HasOutputBelt;
        autoShip.SetInteractable(hasBelt || pen.AutoShip, Pen.NoBeltReason + " (Conveyor: 5)");
        routeTarget = hasBelt ? BeltRun.DestinationOf(pen.OwnerBuilding, scratch) : null;
        if (!hasBelt) routeChip.Set(UIIcon.Blocked, "No output belt", UITheme.Warn);
        else if (routeTarget == null) routeChip.Set(UIIcon.Blocked, "Belt leads nowhere", UITheme.Warn);
        else routeChip.Set(UIIcon.Belt, "Belt -> " + InspectorNames.Short(routeTarget), UITheme.Info);
        Set(weightLabel, (act == 1 ? "Harvest" : "Process") + " from");
        Set(autoLine, pen.AutoShip ? (hasBelt ? "Sends units at " + Mathf.RoundToInt(market) + " kg+" : "On, but idle: no belt") : "Off - send units by hand");

        // roster
        RefreshRoster(market);
        int ready = pen.ReadyCount;
        Set(rosterHeading, (act == 1 ? "Residents" : "Units") + " (" + total + ")");

        // footer
        int price1 = Logic != null ? Logic.UnitPrice : 0;
        bool act1Cap = GameState.Act <= 1 && alive >= cap;
        bool full = pen.IsFull || act1Cap;
        bool canPay = Money >= price1;
        buyOne.SetText((act == 1 ? "Welcome " : "Acquire ") + UITheme.Money(price1));
        buyOne.SetInteractable(!full && canPay && Logic != null,
            act1Cap ? PenPanelUI.Act1FullReason
            : full ? "Physical limit reached (" + pen.HardLimit + "). Build another pen."
            : !canPay ? "Need " + UITheme.Money(price1 - Money) + " more. Deliver an order first." : "No pen logic.");
        buyOne.Tip.Title = (act == 1 ? "Welcome a resident" : "Acquire a unit") + " - " + UITheme.Money(price1);
        buyOne.Tip.Body = "Arrives at 40-50 kg. Market weight " + Mathf.RoundToInt(market) + " kg. Capacity " + cap
            + (GameState.Act <= 1 ? " (no overstocking in Q1)" : ", hard limit " + pen.HardLimit) + ".\n"
            + "Feed: +" + UITheme.Money(perUnitCost) + "/min per " + InspectorNames.Unit(false)
            + RunwayText(Money - price1, farmCost + perUnitCost) + ".";
        buyOne.Tip.enabled = true;
        int bulk = BulkCount;
        buyFive.SetText("x" + bulk);
        buyFive.SetInteractable(!full && canPay && Logic != null, buyOne.DisabledReason);
        buyFive.Tip.Title = "Buy " + bulk + " - " + UITheme.Money(price1 * bulk);
        buyFive.Tip.Body = "Buys as many of " + bulk + " as budget and space allow.\nFeed: +" + UITheme.Money(perUnitCost * bulk) + "/min"
            + RunwayText(Money - price1 * bulk, farmCost + perUnitCost * bulk) + ".";
        buyFive.Tip.enabled = true;

        processAll.SetText((act == 1 ? "Harvest all" : "Process all") + " (" + ready + ")");
        processAll.SetInteractable(ready > 0, "Nobody has reached " + Mathf.RoundToInt(market) + " kg yet.");
        processAll.Tip.Title = InspectorNames.ProcessVerb + " every unit at " + Mathf.RoundToInt(market) + " kg+";
        processAll.Tip.Body = Butcher.HasAnyStation ? "They walk to the Butcher queue." : "No Butcher yet: they wait in holding until one is built.";
        processAll.Tip.enabled = true;
    }

    private void RefreshSummary()
    {
        int ready = 0, unwell = 0, dead = 0;
        float market = pen.AutoShipWeightKg;
        foreach (var p in pen.Pigs)
        {
            if (p == null) continue;
            if (!p.Alive) { dead++; continue; }
            if (p.Weight >= market) ready++;
            var c = Ref.Sim != null ? Ref.Sim.GetCondition(p) : PenSimulation.Condition.None;
            if ((c & (PenSimulation.Condition.Sick | PenSimulation.Condition.Injured | PenSimulation.Condition.Starving)) != 0) unwell++;
        }
        string ok = ColorUtility.ToHtmlStringRGB(UITheme.Ok), bad = ColorUtility.ToHtmlStringRGB(UITheme.Bad);
        sb.Clear();
        sb.Append(ready > 0 ? "<color=#" + ok + ">" : "").Append("Ready ").Append(ready).Append(ready > 0 ? "</color>" : "");
        sb.Append("  ·  ").Append(unwell > 0 ? "<color=#" + bad + ">" : "").Append("Unwell ").Append(unwell).Append(unwell > 0 ? "</color>" : "");
        sb.Append("  ·  ").Append(dead > 0 ? "<color=#" + bad + ">" : "").Append(InspectorNames.Act == 1 ? "Not moving " : "Shrinkage ").Append(dead).Append(dead > 0 ? "</color>" : "");
        Set(summaryLine, sb.ToString());
    }

    /// <summary>Money per ration of a feed (sack price / sack size), 0 without a Feed Store.</summary>
    private static float RationCost(FeedType f)
    {
        FeedStore store = FeedStore.Primary;
        if (store == null) return 0f;
        int idx = store.IndexOf(f);
        var offer = store.GetOffer(idx);
        return offer != null ? store.GetSackPrice(idx) / (float)Mathf.Max(1, offer.sackSize) : 0f;
    }

    /// <summary>Feed money per minute: one more unit in this pen, and the whole farm right now.</summary>
    private static void FarmFeedCost(Pen forPen, out float perUnit, out float farm, out float thisPen)
    {
        farm = 0f; thisPen = 0f; perUnit = 0f;
        foreach (Pen p in Pen.All)
        {
            if (p == null || p.IsPreview) continue;
            float c = AlertFeedUI.PenBurnPerMinute(p) * RationCost(p.Feed);
            farm += c;
            if (p == forPen) thisPen = c;
        }
        if (forPen == null) return;
        float rationsPerUnit = forPen.AliveCount > 0 ? AlertFeedUI.PenBurnPerMinute(forPen) / forPen.AliveCount : 60f / Mathf.Max(1f, FeedStats.FeedingInterval);
        perUnit = rationsPerUnit * RationCost(forPen.Feed);
    }

    private void RefreshUpkeep(out float perUnit, out float farm)
    {
        FarmFeedCost(pen, out perUnit, out farm, out float thisPen);
        Set(upkeepLine, "Feed " + UITheme.Money(thisPen) + "/min here  ·  farm " + UITheme.Money(farm) + "/min" + RunwayText(Money, farm));
        float runway = farm > 0.01f ? Money / farm : float.PositiveInfinity;
        SetColor(upkeepLine, runway < 1.5f ? UITheme.Bad : runway < 3f ? UITheme.Warn : UITheme.TextDim);
    }

    /// <summary>", cash lasts 1:10" (feed only, no income).</summary>
    private static string RunwayText(float cash, float perMinute)
    {
        if (perMinute <= 0.01f) return "";
        if (cash <= 0f) return ", no cash left for feed";
        return ", cash lasts " + UITheme.Duration(cash / perMinute * 60f);
    }

    private string UpkeepTooltip()
    {
        if (pen == null) return "";
        FarmFeedCost(pen, out float perUnit, out float farm, out float thisPen);
        return "This pen eats " + UITheme.Money(thisPen) + " of " + InspectorNames.Feed(pen.Feed) + " per minute; the farm " + UITheme.Money(farm) + ".\n"
             + "Every extra " + InspectorNames.Unit(false) + " here adds " + UITheme.Money(perUnit) + "/min.\n"
             + "'Cash lasts' = budget / feed per minute, before any order pays out.";
    }

    private void RefreshFeedButtons(FeedStore store, FeedType f)
    {
        if (store == null)
        {
            const string why = "No Feed Store on the farm. Build one (4).";
            buyFeed1.SetText("+1 sack"); buyFeed5.SetText("+5 sacks");
            buyFeed1.SetInteractable(false, why);
            buyFeed5.SetInteractable(false, why);
            return;
        }
        int idx = store.IndexOf(f);
        int price = store.GetSackPrice(idx);
        var offer = store.GetOffer(idx);
        int units = offer != null ? offer.sackSize : 10;
        buyFeed1.SetText("+1 " + UITheme.Money(price));
        buyFeed5.SetText("+5 " + UITheme.Money(price * 5));
        string poor = "Need " + UITheme.Money(price - Money) + " more.";
        buyFeed1.SetInteractable(Money >= price, poor);
        buyFeed5.SetInteractable(Money >= price, poor);
        buyFeed1.Tip.Title = "+1 sack of " + InspectorNames.Feed(f);
        buyFeed1.Tip.Body = "+" + units + " rations for " + UITheme.Money(price) + (store.PriceMultiplier > 1.001f ? " (incl. +" + Mathf.RoundToInt((store.PriceMultiplier - 1f) * 100f) + "% supplier adjustment)" : "");
        buyFeed1.Tip.enabled = true;
        buyFeed5.Tip.Title = "+5 sacks of " + InspectorNames.Feed(f);
        buyFeed5.Tip.Body = "+" + units * 5 + " rations for " + UITheme.Money(price * 5) + ". Buys as many as the budget covers.";
        buyFeed5.Tip.enabled = true;
    }

    private void RefreshRoster(float market)
    {
        sorted.Clear();
        foreach (var p in pen.Pigs) if (p != null) sorted.Add(p);
        sorted.Sort((a, b) => a.Id.CompareTo(b.Id)); // stable order: rows never jump under the cursor

        while (rows.Count < sorted.Count) rows.Add(CreateRow());
        for (int i = 0; i < rows.Count; i++)
        {
            Row row = rows[i];
            bool on = i < sorted.Count;
            if (row.Root.gameObject.activeSelf != on) row.Root.gameObject.SetActive(on);
            if (!on) { row.Pig = null; continue; }
            row.Pig = sorted[i];
            FillRow(row, market);
        }

        bool empty = sorted.Count == 0;
        SetActive(emptyHint, empty);
        if (empty)
            Set(emptyHint, InspectorNames.Act == 1
                ? "No residents yet. Welcome some (" + GameKeys.Name(GameKeys.Action.Buy) + ") - orders won't fill themselves."
                : "Pen empty. Idle capacity is lost revenue.");
    }

    private Row CreateRow()
    {
        var row = new Row();
        row.Background = UITheme.Box(rosterList, "Unit row", UITheme.BgRow, UITheme.RadiusSmall, true);
        row.Root = row.Background.rectTransform;
        UITheme.HStack(row.Root, UITheme.Gap, new RectOffset(8, 6, 4, 4));
        UITheme.Layout(row.Background, -1f, UITheme.RowHeight, 1f, -1f, UITheme.RowHeight);

        row.Icon = UITheme.Icon(row.Root, UIIcon.Unit, UITheme.IconInline);
        var texts = UITheme.Rect(row.Root, "Texts");
        UITheme.VStack(texts, 0f, null, TextAnchor.MiddleLeft);
        UITheme.Layout(texts, -1f, -1f, 1f);
        row.Name = UITheme.Label(texts, "", UITheme.SizeBody, UITheme.Text, true, TextAlignmentOptions.MidlineLeft, "Name");
        UITheme.Layout(row.Name, -1f, 22f, 1f);
        row.Detail = UITheme.Label(texts, "", UITheme.SizeSmall, UITheme.TextDim, false, TextAlignmentOptions.MidlineLeft, "Detail");
        UITheme.Layout(row.Detail, -1f, 20f, 1f);

        Row captured = row;
        row.Button = UITheme.Button(row.Root, "Harvest", () => SendOne(captured), UIIcon.None, null, UIButtonStyle.Secondary,
            new Vector2(96f, UITheme.SecondaryHeight));
        UITheme.Tooltip(row.Background.gameObject, "", () => RowTooltip(captured));
        // hover a row = ring that unit in the world (the decision is made looking at the bodies)
        var relay = row.Background.gameObject.AddComponent<UIPointerRelay>();
        relay.Enter = () => HoverPig(captured.Pig);
        relay.Exit = () => Shell.SetHoverMarker(null);
        return row;
    }

    private void FillRow(Row row, float market)
    {
        LongPigData pig = row.Pig;
        bool alive = pig.Alive;
        bool ready = alive && pig.Weight >= market;
        bool tooLight = alive && pig.Weight < PenPanelUI.MinSendWeight;

        // condition icon (shape + colour, worst first)
        UIIcon icon = UIIcon.Unit;
        Color ic = UITheme.TextDim;
        var cond = Ref.Sim != null && alive ? Ref.Sim.GetCondition(pig) : PenSimulation.Condition.None;
        if (!alive) { icon = UIIcon.Missed; ic = UITheme.Bad; }
        else if ((cond & PenSimulation.Condition.Starving) != 0) { icon = UIIcon.Starving; ic = UITheme.Bad; }
        else if ((cond & (PenSimulation.Condition.Sick | PenSimulation.Condition.Injured)) != 0) { icon = UIIcon.Warning; ic = UITheme.Bad; }
        else if ((cond & PenSimulation.Condition.Agitated) != 0) { icon = UIIcon.Warning; ic = UITheme.Warn; }
        else if (ready) { icon = UIIcon.Check; ic = UITheme.Ok; }
        else if ((cond & (PenSimulation.Condition.Obese | PenSimulation.Condition.Underweight)) != 0) { icon = UIIcon.OverCapacity; ic = UITheme.Warn; }
        row.Icon.sprite = UITheme.IconSprite(icon);
        SetColor(row.Icon, ic);

        sb.Clear();
        sb.Append(LongPigNames.DisplayName(pig)).Append("   ").Append(Mathf.RoundToInt(pig.Weight)).Append(" kg");
        if (alive && Logic != null && Logic.TryGetTrend(pig, out float kgMin))
            sb.Append("  ").Append(kgMin >= 0f ? "+" : "").Append(kgMin.ToString("0.0", CultureInfo.InvariantCulture)).Append("/min");
        if (ready) sb.Append("  READY");
        Set(row.Name, sb.ToString());

        sb.Clear();
        int severity = 0;
        if (Logic != null) Logic.AppendConditionWords(sb, pig, pen, out severity);
        Set(row.Detail, sb.ToString());
        SetColor(row.Detail, severity >= 2 ? UITheme.Bad : severity == 1 ? UITheme.Warn : UITheme.TextDim);

        SetColor(row.Background, !alive ? UITheme.BgRaised : ready ? Color.Lerp(UITheme.BgRow, UITheme.Ok, 0.14f) : UITheme.BgRow);

        if (!alive)
        {
            row.Button.SetText("Salvage");
            row.Button.Style = UIButtonStyle.Danger;
            row.Button.SetInteractable(true);
        }
        else if (tooLight)
        {
            row.Button.SetText(Mathf.RoundToInt(PenPanelUI.MinSendWeight) + " kg+");
            row.Button.Style = UIButtonStyle.Secondary;
            row.Button.SetInteractable(false, "Under " + Mathf.RoundToInt(PenPanelUI.MinSendWeight) + " kg is condemned: 0 Fresh Cuts. Let it grow.");
        }
        else
        {
            row.Button.SetText(InspectorNames.ProcessVerb);
            row.Button.Style = UIButtonStyle.Secondary;
            row.Button.SetInteractable(true);
            row.Button.SetSelected(ready);
        }
        if (!alive || tooLight) row.Button.SetSelected(false);
    }

    private void HoverPig(LongPigData pig)
    {
        if (pig != null && visuals != null && visuals.TryGetView(pig, out LongPigView v) && v != null) Shell.SetHoverMarker(v.transform);
        else Shell.SetHoverMarker(null);
    }

    // ------------------------------------------------------------------ tooltips

    private string OccupancyTooltip()
    {
        if (pen == null) return "";
        return "Capacity " + pen.Capacity + " (" + pen.CellCount + " cells). Hard limit " + pen.HardLimit + ".\n"
             + "Above capacity: more stress, more fights, more sickness.\n"
             + (pen.PendingDisposal > 0 ? pen.PendingDisposal + " not moving - salvage them." : "");
    }

    private string RouteTooltip()
    {
        if (pen == null) return "";
        if (!pen.HasOutputBelt) return "Draw a conveyor (5) from this pen's fence, pointing away from the pen, to a Butcher.";
        if (routeTarget == null) return "The belt ends without a building. Extend it into a Butcher.";
        return "Units ride the belt to " + InspectorNames.Of(routeTarget) + ". Click to jump there.";
    }

    private string RowTooltip(Row row)
    {
        var pig = row.Pig;
        if (pig == null) return "";
        if (!pig.Alive) return "Salvage sends the body to the Butcher. Shrinkage still yields.";
        float m = pen != null ? pen.AutoShipWeightKg : 90f;
        string w = Mathf.RoundToInt(pig.Weight) + " kg of " + Mathf.RoundToInt(m) + " kg market weight.";
        if (pig.Weight < PenPanelUI.MinSendWeight) return w + "\nUnder " + Mathf.RoundToInt(PenPanelUI.MinSendWeight) + " kg the Butcher condemns it (0 Fresh Cuts).";
        Butcher b = Butcher.ActiveButchers.Count > 0 ? Butcher.ActiveButchers[0] : null;
        int est = b != null ? b.EstimateMeat(pig) : Mathf.Max(1, Mathf.FloorToInt((pig.Weight - 50f) * 0.12f)); // mirrors Butcher yield (ECO)
        return w + "\nExpected yield about " + est + " Fresh Cuts (less when unwell).";
    }

    // ------------------------------------------------------------------ actions

    private void OnFeedChosen(int index)
    {
        if (pen == null) return;
        FeedType f = (FeedType)Mathf.Clamp(index, 0, 2);
        if (pen.Feed == f) return;
        pen.Feed = f;
        if (FeedStats.Stock(f) <= 0) InspectorUI.Log(InspectorNames.Of(Ref) + ": " + InspectorNames.Feed(f) + " is out of stock - buy sacks before the next feeding.", true);
        Shell.MarkDirty();
    }

    private void UseFeedForAll()
    {
        if (pen == null) return;
        int n = 0;
        foreach (var p in Pen.All) if (p != null && !p.IsPreview && p.Feed != pen.Feed) { p.Feed = pen.Feed; n++; }
        if (n == 0) { Fail(feedAll, "Every pen already eats " + InspectorNames.Feed(pen.Feed) + "."); return; }
        Ok(InspectorNames.Feed(pen.Feed) + " set for " + Plural(n, "more pen", "more pens") + ".");
        Shell.MarkDirty();
    }

    private void BuyFeed(int sacks, UIButton at)
    {
        FeedStore store = FeedStore.Primary;
        if (store == null || pen == null) { Fail(at, "No Feed Store on the farm. Build one (4)."); return; }
        var r = store.TryBuy(pen.Feed, sacks);
        switch (r.Status)
        {
            case FeedStore.PurchaseStatus.Bought:
                Ok("+" + r.Units + " " + InspectorNames.Feed(pen.Feed) + " (-" + UITheme.Money(r.Spent) + ").");
                break;
            case FeedStore.PurchaseStatus.PartiallyBought:
                Ok("+" + r.Units + " " + InspectorNames.Feed(pen.Feed) + " (-" + UITheme.Money(r.Spent) + "). Budget covered " + r.Sacks + " of " + sacks + " sacks.");
                break;
            case FeedStore.PurchaseStatus.TooPoor:
                Fail(at, "Need " + UITheme.Money(Mathf.Max(1, r.Shortfall)) + " more for a sack.");
                break;
            default:
                Fail(at, "The supplier is not answering.");
                break;
        }
        Shell.MarkDirty();
    }

    private void OnAutoShipChanged(bool on)
    {
        if (pen == null) return;
        pen.AutoShip = on;
        if (pen.AutoShip != on)
        {
            autoShip.SetIsOn(pen.AutoShip, false);
            Fail(null, Pen.NoBeltReason);
        }
        Shell.MarkDirty();
    }

    private void Buy(int count, UIButton at)
    {
        if (pen == null || Logic == null) return;
        int got = Logic.TryBuyUnits(pen, count, out string fail);
        if (got > 0)
        {
            int price = Logic.UnitPrice;
            Ok((InspectorNames.Act == 1 ? "Welcome to the family: " : "Acquired: ") + Plural(got, InspectorNames.Unit(false), InspectorNames.Unit(true))
               + " (-" + UITheme.Money(price * got) + ")" + (pen.IsOvercrowded ? " - " + PenPanelUI.DensityWord(pen.AliveCount, pen.Capacity) : "."));
            if (fail != null) Fail(at, "Stopped after " + got + ": " + fail);
            Shell.MarkDirty();
        }
        else if (fail != null) Fail(at, fail);
    }

    private void SendOne(Row row)
    {
        if (pen == null || row.Pig == null || Logic == null) return;
        LongPigData pig = row.Pig;
        if (!Logic.TrySendUnit(pen, pig))
        {
            Fail(row.Button, pig.Alive && pig.Weight < PenPanelUI.MinSendWeight
                ? "Below processing weight (" + Mathf.RoundToInt(pig.Weight) + "/" + Mathf.RoundToInt(PenPanelUI.MinSendWeight) + " kg)."
                : "Already gone.");
            return;
        }
        Ok(PenPanelUI.SentLine(pig));
        Shell.MarkDirty();
    }

    private void ProcessAll()
    {
        if (pen == null || Logic == null) return;
        int n = Logic.SendAllReady(pen);
        if (n <= 0) { Fail(processAll, "Nobody has reached " + Mathf.RoundToInt(pen.AutoShipWeightKg) + " kg yet."); return; }
        Ok(InspectorNames.Act == 1
            ? Plural(n, "resident", "residents") + " waddled off to the Harvest Barn."
            : Plural(n, "unit", "units") + " dispatched. Line is moving.");
        Shell.MarkDirty();
    }

    public override bool HandleKey(Keyboard kb, bool shift)
    {
        if (kb[GameKeys.Buy].wasPressedThisFrame) { (shift ? buyFive : buyOne).Press(); return true; }
        if (kb[GameKeys.ProcessAll].wasPressedThisFrame) { processAll.Press(); return true; }
        if (kb[GameKeys.AutoToggle].wasPressedThisFrame) { autoShip.Press(); return true; }
        return false;
    }
}
