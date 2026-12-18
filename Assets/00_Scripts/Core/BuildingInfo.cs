using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;
using UnityEngine;

// =====================================================================================================================
//  Shared read model for the building panels (UI 1.0; moved from UI/Inspectors/InspectorModel.cs).
//
//  BuildingRef     - cached component lookup per Building (no GetComponentInChildren per frame).
//  InspectorNames  - one numbering for every view ("Pen 2", "Harvestry 1", "Butchery 1", "Dispatchery 1").
//  BeltRun         - walks a connected conveyor run (selection of a tile = its run) and finds where belts lead.
//  FeedStats       - exact feed numbers (gain per minute, feeding interval) read from GameConfig.
//
//  Everything here is read-only on game state, ASCII-only text.
// =====================================================================================================================

/// <summary>Kind of building the inspector knows how to show.</summary>
public enum BuildingKind { Unknown, Pen, Butcher, Plant, FeedStore, Belt, Dock }

/// <summary>Cached component lookup for one building.</summary>
public sealed class BuildingRef
{
    public Building Building;
    public BuildingKind Kind;
    public Pen Pen;
    public PenSimulation Sim;
    public PenCrises Crises;
    public Butcher Butcher;
    public ProcessingPlant Plant;
    public FeedStore Store;
    public ShippingDock Dock;
    public ConveyorBelt Belt;

    private Vector3 anchor;
    private bool anchorCached;
    private Bounds bounds;
    private bool boundsCached;

    private static readonly Dictionary<Building, BuildingRef> cache = new Dictionary<Building, BuildingRef>();
    private static readonly List<Building> dead = new List<Building>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => cache.Clear();

    public bool Alive => Building != null;

    public static BuildingRef Of(Building b)
    {
        if (b == null) return null;
        if (cache.TryGetValue(b, out BuildingRef r) && r.Kind != BuildingKind.Unknown) return r;
        if (r == null) { r = new BuildingRef { Building = b }; cache[b] = r; }
        r.Resolve();
        return r;
    }

    /// <summary>Drops entries of destroyed buildings (call now and then).</summary>
    public static void Prune()
    {
        dead.Clear();
        foreach (var kv in cache) if (kv.Key == null) dead.Add(kv.Key);
        foreach (var k in dead) cache.Remove(k);
    }

    private void Resolve()
    {
        Pen = Building.GetComponentInChildren<Pen>();
        Butcher = Building.GetComponentInChildren<Butcher>();
        Plant = Building.GetComponentInChildren<ProcessingPlant>();
        Store = Building.GetComponentInChildren<FeedStore>();
        Dock = Building.GetComponentInChildren<ShippingDock>();
        Belt = Building.GetComponentInChildren<ConveyorBelt>();
        if (Pen != null)
        {
            Sim = Pen.GetComponent<PenSimulation>();
            if (Sim == null) Sim = Building.GetComponentInChildren<PenSimulation>();
            Crises = Pen.GetComponent<PenCrises>();
            if (Crises == null) Crises = Building.GetComponentInChildren<PenCrises>();
        }
        Kind = Pen != null ? BuildingKind.Pen
             : Butcher != null ? BuildingKind.Butcher
             : Plant != null ? BuildingKind.Plant
             : Store != null ? BuildingKind.FeedStore
             : Dock != null ? BuildingKind.Dock
             : Belt != null ? BuildingKind.Belt
             : BuildingKind.Unknown;
    }

    /// <summary>Top centre of the building model (cached: buildings never move).</summary>
    public Vector3 Anchor
    {
        get
        {
            if (!anchorCached && Building != null)
            {
                anchor = Building.GetUIAnchorPosition();
                // The model may not exist on the very first frame (anchor == root); retry until it does.
                anchorCached = (anchor - Building.transform.position).sqrMagnitude > 0.0001f;
            }
            return anchor;
        }
    }

    /// <summary>World bounds of all renderers (cached), for the selection outline.</summary>
    public Bounds WorldBounds
    {
        get
        {
            if (!boundsCached && Building != null)
            {
                var rs = Building.GetComponentsInChildren<Renderer>();
                bool any = false;
                foreach (var r in rs)
                {
                    if (r == null || r is ParticleSystemRenderer) continue;
                    if (!any) { bounds = r.bounds; any = true; }
                    else bounds.Encapsulate(r.bounds);
                }
                if (!any) bounds = new Bounds(Building.transform.position, Vector3.one);
                boundsCached = any;
            }
            return bounds;
        }
    }
}

/// <summary>One numbering for every view (same numbers as PenCrises.PenLabel). Names come from <see cref="LPNames"/>.</summary>
public static class InspectorNames
{
    public static int Act => Mathf.Clamp(GameState.Act, 1, 3);

    public static string Of(Building b) => Of(BuildingRef.Of(b));

    /// <summary>"Pen 2", "Harvestry 1", "Butchery 1", "Feed Store", "Conveyor", "Dispatchery 1".</summary>
    public static string Of(BuildingRef r)
    {
        if (r == null || r.Building == null) return "Nothing";
        switch (r.Kind)
        {
            case BuildingKind.Pen: return r.Crises != null ? r.Crises.PenLabel : "Pen " + (IndexOf(Pen.All, r.Pen) + 1);
            case BuildingKind.Butcher: return ButcherWord + " " + (IndexOf(Butcher.ActiveButchers, r.Butcher) + 1);
            case BuildingKind.Plant: return LPNames.BuildingName(BuildingKind.Plant) + " " + (IndexOf(ProcessingPlant.All, r.Plant) + 1);
            case BuildingKind.FeedStore: return LPNames.BuildingName(BuildingKind.FeedStore);
            case BuildingKind.Dock: return LPNames.BuildingName(BuildingKind.Dock) + " " + (IndexOf(ShippingDock.All, r.Dock) + 1);
            case BuildingKind.Belt: return LPNames.BuildingName(BuildingKind.Belt);
            default: return string.IsNullOrEmpty(r.Building.Description) ? "Building" : r.Building.Description;
        }
    }

    /// <summary>Short name for chips and hints (same as <see cref="Of(Building)"/> in UI 1.0).</summary>
    public static string Short(Building b) => Of(BuildingRef.Of(b));

    public static string ButcherWord => LPNames.BuildingName(BuildingKind.Butcher);

    /// <summary>Feed names (one name per feed everywhere). ASCII only.</summary>
    public static string Feed(FeedType f) => LPNames.FeedName(f);
    public static string FeedShort(FeedType f) => LPNames.FeedName(f);

    public static string Unit(bool plural) => plural ? "long pigs" : "long pig";

    public static string Count(int n, string one, string many) => n.ToString(CultureInfo.InvariantCulture) + " " + (n == 1 ? one : many);

    private static int IndexOf<T>(IReadOnlyList<T> list, T item) where T : class
    {
        if (list == null || item == null) return 0;
        for (int i = 0; i < list.Count; i++) if (ReferenceEquals(list[i], item)) return i;
        return 0;
    }
}

/// <summary>A connected conveyor run (selecting a tile selects its run, ui-spec 7.8 Conveyor view).</summary>
public sealed class BeltRun
{
    public readonly List<ConveyorBelt> Tiles = new List<ConveyorBelt>(); // in travel order
    public Building Source;      // building the first tile leaves (OUT port), may be null
    public Building Destination; // building the last tile points into (IN port), may be null

    private static readonly Vector2Int[] Dirs = { Vector2Int.right, Vector2Int.left, Vector2Int.up, Vector2Int.down };
    private const int MaxTiles = 400;

    public int Count => Tiles.Count;
    public ConveyorBelt First => Tiles.Count > 0 ? Tiles[0] : null;
    public ConveyorBelt Last => Tiles.Count > 0 ? Tiles[Tiles.Count - 1] : null;

    /// <summary>True when a tile of the run is jammed (a fault that does not clear by itself).</summary>
    public bool AnyBlocked => FirstJammed != null;

    /// <summary>The first jammed tile in travel order (the root of the jam), or null.</summary>
    public ConveyorBelt FirstJammed
    {
        get { foreach (var t in Tiles) if (t != null && t.IsJammed) return t; return null; }
    }

    /// <summary>True while items wait for a busy destination or queue (normal back-pressure, not a fault).</summary>
    public bool AnyWaiting
    {
        get { foreach (var t in Tiles) if (t != null && t.IsBlocked && !t.IsJammed) return true; return false; }
    }

    /// <summary>Builds the run that contains <paramref name="tile"/>. Merges pick the first feeder (deterministic order).</summary>
    public static BeltRun From(ConveyorBelt tile)
    {
        var run = new BeltRun();
        if (tile == null) return run;
        var seen = new HashSet<ConveyorBelt> { tile };

        // walk back
        var back = new List<ConveyorBelt>();
        ConveyorBelt cur = tile;
        while (back.Count < MaxTiles)
        {
            ConveyorBelt prev = Feeder(cur, seen);
            if (prev == null) break;
            seen.Add(prev);
            back.Add(prev);
            cur = prev;
        }
        for (int i = back.Count - 1; i >= 0; i--) run.Tiles.Add(back[i]);
        run.Tiles.Add(tile);

        // walk forward
        cur = tile;
        while (run.Tiles.Count < MaxTiles)
        {
            if (!ConveyorNetwork.TryGetBelt(cur.NextCell, out ConveyorBelt next) || next == null || seen.Contains(next)) break;
            if (next.NextCell == cur.Cell) break; // two tiles pointing at each other
            seen.Add(next);
            run.Tiles.Add(next);
            cur = next;
        }

        ConveyorBelt first = run.First, last = run.Last;
        Building src = BeltPorts.BuildingAt(first.Cell - first.Direction);
        // a tile next to a footprint that points away from it is that building's OUTPUT (the building sits behind it)
        if (src != null && src.GetComponentInChildren<ConveyorBelt>() == null) run.Source = src;
        Building dst = BeltPorts.BuildingAt(last.NextCell);
        if (dst != null && dst.GetComponentInChildren<ConveyorBelt>() == null) run.Destination = dst;
        return run;
    }

    private static ConveyorBelt Feeder(ConveyorBelt cur, HashSet<ConveyorBelt> seen)
    {
        // prefer the straight feeder (behind the tile), then the sides
        if (ConveyorNetwork.TryGetBelt(cur.Cell - cur.Direction, out ConveyorBelt straight) && straight != null
            && straight.NextCell == cur.Cell && !seen.Contains(straight)) return straight;
        foreach (var d in Dirs)
        {
            if (!ConveyorNetwork.TryGetBelt(cur.Cell + d, out ConveyorBelt b) || b == null || seen.Contains(b)) continue;
            if (b.NextCell == cur.Cell && cur.NextCell != b.Cell) return b;
        }
        return null;
    }

    /// <summary>Where items leaving <paramref name="building"/> end up (first output belt), or null.</summary>
    public static Building DestinationOf(Building building, List<ConveyorBelt> scratch)
    {
        if (building == null) return null;
        ConveyorNetwork.GetOutputs(building, scratch);
        if (scratch.Count == 0) return null;
        return From(scratch[0]).Destination;
    }

    /// <summary>Where items entering <paramref name="building"/> come from (first input belt), or null.</summary>
    public static Building SourceOf(Building building, List<ConveyorBelt> scratch)
    {
        if (building == null) return null;
        ConveyorNetwork.GetInputs(building, scratch);
        if (scratch.Count == 0) return null;
        return From(scratch[0]).Source;
    }

    /// <summary>"3 units, 2 crates Mince (10)" for the items riding this run.</summary>
    public string Cargo(out int units, out int crates)
    {
        units = 0; crates = 0;
        int meat = 0, mince = 0, fillet = 0, sausage = 0;
        foreach (var t in Tiles)
        {
            if (t == null) continue;
            foreach (var it in t.Items)
            {
                if (it == null) continue;
                if (it.IsUnit) { units++; continue; }
                crates++;
                switch (it.Resource)
                {
                    case ResourceType.Meat: meat += it.Amount; break;
                    case ResourceType.Mince: mince += it.Amount; break;
                    case ResourceType.Fillet: fillet += it.Amount; break;
                    case ResourceType.Sausage: sausage += it.Amount; break;
                }
            }
        }
        var sb = new StringBuilder();
        if (units > 0) sb.Append(InspectorNames.Count(units, InspectorNames.Unit(false), InspectorNames.Unit(true)));
        void Add(int n, ResourceType t) { if (n <= 0) return; if (sb.Length > 0) sb.Append(", "); sb.Append(n).Append(' ').Append(Order.ProductName(t)); }
        Add(meat, ResourceType.Meat); Add(mince, ResourceType.Mince); Add(fillet, ResourceType.Fillet); Add(sausage, ResourceType.Sausage);
        return sb.Length == 0 ? "Empty" : sb.ToString();
    }

    /// <summary>Money refunded when every tile of the run is demolished.</summary>
    public int Refund(BuildingSelection selection)
    {
        int sum = 0;
        if (selection == null) return 0;
        foreach (var t in Tiles) if (t != null && t.Building != null) sum += selection.GetRefund(t.Building);
        return sum;
    }
}

/// <summary>Feed numbers for tooltips, read from GameConfig (FeedCatalog profiles, PenSimulationConfig.fedDuration).</summary>
public static class FeedStats
{
    /// <summary>Seconds between two feedings (same clamp as PenSimulation.FeedingInterval).</summary>
    public static float FeedingInterval => Mathf.Max(5f, GameConfig.Instance.PenSimulation.fedDuration);

    public static FeedGrowthProfile Profile(FeedType f) => GameConfig.Instance.Feeds.Get(f).profile;

    /// <summary>Rations per minute all pens on this feed eat right now.</summary>
    public static float BurnPerMinute(FeedType f)
    {
        float perFeeding = 0f;
        foreach (var p in Pen.All)
        {
            if (p == null || p.IsPreview || p.Feed != f) continue;
            var sim = p.GetComponent<PenSimulation>();
            perFeeding += sim != null ? sim.RationsNeededPerFeeding : p.AliveCount;
        }
        return perFeeding * 60f / FeedingInterval;
    }

    /// <summary>Seconds the stock of this feed lasts at the current burn (infinity when nobody eats it).</summary>
    public static float SecondsLeft(FeedType f)
    {
        IResources res = Services.Resources;
        int stock = res != null ? res.Get(FeedStore.ToResource(f)) : 0;
        float burn = BurnPerMinute(f);
        if (burn <= 0.001f) return float.PositiveInfinity;
        return stock / burn * 60f;
    }

    public static int Stock(FeedType f)
    {
        IResources res = Services.Resources;
        return res != null ? res.Get(FeedStore.ToResource(f)) : 0;
    }

    /// <summary>"+9 kg/min, no health loss, stress +2%/min" in plain words with the exact numbers.</summary>
    public static string Effect(FeedType f)
    {
        var p = Profile(f);
        var sb = new StringBuilder();
        sb.Append('+').Append(p.weightGainPerMinute.ToString("0.#", CultureInfo.InvariantCulture)).Append(" kg/min");
        if (p.healthPerMinute < -0.001f) sb.Append(", health -").Append(Mathf.RoundToInt(-p.healthPerMinute * 100f)).Append("%/min");
        else if (p.healthPerMinute > 0.001f) sb.Append(", health +").Append(Mathf.RoundToInt(p.healthPerMinute * 100f)).Append("%/min");
        else sb.Append(", no health loss");
        sb.Append(", stress +").Append(Mathf.RoundToInt(p.stressPerMinute * 100f)).Append("%/min");
        return sb.ToString();
    }

    public static string SideEffect(FeedType f) =>
        f == FeedType.GrowMax ? "Fastest gain. Heart strain, aggression, legs give out when heavy."
        : "Steady, sensible gain. Boredom still sets in.";

    public static string TimeLeftText(float seconds) =>
        float.IsInfinity(seconds) ? "not in use" : seconds <= 0f ? "out" : LPNames.Time(seconds) + " left";
}
