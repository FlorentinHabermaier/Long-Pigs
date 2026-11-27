using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;
using UnityEngine;

// =====================================================================================================================
//  Shared read model for the inspector and the world badges (ui-spec 5, 7.8, 10).
//
//  BuildingRef     - cached component lookup per Building (no GetComponentInChildren per frame).
//  InspectorNames  - one numbering for every view ("Pen 2", "Butcher 1", "Processing Plant 1", "Shipping Dock 1").
//  BuildingStatus  - ONE evaluation of "the state of this building" used by the badge AND the inspector header chip,
//                    so the world and the panel never disagree (icon + colour + word, ui-spec 5).
//  BeltRun         - walks a connected conveyor run (selection of a tile = its run) and finds where belts lead.
//  FeedStats       - exact feed numbers (gain per minute, feeding interval) read from PenSimulation.
//
//  Everything here is read-only on game state, ASCII-only text (the TMP font lacks the ellipsis and some symbols).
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

/// <summary>One numbering for every view (same numbers as PenCrises.PenLabel).</summary>
public static class InspectorNames
{
    public static int Act => Mathf.Clamp(GameState.Act, 1, 3);

    public static string Of(Building b) => Of(BuildingRef.Of(b));

    public static string Of(BuildingRef r)
    {
        if (r == null || r.Building == null) return "Nothing";
        switch (r.Kind)
        {
            case BuildingKind.Pen: return r.Crises != null ? r.Crises.PenLabel : "Pen " + (IndexOf(Pen.All, r.Pen) + 1);
            case BuildingKind.Butcher: return ButcherWord + " " + (IndexOf(Butcher.ActiveButchers, r.Butcher) + 1);
            case BuildingKind.Plant: return "Processing Plant " + (IndexOf(ProcessingPlant.All, r.Plant) + 1);
            case BuildingKind.FeedStore: return "Feed Store";
            case BuildingKind.Dock: return "Shipping Dock " + (IndexOf(ShippingDock.All, r.Dock) + 1);
            case BuildingKind.Belt: return "Conveyor";
            default: return string.IsNullOrEmpty(r.Building.Description) ? "Building" : r.Building.Description;
        }
    }

    /// <summary>Short name for chips ("Butcher 1", "Plant 2", "Dock 1").</summary>
    public static string Short(Building b)
    {
        var r = BuildingRef.Of(b);
        if (r == null) return "nothing";
        switch (r.Kind)
        {
            case BuildingKind.Plant: return "Plant " + (IndexOf(ProcessingPlant.All, r.Plant) + 1);
            case BuildingKind.Dock: return "Dock " + (IndexOf(ShippingDock.All, r.Dock) + 1);
            default: return Of(r);
        }
    }

    public static string ButcherWord => Act <= 1 ? "Butcher" : "Processing Station";

    public static string Subtitle(BuildingRef r)
    {
        if (r == null) return null;
        int act = Act;
        switch (r.Kind)
        {
            case BuildingKind.Pen: return act == 1 ? "Happy Meadow Pen" : act == 2 ? "Holding Unit" : "Holding";
            case BuildingKind.Butcher: return act == 1 ? "The Harvest Barn" : "Primary processing";
            case BuildingKind.Plant: return act == 1 ? "Sunny Acres kitchen" : "Secondary processing";
            case BuildingKind.FeedStore: return act == 1 ? "Nutrition partner" : "Input supplier";
            case BuildingKind.Belt: return act == 1 ? "Hands-free transport" : "Material handling";
            case BuildingKind.Dock: return act == 1 ? "Off to happy tables" : "Outbound logistics";
            default: return null;
        }
    }

    public static UIIcon Icon(BuildingKind k)
    {
        switch (k)
        {
            case BuildingKind.Pen: return UIIcon.Pen;
            case BuildingKind.Butcher: return UIIcon.Butcher;
            case BuildingKind.Plant: return UIIcon.Plant;
            case BuildingKind.FeedStore: return UIIcon.FeedStore;
            case BuildingKind.Belt: return UIIcon.Belt;
            case BuildingKind.Dock: return UIIcon.Dock;
            default: return UIIcon.Info;
        }
    }

    public static UIIcon ProductIcon(ResourceType t)
    {
        switch (t)
        {
            case ResourceType.Meat: return UIIcon.FreshCuts;
            case ResourceType.Mince: return UIIcon.Mince;
            case ResourceType.Fillet: return UIIcon.Fillet;
            case ResourceType.Sausage: return UIIcon.Sausage;
            default: return UIIcon.Sack;
        }
    }

    /// <summary>Feed names (one name per feed everywhere, ui-spec 12). ASCII only.</summary>
    public static string Feed(FeedType f) => f == FeedType.Cheap ? "Filler Mix" : f == FeedType.GrowMax ? "GrowMax" : "Harvest Blend";
    public static string FeedShort(FeedType f) => f == FeedType.Cheap ? "Filler" : f == FeedType.GrowMax ? "GrowMax" : "Blend"; // F15: "Harvest" is the verb

    public static string Unit(bool plural) => Act <= 1 ? (plural ? "residents" : "resident") : (plural ? "units" : "unit");
    public static string ProcessVerb => Act <= 1 ? "Harvest" : "Process";

    public static string Count(int n, string one, string many) => n.ToString(CultureInfo.InvariantCulture) + " " + (n == 1 ? one : many);

    private static int IndexOf<T>(IReadOnlyList<T> list, T item) where T : class
    {
        if (list == null || item == null) return 0;
        for (int i = 0; i < list.Count; i++) if (ReferenceEquals(list[i], item)) return i;
        return 0;
    }
}

/// <summary>Badge / header state of a building.</summary>
public struct BuildingState
{
    public bool Show;        // false = no badge (nothing worth saying)
    public UIStatus Status;
    public int Count;        // counter next to the badge (0 = none)
    public float Progress;   // 0..1 ring (negative = no ring)
    public bool Automated;   // small chevron corner (pen auto-ship on, belt-fed)
    public string Line;      // one line with exact numbers (tooltip / header chip tooltip)
}

/// <summary>The single status evaluation (ui-spec 10). Badges and the inspector header both read this.</summary>
public static class BuildingStatus
{
    public static BuildingState Evaluate(BuildingRef r)
    {
        var s = new BuildingState { Progress = -1f };
        if (r == null || r.Building == null) return s;
        switch (r.Kind)
        {
            case BuildingKind.Pen: return EvalPen(r, s);
            case BuildingKind.Butcher: return EvalButcher(r, s);
            case BuildingKind.Plant: return EvalPlant(r, s);
            case BuildingKind.Dock: return EvalDock(r, s);
            case BuildingKind.Belt: return EvalBelt(r, s);
            default: return s;
        }
    }

    private static BuildingState EvalPen(BuildingRef r, BuildingState s)
    {
        Pen pen = r.Pen;
        int alive = pen.AliveCount, cap = pen.Capacity, ready = pen.ReadyCount, unwell = 0;
        if (r.Sim != null)
        {
            var pigs = pen.Pigs;
            for (int i = 0; i < pigs.Count; i++)
            {
                var p = pigs[i];
                if (p == null || !p.Alive) continue;
                var c = r.Sim.GetCondition(p);
                if ((c & (PenSimulation.Condition.Sick | PenSimulation.Condition.Injured)) != 0) unwell++;
            }
        }
        int dead = pen.PendingDisposal;
        s.Automated = pen.AutoShip;
        var sb = new StringBuilder(96);
        sb.Append(alive).Append('/').Append(cap).Append(' ').Append(InspectorNames.Unit(true));
        if (ready > 0) sb.Append(", ").Append(ready).Append(" ready (").Append(Mathf.RoundToInt(pen.AutoShipWeightKg)).Append(" kg+)");
        if (unwell > 0) sb.Append(", ").Append(unwell).Append(" unwell");
        if (dead > 0) sb.Append(", ").Append(dead).Append(InspectorNames.Act <= 1 ? " not moving" : " shrinkage");
        sb.Append(", ").Append(InspectorNames.Feed(pen.Feed));
        if (r.Sim != null && r.Sim.FeedShortage) sb.Append(" (OUT)");
        s.Line = sb.ToString();

        s.Show = true;
        if (r.Crises != null && r.Crises.IsWarning) { s.Status = UIStatus.Sick; s.Count = Mathf.Max(unwell, 1); return s; }
        if (r.Sim != null && r.Sim.FeedShortage) { s.Status = UIStatus.Starving; return s; }
        if (unwell > 0 || dead > 0) { s.Status = UIStatus.Sick; s.Count = unwell + dead; return s; }
        if (pen.IsOvercrowded) { s.Status = UIStatus.OverCapacity; s.Count = alive; return s; }
        if (ready > 0) { s.Status = UIStatus.Ready; s.Count = ready; return s; }
        // Empty before Hands-free: a pen that automation emptied needs the player (restock), the chevron corner
        // (s.Automated) still says it is belted.
        if (alive == 0)
        {
            s.Status = UIStatus.Idle;
            s.Line += ", empty: restock (B, or N for all pens)";
            return s;
        }
        if (pen.AutoShip) { s.Status = UIStatus.Automated; return s; }
        s.Show = false; // growing quietly: nothing to say
        s.Status = UIStatus.Working;
        return s;
    }

    private static BuildingState EvalButcher(BuildingRef r, BuildingState s)
    {
        Butcher b = r.Butcher;
        s.Show = true;
        s.Automated = b.HasInputBelt || b.HasOutputBelt;
        s.Line = "Cold store " + b.StoredMeat + "/" + b.StorageCapacity + " Fresh Cuts, " + b.Load + " in line";
        if (b.IsStorageFull) { s.Status = UIStatus.Blocked; s.Count = b.StoredMeat; s.Line += ", line halted"; return s; }
        if (b.StoredMeat > 0 && !b.HasOutputBelt) { s.Status = UIStatus.Ready; s.Count = b.StoredMeat; s.Progress = b.IsProcessing ? b.Progress01 : -1f; return s; }
        if (b.IsProcessing) { s.Status = UIStatus.Working; s.Count = b.Load; s.Progress = b.Progress01; return s; }
        s.Status = UIStatus.Idle;
        return s;
    }

    private static BuildingState EvalPlant(BuildingRef r, BuildingState s)
    {
        ProcessingPlant p = r.Plant;
        s.Show = true;
        s.Automated = p.FollowOrders || p.HasInputBelt || p.HasOutputBelt;
        s.Line = Order.ProductName(p.Product) + (p.FollowOrders ? " (Auto)" : "") + ", cold store " + p.StoredBatches + "/" + p.MaxStoredBatches + " batches";
        if (p.IsFull || p.State == ProcessingPlant.PlantState.StorageFull) { s.Status = UIStatus.Blocked; s.Count = p.StoredBatches; return s; }
        if (!p.LineOn || p.State == ProcessingPlant.PlantState.Off) { s.Status = UIStatus.Off; return s; }
        if (p.IsBatchRunning) { s.Status = UIStatus.Working; s.Progress = p.Progress01; s.Count = p.HasOutputBelt ? 0 : p.StoredBatches; return s; }
        if (p.HasOutput && !p.HasOutputBelt) { s.Status = UIStatus.Ready; s.Count = p.StoredBatches; return s; }
        s.Status = UIStatus.Idle;
        s.Line += p.AutoIdleNoDemand ? ", Auto: no order wants processed goods (Fresh Cuts stay in stock)" : ", waiting for Fresh Cuts";
        return s;
    }

    private static BuildingState EvalDock(BuildingRef r, BuildingState s)
    {
        ShippingDock d = r.Dock;
        s.Show = true;
        s.Automated = true;
        s.Line = "Bay " + d.HeldTotal + "/" + d.Capacity + (d.SellSurplus ? ", sells surplus" : ", holds surplus");
        if (d.IsBlocking) { s.Status = UIStatus.Blocked; s.Count = d.HeldTotal; s.Line += ", FULL: belts back up"; return s; }
        if (d.HeldTotal > 0) { s.Status = UIStatus.Automated; s.Count = d.HeldTotal; return s; }
        if (!d.HasInputBelt) { s.Status = UIStatus.Idle; s.Line += ", no input belt"; return s; }
        s.Show = false;
        s.Status = UIStatus.Automated;
        return s;
    }

    private static BuildingState EvalBelt(BuildingRef r, BuildingState s)
    {
        s.Show = false; // belts flash themselves; the run state is in the inspector
        // Back-pressure (destination busy, next tile full) is normal: only a real jam is Blocked.
        s.Status = r.Belt != null && r.Belt.IsJammed ? UIStatus.Blocked : UIStatus.Automated;
        s.Line = r.Belt != null ? r.Belt.StatusText : "";
        return s;
    }

    /// <summary>Status word for the header chip, with the Act wording of the status language.</summary>
    public static string Word(UIStatus s, BuildingKind kind)
    {
        if (kind == BuildingKind.Belt) return s == UIStatus.Blocked ? "Jammed" : "Moving";
        if (kind == BuildingKind.Pen && s == UIStatus.Working) return InspectorNames.Act <= 1 ? "Growing" : "Fattening";
        if (kind == BuildingKind.Pen && s == UIStatus.Idle) return InspectorNames.Act <= 1 ? "Empty" : "Input low";
        return UITheme.StatusWord(s);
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

/// <summary>Exact feed numbers from PenSimulation (read once through its public getters).</summary>
public static class FeedStats
{
    private static bool read;
    private static float interval = 15f;
    private static readonly PenSimulation.FeedProfile[] profiles =
    {
        new PenSimulation.FeedProfile { weightGainPerMinute = 7f, healthPerMinute = -0.07f, stressPerMinute = 0.03f },
        new PenSimulation.FeedProfile { weightGainPerMinute = 10f, healthPerMinute = 0f, stressPerMinute = 0.02f },
        new PenSimulation.FeedProfile { weightGainPerMinute = 18f, healthPerMinute = -0.06f, stressPerMinute = 0.25f },
    };

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => read = false;

    private static void Read()
    {
        if (read) return;
        PenSimulation sim = null;
        foreach (var p in Pen.All) { if (p == null) continue; sim = p.GetComponent<PenSimulation>(); if (sim != null) break; }
        if (sim == null) return;
        read = true;
        interval = Mathf.Max(1f, sim.FeedingInterval);
        profiles[0] = sim.GetFeedProfile(FeedType.Cheap);
        profiles[1] = sim.GetFeedProfile(FeedType.Standard);
        profiles[2] = sim.GetFeedProfile(FeedType.GrowMax);
    }

    public static float FeedingInterval { get { Read(); return interval; } }
    public static PenSimulation.FeedProfile Profile(FeedType f) { Read(); return profiles[Mathf.Clamp((int)f, 0, 2)]; }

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

    /// <summary>"+10 kg/min, no health loss, mild stress" in plain words with the exact numbers.</summary>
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
        f == FeedType.Cheap ? "Slow gain. Lean bodies get bony and sick."
        : f == FeedType.GrowMax ? "Fastest gain. Heart strain, aggression, legs give out when heavy."
        : "Steady, sensible gain. Boredom still sets in.";

    public static string TimeLeftText(float seconds) =>
        float.IsInfinity(seconds) ? "not in use" : seconds <= 0f ? "out" : UITheme.Duration(seconds) + " left";
}
