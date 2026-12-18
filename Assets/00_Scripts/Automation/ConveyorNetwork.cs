using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Registry and clock of all conveyor tiles, plus the port helpers buildings use.
/// Created on demand by the first belt (one per scene, destroyed with it).
///
/// Port rule: a belt tile next to a building's footprint that points AWAY from it is that building's OUTPUT;
/// a tile that points INTO the footprint is its INPUT (items are handed to the building's IBeltConsumer).
/// </summary>
[DefaultExecutionOrder(40)]
public class ConveyorNetwork : MonoBehaviour
{
    private static readonly Dictionary<Vector2Int, ConveyorBelt> map = new Dictionary<Vector2Int, ConveyorBelt>();
    private static readonly List<ConveyorBelt> belts = new List<ConveyorBelt>();
    private static ConveyorNetwork instance;
    private static float phase;

    /// <summary>All live belt tiles.</summary>
    public static IReadOnlyList<ConveyorBelt> Belts => belts;
    /// <summary>Raised when a tile is added, removed or re-routed.</summary>
    public static event Action Changed;
    /// <summary>Increments on every change (cheap cache key).</summary>
    public static int Version { get; private set; }

    internal static bool ApplicationQuitting { get; private set; }

    /// <summary>Set by any change of the network or the grid; the next Update re-picks every tile's model.</summary>
    private static bool shapesDirty;
    /// <summary>The grid whose OccupancyChanged we listen to (buildings behind a tile turn a curve straight).</summary>
    private static BuildingGrid watchedGrid;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        map.Clear();
        belts.Clear();
        instance = null;
        phase = 0f;
        Changed = null;
        Version = 0;
        shapesDirty = false;
        watchedGrid = null;
        ApplicationQuitting = false;
        Application.quitting -= OnQuit;
        Application.quitting += OnQuit;
    }

    private static void OnQuit() => ApplicationQuitting = true;

    /// <summary>Parent of the item views (so they never inherit a belt's rotation).</summary>
    internal static Transform ItemRoot => Ensure() != null ? instance.transform : null;

    private static ConveyorNetwork Ensure()
    {
        if (instance != null) return instance;
        if (ApplicationQuitting) return null;
        instance = new GameObject("[Conveyors]").AddComponent<ConveyorNetwork>();
        return instance;
    }

    private void Awake()
    {
        if (instance != null && instance != this) { Destroy(this); return; }
        instance = this;
    }

    private void OnDestroy()
    {
        if (instance != this) return;
        instance = null;
        if (watchedGrid != null) watchedGrid.OccupancyChanged -= OnOccupancyChanged;
        watchedGrid = null;
        map.Clear();
        belts.Clear();
    }

    // ------------------------------------------------------------------ registry

    internal static bool Register(ConveyorBelt belt)
    {
        if (belt == null) return false;
        if (map.TryGetValue(belt.Cell, out ConveyorBelt existing) && existing != null && existing != belt) return false;
        Ensure();
        map[belt.Cell] = belt;
        if (!belts.Contains(belt)) belts.Add(belt);
        Watch(belt.Grid);
        NotifyChanged();
        return true;
    }

    internal static void Unregister(ConveyorBelt belt)
    {
        if (belt == null) return;
        if (map.TryGetValue(belt.Cell, out ConveyorBelt existing) && existing == belt) map.Remove(belt.Cell);
        belts.Remove(belt);
        NotifyChanged();
    }

    internal static void NotifyChanged()
    {
        Version++;
        shapesDirty = true;
        try { Changed?.Invoke(); }
        catch (Exception e) { Debug.LogException(e); }
    }

    private static void Watch(BuildingGrid grid)
    {
        if (grid == null || grid == watchedGrid) return;
        if (watchedGrid != null) watchedGrid.OccupancyChanged -= OnOccupancyChanged;
        watchedGrid = grid;
        watchedGrid.OccupancyChanged += OnOccupancyChanged;
    }

    private static void OnOccupancyChanged(BuildingGrid grid) => shapesDirty = true;

    /// <summary>
    /// Straight / curve model of every tile (visual only). Runs once after a change: belts placed, removed, turned or
    /// reversed (NotifyChanged) and buildings placed or removed (grid occupancy). Cheap: a few lookups per tile.
    /// </summary>
    private static void RefreshShapes()
    {
        shapesDirty = false;
        for (int i = 0; i < belts.Count; i++)
        {
            ConveyorBelt b = belts[i];
            if (b != null && b.IsLive) b.RefreshShape();
        }
    }

    public static bool TryGetBelt(Vector2Int cell, out ConveyorBelt belt)
    {
        if (map.TryGetValue(cell, out belt) && belt != null) return true;
        belt = null;
        return false;
    }

    /// <summary>Items on all belts (units and crates).</summary>
    public static int ItemCount
    {
        get { int n = 0; foreach (var b in belts) if (b != null) n += b.ItemCount; return n; }
    }

    /// <summary>
    /// Items on belts that still move (their tile was not blocked for <paramref name="stuckAfterSeconds"/>; negative =
    /// AutomationConfig.flowingStuckAfterSeconds). A dead-end run holds its items forever; those must not count as
    /// "this will still become money".
    /// </summary>
    public static int FlowingItemCount(float stuckAfterSeconds = -1f)
    {
        if (stuckAfterSeconds < 0f) stuckAfterSeconds = ConveyorBelt.Config.flowingStuckAfterSeconds;
        int n = 0;
        foreach (var b in belts) if (b != null && b.BlockedSeconds < stuckAfterSeconds) n += b.ItemCount;
        return n;
    }

    /// <summary>Units of a resource riding in crates right now.</summary>
    public static int CountOnBelts(ResourceType type)
    {
        int n = 0;
        foreach (var b in belts)
        {
            if (b == null) continue;
            foreach (var it in b.Items) if (!it.IsUnit && it.Resource == type) n += it.Amount;
        }
        return n;
    }

    /// <summary>Long pigs riding the belts right now.</summary>
    public static int UnitsOnBelts
    {
        get
        {
            int n = 0;
            foreach (var b in belts)
            {
                if (b == null) continue;
                foreach (var it in b.Items) if (it.IsUnit) n++;
            }
            return n;
        }
    }

    // ------------------------------------------------------------------ ports

    /// <summary>Belts that leave the building's footprint (its outputs). Clears <paramref name="into"/> first.</summary>
    public static void GetOutputs(Building building, List<ConveyorBelt> into)
    {
        into.Clear();
        BeltPorts ports = BeltPorts.Of(building);
        if (ports == null) return;
        foreach (Vector2Int cell in ports.Cells)
        {
            for (int d = 0; d < 4; d++)
            {
                Vector2Int dir = Dirs[d];
                Vector2Int n = cell + dir;
                if (ports.Contains(n)) continue;
                if (TryGetBelt(n, out ConveyorBelt b) && b.Direction == dir && !into.Contains(b)) into.Add(b);
            }
        }
    }

    /// <summary>Belts that end in the building's footprint (its inputs). Clears <paramref name="into"/> first.</summary>
    public static void GetInputs(Building building, List<ConveyorBelt> into)
    {
        into.Clear();
        BeltPorts ports = BeltPorts.Of(building);
        if (ports == null) return;
        foreach (Vector2Int cell in ports.Cells)
        {
            for (int d = 0; d < 4; d++)
            {
                Vector2Int dir = Dirs[d];
                Vector2Int n = cell + dir;
                if (ports.Contains(n)) continue;
                if (TryGetBelt(n, out ConveyorBelt b) && b.Direction == -dir && !into.Contains(b)) into.Add(b);
            }
        }
    }

    private static readonly List<ConveyorBelt> scratch = new List<ConveyorBelt>();

    /// <summary>True when at least one belt leaves this building.</summary>
    public static bool HasOutput(Building building)
    {
        if (building == null || belts.Count == 0) return false;
        GetOutputs(building, scratch);
        return scratch.Count > 0;
    }

    /// <summary>True when at least one belt ends in this building.</summary>
    public static bool HasInput(Building building)
    {
        if (building == null || belts.Count == 0) return false;
        GetInputs(building, scratch);
        return scratch.Count > 0;
    }

    /// <summary>An output belt of the building that can take an item right now (round robin), or null.</summary>
    public static ConveyorBelt FindFreeOutput(Building building)
    {
        if (building == null || belts.Count == 0) return null;
        BeltPorts ports = BeltPorts.Of(building);
        if (ports == null) return null;
        GetOutputs(building, scratch);
        int n = scratch.Count;
        for (int k = 0; k < n; k++)
        {
            ConveyorBelt b = scratch[(ports.RoundRobin + k) % n];
            if (!b.CanInsert) continue;
            ports.RoundRobin = (ports.RoundRobin + k + 1) % Mathf.Max(1, n);
            return b;
        }
        return null;
    }

    /// <summary>Puts an item onto a free output belt of the building. False when none can take it right now.</summary>
    public static bool TryPushOutput(Building building, BeltItem item)
    {
        ConveyorBelt b = FindFreeOutput(building);
        return b != null && b.TryInsert(item, b.Direction);
    }

    private static readonly Vector2Int[] Dirs = { Vector2Int.right, Vector2Int.up, Vector2Int.left, Vector2Int.down };

    // ------------------------------------------------------------------ clock

    private ConveyorBelt[] snapshot = new ConveyorBelt[64];

    private void Update()
    {
        float dt = Time.deltaTime;
        if (shapesDirty) RefreshShapes();
        int n = belts.Count;
        if (n == 0) return;
        if (snapshot.Length < n) snapshot = new ConveyorBelt[Mathf.NextPowerOfTwo(n)];
        belts.CopyTo(snapshot);

        if (dt > 0f)
        {
            dt = Mathf.Min(dt, 0.1f); // a hitch never teleports items through a queue
            phase = Mathf.Repeat(phase + ConveyorBelt.Config.beltSpeed * dt, 1f);
            for (int i = 0; i < n; i++)
            {
                ConveyorBelt b = snapshot[i];
                if (b != null && b.IsLive) b.Tick(dt);
            }
        }

        Camera cam = Camera.main;
        Quaternion camRot = cam != null ? cam.transform.rotation : Quaternion.identity;
        float t = Time.time;
        for (int i = 0; i < n; i++)
        {
            ConveyorBelt b = snapshot[i];
            if (b != null && b.IsLive) b.Animate(phase, camRot, t);
            snapshot[i] = null;
        }
    }
}

/// <summary>
/// Cached footprint cells of a building (buildings never move), plus the round-robin index of its output ports.
/// Added on demand to the Building root, destroyed with it.
/// </summary>
[DisallowMultipleComponent]
public class BeltPorts : MonoBehaviour
{
    private readonly List<Vector2Int> cells = new List<Vector2Int>();
    private readonly HashSet<Vector2Int> set = new HashSet<Vector2Int>();
    internal int RoundRobin;

    public IReadOnlyList<Vector2Int> Cells => cells;
    public bool Contains(Vector2Int c) => set.Contains(c);

    private static BuildingGrid grid;

    public static BeltPorts Of(Building building)
    {
        if (building == null) return null;
        BeltPorts p = building.GetComponent<BeltPorts>();
        if (p != null && p.cells.Count > 0) return p;
        if (grid == null) grid = FindAnyObjectByType<BuildingGrid>();
        if (grid == null) return null;
        BuildingModel model = building.GetComponentInChildren<BuildingModel>();
        if (model == null) return null;
        List<Vector3> positions;
        try { positions = model.GetAllBuildingPositions(); }
        catch (Exception) { return null; } // model not awake yet
        if (positions == null || positions.Count == 0) return null;
        if (p == null) p = building.gameObject.AddComponent<BeltPorts>();
        p.cells.Clear();
        p.set.Clear();
        foreach (Vector3 pos in positions)
        {
            Vector2Int c = grid.WorldToCell(pos);
            if (p.set.Add(c)) p.cells.Add(c);
        }
        return p;
    }

    /// <summary>The building whose footprint covers <paramref name="cell"/>, if any.</summary>
    public static Building BuildingAt(Vector2Int cell)
    {
        if (grid == null) grid = FindAnyObjectByType<BuildingGrid>();
        return grid != null ? grid.GetBuildingAt(cell) : null;
    }
}
