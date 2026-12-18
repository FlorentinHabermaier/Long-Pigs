using System.Globalization;
using UnityEngine;

/// <summary>
/// Every player-facing name of the UI 1.0 (enum names in GameTypes.cs stay; only display names change):
/// Meat = "Fresh Cut", Fillet = "Steak", FeedStandard = "Feed", Butcher = "Harvestry", Plant = "Butchery",
/// Belt = "Conveyor", Dock = "Dispatchery". Also the sprite path of each product / building / long pig class and the
/// number formats. ASCII only.
/// </summary>
public static class LPNames
{
    /// <summary>Inventory / Dispatchery order: Fresh Cut, Mince, Sausage, Steak.</summary>
    public static readonly ResourceType[] Products = { ResourceType.Meat, ResourceType.Mince, ResourceType.Sausage, ResourceType.Fillet };

    /// <summary>Butchery products in panel order: Mince, Sausage, Steak.</summary>
    public static readonly ResourceType[] ProcessedProducts = { ResourceType.Mince, ResourceType.Sausage, ResourceType.Fillet };

    /// <summary>Build menu order (= hotkeys 1..6).</summary>
    public static readonly BuildingKind[] BuildOrder =
        { BuildingKind.Pen, BuildingKind.Butcher, BuildingKind.Plant, BuildingKind.FeedStore, BuildingKind.Belt, BuildingKind.Dock };

    // ------------------------------------------------------------------------------------------------ products

    /// <summary>Display name: from the ProductDefinition / FeedDefinition in GameConfig, else the built-in name.</summary>
    public static string ProductName(ResourceType r)
    {
        string configured = ConfiguredName(r);
        return string.IsNullOrEmpty(configured) ? DefaultProductName(r) : configured;
    }

    private static string ConfiguredName(ResourceType r)
    {
        GameConfig cfg = GameConfig.Instance;
        ProductDefinition p = cfg.Butchery.Get(r);
        if (p != null) return p.displayName;
        FeedDefinition f = cfg.Feeds.GetByResource(r);
        return f != null ? f.displayName : null;
    }

    private static string DefaultProductName(ResourceType r)
    {
        switch (r)
        {
            case ResourceType.Meat: return "Fresh Cut";
            case ResourceType.Mince: return "Mince";
            case ResourceType.Sausage: return "Sausage";
            case ResourceType.Fillet: return "Steak";
            case ResourceType.FeedStandard: return "Feed";
            case ResourceType.FeedGrowMax: return "GrowMax";
            case ResourceType.FeedCheap: return "Filler";
            case ResourceType.Money: return "Money";
            default: return r.ToString();
        }
    }

    /// <summary>
    /// Id-safe key without spaces: "FreshCut", "Mince", "Sausage", "Steak", "Feed", "GrowMax", "Money". Built from the
    /// built-in names, not the configured ones, so tutorial targets and baked ids stay stable when a name is edited.
    /// </summary>
    public static string ProductKey(ResourceType r) => DefaultProductName(r).Replace(" ", "");

    /// <summary>Sprite path: from the ProductDefinition / FeedDefinition in GameConfig, else the built-in icon.</summary>
    public static string ProductIcon(ResourceType r)
    {
        GameConfig cfg = GameConfig.Instance;
        ProductDefinition p = cfg.Butchery.Get(r);
        if (p != null && !string.IsNullOrEmpty(p.iconPath)) return p.iconPath;
        FeedDefinition f = cfg.Feeds.GetByResource(r);
        if (f != null && !string.IsNullOrEmpty(f.iconPath)) return f.iconPath;
        switch (r)
        {
            case ResourceType.Meat: return LPSprites.FreshCut;
            case ResourceType.Mince: return LPSprites.Mince;
            case ResourceType.Sausage: return LPSprites.Sausage;
            case ResourceType.Fillet: return LPSprites.Steak;
            case ResourceType.FeedStandard: return LPSprites.Feed;
            case ResourceType.FeedGrowMax: return LPSprites.GrowMax;
            case ResourceType.FeedCheap: return LPSprites.Feed;
            default: return LPSprites.Coin;
        }
    }

    // ------------------------------------------------------------------------------------------------ feeds

    public static string FeedName(FeedType f)
    {
        string configured = GameConfig.Instance.Feeds.Get(f).displayName;
        return string.IsNullOrEmpty(configured) ? DefaultProductName(DefaultFeedResource(f)) : configured;
    }

    public static string FeedIcon(FeedType f)
    {
        string configured = GameConfig.Instance.Feeds.Get(f).iconPath;
        return string.IsNullOrEmpty(configured) ? (f == FeedType.GrowMax ? LPSprites.GrowMax : LPSprites.Feed) : configured;
    }

    /// <summary>Stock resource of a feed type (FeedDefinition.resource).</summary>
    public static ResourceType FeedResource(FeedType f) => GameConfig.Instance.Feeds.Get(f).resource;

    private static ResourceType DefaultFeedResource(FeedType f) =>
        f == FeedType.GrowMax ? ResourceType.FeedGrowMax : f == FeedType.Cheap ? ResourceType.FeedCheap : ResourceType.FeedStandard;

    // ------------------------------------------------------------------------------------------------ buildings

    public static string BuildingName(BuildingKind k)
    {
        switch (k)
        {
            case BuildingKind.Pen: return "Pen";
            case BuildingKind.Butcher: return "Harvestry";
            case BuildingKind.Plant: return "Butchery";
            case BuildingKind.FeedStore: return "Feed Store";
            case BuildingKind.Belt: return "Conveyor";
            case BuildingKind.Dock: return "Dispatchery";
            default: return "Building";
        }
    }

    /// <summary>Id-safe key: "Pen", "Harvestry", "Butchery", "FeedStore", "Conveyor", "Dispatchery".</summary>
    public static string BuildingKey(BuildingKind k) => BuildingName(k).Replace(" ", "");

    /// <summary>Build-menu icon. The Feed Store has no building art: the Feed sack is used.</summary>
    public static string BuildingIcon(BuildingKind k)
    {
        switch (k)
        {
            case BuildingKind.Pen: return LPSprites.BuildingPen;
            case BuildingKind.Butcher: return LPSprites.BuildingHarvestry;
            case BuildingKind.Plant: return LPSprites.BuildingButchery;
            case BuildingKind.FeedStore: return LPSprites.Feed;
            case BuildingKind.Belt: return LPSprites.BuildingConveyor;
            case BuildingKind.Dock: return LPSprites.BuildingDispatchery;
            default: return LPSprites.BuildingPen;
        }
    }

    // ------------------------------------------------------------------------------------------------ long pig classes

    /// <summary>Class index order = PenSimulation.PigClass: 0 Starved, 1 Lightweight, 2 Midweight, 3 Fat, 4 IllInjured.</summary>
    public const int PigClassCount = 5;

    public static string PigClassSprite(int pigClass)
    {
        switch (pigClass)
        {
            case 0: return LPSprites.PigStarved;
            case 1: return LPSprites.PigLightweight;
            case 2: return LPSprites.PigMidweight;
            case 3: return LPSprites.PigFat;
            case 4: return LPSprites.PigIllInjured;
            default: return LPSprites.PigMidweight;
        }
    }

    public static string PigClassName(int pigClass)
    {
        switch (pigClass)
        {
            case 0: return "Starved";
            case 1: return "Lightweight";
            case 2: return "Midweight";
            case 3: return "Fat";
            case 4: return "Ill / injured";
            default: return "Long pig";
        }
    }

    /// <summary>"long pig" / "long pigs".</summary>
    public static string LongPigs(int n) => n == 1 ? "long pig" : "long pigs";

    // ------------------------------------------------------------------------------------------------ numbers

    /// <summary>"$1,200" / "-$40".</summary>
    public static string Money(int amount)
    {
        string body = Mathf.Abs(amount).ToString("N0", CultureInfo.InvariantCulture);
        return amount < 0 ? "-$" + body : "$" + body;
    }

    /// <summary>"+$35" / "-$12" (deltas).</summary>
    public static string MoneyDelta(int amount) => amount >= 0 ? "+" + Money(amount) : Money(amount);

    /// <summary>"m:ss" (seconds rounded up, never negative). 1200 -> "20:00".</summary>
    public static string Time(float seconds)
    {
        int s = Mathf.Max(0, Mathf.CeilToInt(seconds - 0.001f));
        return (s / 60).ToString(CultureInfo.InvariantCulture) + ":" + (s % 60).ToString("00", CultureInfo.InvariantCulture);
    }

    /// <summary>Counter format: below 10,000 as is ("1200"), then "12.3k", "123k", "1.2M".</summary>
    public static string Compact(int v)
    {
        int a = Mathf.Abs(v);
        string sign = v < 0 ? "-" : "";
        if (a < 10000) return v.ToString(CultureInfo.InvariantCulture);
        if (a < 100000) return sign + (Mathf.Floor(a / 100f) / 10f).ToString("0.0", CultureInfo.InvariantCulture) + "k";
        if (a < 1000000) return sign + (a / 1000).ToString(CultureInfo.InvariantCulture) + "k";
        return sign + (Mathf.Floor(a / 100000f) / 10f).ToString("0.0", CultureInfo.InvariantCulture) + "M";
    }
}
