using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// UI 1.0 Pen panel ("UI - Interaction Pen.png", plan 1.6): inhabitants count / capacity with over-capacity alert, Buy,
/// the five long pig classes (Starved, Lightweight, Midweight, Fat, Ill / injured), Harvest, and the bottom row
/// [Feed] [GrowMax] (manual feeding, one ration / one dose per long pig: PenSimulation.FeedAll / DoseGrowMax).
/// Keys: B buy 1, Shift+B buy 5, G harvest ready, F feed, M GrowMax dose (rebindable, see GameKeys).
/// Baked child "Pen" of the BuildingPanel prefab; coordinates are absolute design px (see LPBuildingPanel).
/// </summary>
public class LPPenPanel : LPBuildingPanel
{
    private const string GrowMaxDescription =
        "Using GrowMax will increase growth rate at the expense of the long pig's welfare.";

    [SerializeField] private TextMeshProUGUI countText;
    [SerializeField] private Image alertIcon;
    [SerializeField] private LPButton buyButton, harvestButton, feedButton, growMaxButton;
    [SerializeField] private TextMeshProUGUI feedText, doseText;
    [SerializeField] private TextMeshProUGUI[] classCounts;   // index = PenSimulation.PigClass
    [SerializeField] private Image[] classSprites;

    // baked colours (the normal look; warnings switch to LPStyle.Bad, empty classes fade)
    private Color countRest, feedRest, doseRest;
    private Color[] classSpriteRest;
    private float[] classCountRestAlpha;

    private readonly int[] classes = new int[LPNames.PigClassCount];
    private readonly int[] shownClasses = new int[LPNames.PigClassCount];
    private int shownAlive = -1, shownCap = -1, shownPrice = -1, shownReady = -1, shownDoses = -1, shownStock = -1;
    private int shownHungry = -1, shownStarving = -1, shownFeedStock = -1;
    private bool shownOver, shownHarvestable;

    public override BuildingKind Kind => BuildingKind.Pen;

    private Pen Pen => Ref != null ? Ref.Pen : null;
    private PenSimulation Sim => Ref != null ? Ref.Sim : null;
    private static PenPanelUI Logic => PenPanelUI.Instance;

    protected override void Wire()
    {
        countRest = countText.color;
        feedRest = feedText.color;
        doseRest = doseText.color;
        classSpriteRest = new Color[classSprites.Length];
        classCountRestAlpha = new float[classCounts.Length];
        for (int i = 0; i < classSprites.Length; i++) classSpriteRest[i] = classSprites[i].color;
        for (int i = 0; i < classCounts.Length; i++) classCountRestAlpha[i] = classCounts[i].alpha;

        buyButton.OnClick = OnBuyClicked;
        harvestButton.OnClick = OnHarvestClicked;
        harvestButton.OnDisabledClick = OnHarvestRefused;
        feedButton.OnClick = OnFeedClicked;
        growMaxButton.OnClick = OnGrowMaxClicked;

        // the button tooltips name their (rebindable) key, so they are live texts
        // Numbers come from GameConfig, so the tooltips follow the balance.
        LPTooltip.Attach(buyButton.gameObject, () =>
            "Buy a long pig (" + GameKeys.Name(GameKeys.Buy) + "). Shift + click buys " + BulkCount +
            " (Shift+" + GameKeys.Name(GameKeys.Buy) + ").");
        LPTooltip.Attach(harvestButton.gameObject, () =>
            "Send every long pig of " + MarketKg + " kg or more to the Harvestry (" + GameKeys.Name(GameKeys.Harvest) + ").");
        LPTooltip.Attach(feedButton.gameObject, () =>
            "Feed every hungry long pig in this pen one ration of Feed (" + GameKeys.Name(GameKeys.Feed) + "). " +
            "A meal lasts " + Duration(GameConfig.Instance.PenSimulation.fedDuration) + "; unfed long pigs starve, lose weight and get sick.");
        LPTooltip.Attach(growMaxButton.gameObject, () =>
            "Give every long pig in this pen one GrowMax dose (" + GameKeys.Name(GameKeys.GrowMax) + "). One dose each, lasts " +
            Duration(GameConfig.Instance.PenSimulation.growMaxDoseSeconds) + ". " + GrowMaxDescription);
        for (int i = 0; i < classSprites.Length; i++)
        {
            int k = i;
            LPTooltip.Attach(classSprites[i].gameObject, () => ClassTooltip(k));
        }

        LPUI.RegisterTarget(LPTargets.PenBuy, buyButton.Rect);
        LPUI.RegisterTarget(LPTargets.PenHarvest, harvestButton.Rect);
        LPUI.RegisterTarget(LPTargets.PenFeed, feedButton.Rect);
        LPUI.RegisterTarget(LPTargets.PenGrowMax, growMaxButton.Rect);
    }

    // ------------------------------------------------------------------------------------------------ life cycle

    public override void Bind(Building building)
    {
        shownAlive = shownCap = shownPrice = shownReady = shownDoses = shownStock = -1;
        shownHungry = shownStarving = shownFeedStock = -1;
        for (int i = 0; i < shownClasses.Length; i++) shownClasses[i] = -1;
        Refresh(true);
    }

    public override void Tick() => Refresh(false);

    public override void HandleKeys(Keyboard kb)
    {
        if (kb == null) return;
        if (kb[GameKeys.Buy].wasPressedThisFrame) { buyButton.Pulse(); Buy(kb.shiftKey.isPressed); }
        if (kb[GameKeys.Harvest].wasPressedThisFrame)
        {
            if (harvestButton.Interactable) { harvestButton.Pulse(); OnHarvestClicked(); }
            else OnHarvestRefused();
        }
        if (kb[GameKeys.GrowMax].wasPressedThisFrame) { growMaxButton.Pulse(); OnGrowMaxClicked(); }
        if (kb[GameKeys.Feed].wasPressedThisFrame) { feedButton.Pulse(); OnFeedClicked(); }
    }

    // ------------------------------------------------------------------------------------------------ refresh

    private void Refresh(bool force)
    {
        Pen pen = Pen;
        if (pen == null) return;

        int alive = pen.AliveCount, cap = pen.Capacity;
        bool over = alive > cap;
        if (force || alive != shownAlive || cap != shownCap || over != shownOver)
        {
            shownAlive = alive; shownCap = cap; shownOver = over;
            countText.text = alive + "/" + cap;
            countText.color = over ? LPStyle.Bad : countRest;
            alertIcon.gameObject.SetActive(over);
        }

        int price = Logic != null ? Logic.UnitPrice
            : GameConfig.Instance.PigEconomy.PigPrice(GameConfig.Instance.RunSchedule.ClampAct(GameState.Act));
        if (force || price != shownPrice)
        {
            shownPrice = price;
            buyButton.Label.text = "Buy " + LPNames.Money(price);
        }

        // Classes
        PenSimulation sim = Sim;
        if (sim != null) sim.CountClasses(classes);
        else
        {
            for (int i = 0; i < classes.Length; i++) classes[i] = 0;
            foreach (var p in pen.Pigs)
                if (p != null && p.Alive) classes[(int)PenSimulation.Classify(p)]++;
        }
        for (int i = 0; i < classes.Length; i++)
        {
            if (!force && classes[i] == shownClasses[i]) continue;
            shownClasses[i] = classes[i];
            classCounts[i].text = classes[i].ToString();
            // Empty classes stay visible but faded, so the five slots never jump around.
            bool any = classes[i] > 0;
            Color c = classSpriteRest[i];
            if (!any) c.a *= 0.45f;
            classSprites[i].color = c;
            classCounts[i].alpha = classCountRestAlpha[i] * (any ? 1f : 0.6f);
        }

        // Harvest
        int ready = Logic != null ? Logic.ReadyCount(pen) : pen.ReadyCount;
        bool harvestable = ready > 0 && Butcher.HasAnyStation && Logic != null;
        if (force || ready != shownReady || harvestable != shownHarvestable)
        {
            shownReady = ready; shownHarvestable = harvestable;
            harvestButton.Label.text = ready > 0 ? "Harvest " + ready : "Harvest";
            harvestButton.Interactable = harvestable;
        }

        // Feed: "3 starving! (have 125)" / "4 hungry (have 125)" / "All fed"
        int hungry = sim != null ? sim.HungryCount : 0;
        int starving = sim != null ? sim.StarvingCount : 0;
        int feedStock = Services.Resources != null ? Services.Resources.Get(ResourceType.FeedStandard) : 0;
        if (force || hungry != shownHungry || starving != shownStarving || feedStock != shownFeedStock)
        {
            shownHungry = hungry; shownStarving = starving; shownFeedStock = feedStock;
            string state;
            if (alive == 0) state = "No long pigs";
            else if (starving > 0) state = starving + " starving!";
            else if (hungry > 0) state = hungry + " hungry";
            else state = "All fed";
            feedText.text = state + " (have " + feedStock + ")";
            feedText.color = starving > 0 || (hungry > 0 && feedStock < hungry) ? LPStyle.Bad : feedRest;
        }

        // GrowMax doses: "11 doses (have 18)"
        int doses = sim != null ? sim.GrowMaxCandidates : 0;
        int stock = Services.Resources != null ? Services.Resources.Get(ResourceType.FeedGrowMax) : 0;
        if (force || doses != shownDoses || stock != shownStock)
        {
            shownDoses = doses; shownStock = stock;
            string need;
            if (alive == 0) need = "No long pigs";
            else if (doses == 0) need = "All dosed";
            else need = doses == 1 ? "1 dose" : doses + " doses";
            doseText.text = need + " (have " + stock + ")";
            doseText.color = doses > 0 && stock < doses ? LPStyle.Bad : doseRest;
        }
    }

    // ------------------------------------------------------------------------------------------------ actions

    private void OnBuyClicked() => Buy(LPButton.ShiftHeld);

    private void Buy(bool bulk)
    {
        Pen pen = Pen;
        if (pen == null || Logic == null) return;
        int want = bulk ? BulkCount : 1;
        int got = Logic.TryBuyUnits(pen, want, out string reason);
        if (got > 0)
        {
            LPAnim.Punch(countText.transform, 1.15f, 0.2f);
        }
        // Money shortfalls are bannered by the HUD (ResourceManager.SpendFailed); only "full" is ours.
        else if (reason != null && reason.StartsWith(PenPanelUI.Act1FullReason))
        {
            LPUI.Banner("PEN IS FULL", LPBannerKind.Bad);
            LPAnim.Shake(countText.rectTransform, 6f, 0.3f);
        }
        Refresh(true);
    }

    private void OnHarvestClicked()
    {
        Pen pen = Pen;
        if (pen == null || Logic == null) return;
        if (!Butcher.HasAnyStation) { OnHarvestRefused(); return; }
        int sent = Logic.SendAllReady(pen);
        if (sent > 0) LPAnim.Punch(classCounts[(int)PenSimulation.PigClass.Fat].transform, 1.2f, 0.2f);
        Refresh(true);
    }

    private void OnHarvestRefused()
    {
        if (!Butcher.HasAnyStation) LPUI.Banner("BUILD A HARVESTRY FIRST", LPBannerKind.Neutral);
        else LPUI.Banner("NO LONG PIG IS READY", LPBannerKind.Neutral);
    }

    private void OnFeedClicked()
    {
        PenSimulation sim = Sim;
        Pen pen = Pen;
        if (sim == null || pen == null) return;
        if (pen.AliveCount == 0) { LPUI.Banner("NO LONG PIGS", LPBannerKind.Neutral); return; }
        if (sim.HungryCount == 0) { LPUI.Banner("NOBODY IS HUNGRY YET", LPBannerKind.Neutral); return; }
        int n = sim.FeedAll(); // banners "NO FEED" itself when the stock is empty
        if (n > 0)
        {
            LPAnim.Punch(feedText.transform, 1.12f, 0.2f);
            LPGameEvents.RaisePenFed(pen, n);
        }
        Refresh(true);
    }

    private void OnGrowMaxClicked()
    {
        PenSimulation sim = Sim;
        Pen pen = Pen;
        if (sim == null || pen == null) return;
        if (pen.AliveCount == 0) { LPUI.Banner("NO LONG PIGS", LPBannerKind.Neutral); return; }
        if (sim.GrowMaxCandidates == 0) { LPUI.Banner("ALL ON GROWMAX", LPBannerKind.Neutral); return; }
        int n = sim.DoseGrowMax(); // banners "NO GROWMAX" itself when the stock is empty
        if (n > 0) LPAnim.Punch(doseText.transform, 1.12f, 0.2f);
        Refresh(true);
    }

    // ------------------------------------------------------------------------------------------------ tooltips

    private int BulkCount => Logic != null ? Logic.BulkBuyCount : Mathf.Max(1, GameConfig.Instance.PigEconomy.bulkBuyCount);

    /// <summary>This pen's market weight (its Auto-ship weight), else PigBalance.marketKg.</summary>
    private int MarketKg => Mathf.RoundToInt(PenSimulation.MarketWeightOf(Pen));

    /// <summary>"a minute", "90 seconds", "2 minutes".</summary>
    private static string Duration(float seconds)
    {
        int s = Mathf.RoundToInt(seconds);
        if (s == 60) return "a minute";
        if (s % 60 == 0) return (s / 60) + " minutes";
        return s + " seconds";
    }

    private string ClassTooltip(int k)
    {
        int n = k < classes.Length ? classes[k] : 0;
        string head = LPNames.PigClassName(k) + ": " + n + " " + LPNames.LongPigs(n) + ".";
        int minKg = Mathf.RoundToInt(GameConfig.Instance.PigBalance.minSlaughterKg);
        int marketKg = MarketKg;
        switch ((PenSimulation.PigClass)k)
        {
            case PenSimulation.PigClass.Starved: return head + " Not fed lately or skin and bones. Press Feed (buy Feed at the Feed Store).";
            case PenSimulation.PigClass.Lightweight: return head + " Under " + minKg + " kg. Too light to harvest.";
            case PenSimulation.PigClass.Midweight: return head + " " + minKg + " to " + marketKg + " kg. Still growing.";
            case PenSimulation.PigClass.Fat: return head + " " + marketKg + " kg or more. Ready: Harvest, or a conveyor takes them.";
            case PenSimulation.PigClass.IllInjured: return head + " Sick or hurt. Crowding and GrowMax make it worse.";
            default: return head;
        }
    }
}
