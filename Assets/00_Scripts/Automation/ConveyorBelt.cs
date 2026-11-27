using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// One conveyor tile (1x1 building). Lives on the belt MODEL next to BuildingModel. Its direction comes from the
/// placement drag (BuildingSystem belt mode), never from a building rotation.
///
/// Items move at <see cref="AutomationBalance.BeltSpeed"/> tiles/s, keep <see cref="AutomationBalance.ItemSpacing"/>
/// between each other (they queue, never overlap) and wait at the exit edge when nothing takes them.
///
/// Waiting is not a fault: a Butcher that already has a short queue, a Plant mid-batch or the next tile being full is
/// normal back-pressure (<see cref="IsBlocked"/>, cause <see cref="BeltBlock.Busy"/> / <see cref="BeltBlock.Queued"/>).
/// A tile is <see cref="IsJammed"/> (flashes red, raises the alert) only when its front item has been refused for a
/// while for a reason that will not clear by itself: the belt ends in nothing, the building takes no belts or not this
/// cargo, the line is off or full, or two tiles face each other.
///
/// Ports: a tile next to a building's footprint that points away from it is that building's OUTPUT, a tile that
/// points into a building is its INPUT (the building must implement <see cref="IBeltConsumer"/>).
/// Ticking and the port helpers live in <see cref="ConveyorNetwork"/>.
/// </summary>
[DisallowMultipleComponent]
public class ConveyorBelt : MonoBehaviour
{
    // ------------------------------------------------------------------ public state

    public Vector2Int Cell { get; private set; }
    public Vector2Int Direction { get; private set; } = Vector2Int.right;
    /// <summary>False on the placement ghost / catalog template; true once Init placed it on the grid.</summary>
    public bool IsLive { get; private set; }
    /// <summary>True while the front item has been waiting at the exit edge for a moment (may be normal back-pressure).</summary>
    public bool IsBlocked => blockedFor >= BlockedFlashAfter;
    /// <summary>
    /// True when the front item has been refused for <see cref="JamAfterSeconds"/> for a reason that does not clear by
    /// itself (not "the next tile is full" and not "the destination is busy"). Only jammed tiles flash and alert.
    /// </summary>
    public bool IsJammed => stuckFor >= JamAfterSeconds && IsFault(BlockCause);
    /// <summary>Why the front item waits right now (None while the tile flows).</summary>
    public BeltBlock BlockCause { get; private set; }
    /// <summary>The building at the exit of this tile when the cause is a building (refused / busy / no belts).</summary>
    public Building BlockTarget => BlockCause == BeltBlock.None || BlockCause == BeltBlock.Queued ? null : cachedTarget;
    /// <summary>Seconds the front item has been refused for a fault cause (0 while it flows or only waits).</summary>
    public float StuckSeconds => stuckFor;
    public int ItemCount => items.Count;
    /// <summary>Seconds the front item has been waiting at the exit edge (0 while the tile flows).</summary>
    public float BlockedSeconds => blockedFor;
    public IReadOnlyList<BeltItem> Items => items;
    public Building Building { get; private set; }
    /// <summary>The cell this tile hands its items to.</summary>
    public Vector2Int NextCell => Cell + Direction;

    // ------------------------------------------------------------------ internals

    private const float BlockedFlashAfter = 0.4f;
    /// <summary>Seconds a fault must last before the tile counts as jammed (short hiccups are back-pressure).</summary>
    public const float JamAfterSeconds = 8f;
    private const int SlatCount = 3;

    // index 0 = front (highest progress), last = back.
    private readonly List<BeltItem> items = new List<BeltItem>();
    private BuildingGrid grid;
    private float blockedFor;
    private float stuckFor;
    private Transform visual;
    private readonly Transform[] slats = new Transform[SlatCount];
    private GameObject flash;
    private Building cachedTarget;
    private IBeltConsumer cachedConsumer;
    private bool registered;

    // ------------------------------------------------------------------ visuals (template)

    /// <summary>Builds the tile's look under <paramref name="root"/> (frame, rubber bed, moving slats, arrow, flash).</summary>
    public static void BuildVisuals(Transform root)
    {
        var v = new GameObject("Visual").transform;
        v.SetParent(root, false);

        Material rubber = PlaceholderArt.Lit(PlaceholderArt.BeltRubber, null, null, 0.2f);
        Material frame = PlaceholderArt.Lit(PlaceholderArt.BeltFrame, null, null, 0.35f);
        Material slat = PlaceholderArt.Lit(PlaceholderArt.BeltSlat);
        Material arrow = PlaceholderArt.Lit(PlaceholderArt.BeltArrow);
        Material red = PlaceholderArt.Lit(PlaceholderArt.BeltBlocked);

        // Local +z is the running direction; Visual is rotated per tile.
        PlaceholderArt.Box(v, "Bed", new Vector3(0f, 0.045f, 0f), new Vector3(0.80f, 0.05f, 1.0f), rubber);
        PlaceholderArt.Box(v, "RailL", new Vector3(-0.44f, 0.07f, 0f), new Vector3(0.08f, 0.10f, 1.0f), frame);
        PlaceholderArt.Box(v, "RailR", new Vector3(0.44f, 0.07f, 0f), new Vector3(0.08f, 0.10f, 1.0f), frame);
        PlaceholderArt.Box(v, "LegL", new Vector3(-0.44f, 0.01f, 0f), new Vector3(0.1f, 0.02f, 0.2f), frame);
        PlaceholderArt.Box(v, "LegR", new Vector3(0.44f, 0.01f, 0f), new Vector3(0.1f, 0.02f, 0.2f), frame);
        for (int i = 0; i < SlatCount; i++)
            PlaceholderArt.Box(v, "Slat" + i, new Vector3(0f, 0.074f, 0f), new Vector3(0.78f, 0.012f, 0.07f), slat);
        // Chevron pointing along +z.
        PlaceholderArt.Box(v, "ArrowL", new Vector3(-0.07f, 0.085f, 0.03f), new Vector3(0.05f, 0.012f, 0.22f), arrow, new Vector3(0f, 45f, 0f));
        PlaceholderArt.Box(v, "ArrowR", new Vector3(0.07f, 0.085f, 0.03f), new Vector3(0.05f, 0.012f, 0.22f), arrow, new Vector3(0f, -45f, 0f));
        GameObject f = PlaceholderArt.Box(v, "Flash", new Vector3(0f, 0.09f, 0f), new Vector3(0.84f, 0.01f, 0.96f), red);
        f.SetActive(false);
    }

    /// <summary>A collider-free ghost tile for the placement drag: a tinted plate with the direction chevron.</summary>
    public static GameObject BuildGhost(Transform parent)
    {
        var go = new GameObject("BeltGhost");
        go.transform.SetParent(parent, false);
        Material arrow = PlaceholderArt.Lit(PlaceholderArt.BeltArrow);
        PlaceholderArt.Box(go.transform, "Plate", new Vector3(0f, 0.06f, 0f), new Vector3(0.9f, 0.04f, 0.9f), PlaceholderArt.Lit(PlaceholderArt.GhostOk));
        PlaceholderArt.Box(go.transform, "ArrowL", new Vector3(-0.08f, 0.09f, 0.04f), new Vector3(0.07f, 0.02f, 0.3f), arrow, new Vector3(0f, 45f, 0f));
        PlaceholderArt.Box(go.transform, "ArrowR", new Vector3(0.08f, 0.09f, 0.04f), new Vector3(0.07f, 0.02f, 0.3f), arrow, new Vector3(0f, -45f, 0f));
        return go;
    }

    public static Quaternion RotationFor(Vector2Int dir) =>
        Quaternion.LookRotation(new Vector3(dir.x, 0f, dir.y), Vector3.up);

    // ------------------------------------------------------------------ lifecycle

    private void Awake()
    {
        visual = transform.Find("Visual");
        if (visual != null)
        {
            for (int i = 0; i < SlatCount; i++) slats[i] = visual.Find("Slat" + i);
            Transform f = visual.Find("Flash");
            flash = f != null ? f.gameObject : null;
        }
    }

    /// <summary>Places this tile on the grid (called by BuildingSystem right after the building was set up).</summary>
    public void Init(BuildingGrid onGrid, Vector2Int cell, Vector2Int direction)
    {
        if (GetComponentInParent<BuildingPreview>(true) != null) return;
        grid = onGrid;
        Cell = cell;
        Building = GetComponentInParent<Building>();
        IsLive = true;
        SetDirection(direction);
        registered = ConveyorNetwork.Register(this);
    }

    /// <summary>Re-routes the tile (dragging over an existing belt). Items on it keep their place.</summary>
    public void SetDirection(Vector2Int direction)
    {
        if (direction == Vector2Int.zero) direction = Vector2Int.right;
        direction = new Vector2Int(System.Math.Sign(direction.x), direction.x != 0 ? 0 : System.Math.Sign(direction.y));
        bool changed = direction != Direction;
        Direction = direction;
        if (visual != null) visual.localRotation = RotationFor(direction);
        cachedTarget = null;
        cachedConsumer = null;
        if (changed && registered) ConveyorNetwork.NotifyChanged();
    }

    /// <summary>
    /// Turns the tile around in place (used by "Reverse run"): items keep their spot on the tile, now heading the other
    /// way, and the queue order flips so the front item is the one nearest the new exit.
    /// </summary>
    public void Reverse(Vector2Int newDirection)
    {
        Vector2Int oldDir = Direction;
        for (int i = 0; i < items.Count; i++)
        {
            BeltItem it = items[i];
            it.Progress = Mathf.Clamp01(1f - it.Progress);
            it.EntryDir = -oldDir;
        }
        items.Reverse();
        // Keep the spacing rule from the new front backwards.
        for (int i = 1; i < items.Count; i++)
        {
            float limit = items[i - 1].Progress - AutomationBalance.ItemSpacing;
            if (items[i].Progress > limit) items[i].Progress = Mathf.Max(0f, limit);
        }
        SetDirection(newDirection);
    }

    private void OnDisable()
    {
        if (!registered) return;
        registered = false;
        ConveyorNetwork.Unregister(this);
        bool teardown = !gameObject.scene.isLoaded || ConveyorNetwork.ApplicationQuitting;
        // Demolished: hand everything on so nothing silently vanishes (units to the Butcher queue, crates to stock).
        foreach (BeltItem item in items)
        {
            if (teardown) item.DestroyView();
            else item.Spill();
        }
        items.Clear();
    }

    // ------------------------------------------------------------------ items

    /// <summary>Lowest progress on this tile (1 when empty).</summary>
    private float BackProgress => items.Count == 0 ? 1f + AutomationBalance.ItemSpacing : items[items.Count - 1].Progress;

    /// <summary>True when an item could enter at the entry edge right now.</summary>
    public bool CanInsert => IsLive && BackProgress >= AutomationBalance.ItemSpacing;

    /// <summary>Puts an item onto the entry edge (or slightly further, by the overflow of the tile before).</summary>
    public bool TryInsert(BeltItem item, Vector2Int entryDirection, float progress = 0f)
    {
        if (item == null || !CanInsert) return false;
        progress = Mathf.Clamp(progress, 0f, BackProgress - AutomationBalance.ItemSpacing);
        item.Progress = Mathf.Max(0f, progress);
        item.EntryDir = entryDirection == Vector2Int.zero ? Direction : entryDirection;
        items.Add(item);
        item.EnsureView(ConveyorNetwork.ItemRoot);
        return true;
    }

    /// <summary>Moves the items (called by ConveyorNetwork every frame).</summary>
    internal void Tick(float dt)
    {
        float step = AutomationBalance.BeltSpeed * dt;
        int frame = Time.frameCount;
        bool frontBlocked = false;
        int i = 0;
        int guard = items.Count + 4; // each pass either hands an item off or advances i
        while (i < items.Count && guard-- > 0)
        {
            BeltItem it = items[i];
            // Already moved this frame (handed over from the tile before, with its overflow): do not move it twice.
            if (it.MovedFrame == frame) { i++; continue; }
            it.MovedFrame = frame;
            float target = it.Progress + step;
            if (i == 0)
            {
                if (target >= 1f)
                {
                    if (TryHandOff(it, target - 1f))
                    {
                        items.RemoveAt(0);
                        continue;
                    }
                    target = 1f;
                    frontBlocked = true;
                }
            }
            else
            {
                float limit = items[i - 1].Progress - AutomationBalance.ItemSpacing;
                if (target > limit) target = limit;
            }
            if (target > it.Progress) it.Progress = target;
            i++;
        }
        blockedFor = frontBlocked ? blockedFor + dt : 0f;
        if (!frontBlocked) BlockCause = BeltBlock.None;
        stuckFor = frontBlocked && IsFault(BlockCause) ? stuckFor + dt : 0f;
    }

    /// <summary>Causes that do not clear by themselves (the others are normal back-pressure).</summary>
    public static bool IsFault(BeltBlock cause) =>
        cause == BeltBlock.DeadEnd || cause == BeltBlock.NoConsumer || cause == BeltBlock.WrongCargo
        || cause == BeltBlock.Refused || cause == BeltBlock.Opposed;

    /// <summary>Why a consumer refused the item: busy (it will take it soon) or a real fault.</summary>
    private static BeltBlock ClassifyRefusal(IBeltConsumer consumer, BeltItem item)
    {
        switch (consumer)
        {
            case Butcher b:
                if (!item.IsUnit) return BeltBlock.WrongCargo;
                // The Butcher takes belt units only while its queue is short: waiting for it is back-pressure,
                // unless the line stands still because its cold store is full.
                return b.IsStorageFull ? BeltBlock.Refused : BeltBlock.Busy;
            case ProcessingPlant p:
                if (item.IsUnit || item.Resource != ResourceType.Meat) return BeltBlock.WrongCargo;
                if (!p.LineOn) return BeltBlock.Refused;
                return p.IsFull && !p.HasOutputBelt ? BeltBlock.Refused : BeltBlock.Busy;
            case ShippingDock d:
                if (item.IsUnit || !ShippingDock.Takes(item.Resource)) return BeltBlock.WrongCargo;
                return BeltBlock.Refused; // the dock only refuses when its bay is full of held surplus
            default:
                return BeltBlock.Refused;
        }
    }

    private bool TryHandOff(BeltItem item, float overflow)
    {
        Vector2Int next = NextCell;
        if (ConveyorNetwork.TryGetBelt(next, out ConveyorBelt nextBelt))
        {
            // Two tiles pointing at each other would pass the item back and forth forever.
            if (nextBelt.Direction == -Direction) { BlockCause = BeltBlock.Opposed; return false; }
            if (nextBelt.TryInsert(item, Direction, overflow)) return true;
            BlockCause = BeltBlock.Queued;
            return false;
        }

        if (grid == null) { BlockCause = BeltBlock.DeadEnd; return false; }
        Building target = grid.GetBuildingAt(next);
        if (target == null) { cachedTarget = null; cachedConsumer = null; BlockCause = BeltBlock.DeadEnd; return false; }
        if (!ReferenceEquals(target, cachedTarget))
        {
            cachedTarget = target;
            cachedConsumer = target.GetComponentInChildren<IBeltConsumer>();
        }
        if (cachedConsumer == null) { BlockCause = BeltBlock.NoConsumer; return false; }
        if (cachedConsumer is MonoBehaviour mb && mb == null) { cachedTarget = null; cachedConsumer = null; BlockCause = BeltBlock.DeadEnd; return false; }
        if (!cachedConsumer.TryAcceptFromBelt(item, this))
        {
            BlockCause = ClassifyRefusal(cachedConsumer, item);
            return false;
        }
        item.DestroyView();
        return true;
    }

    /// <summary>Slats, blocked flash and item positions (called by ConveyorNetwork every frame).</summary>
    internal void Animate(float phase, Quaternion cameraRotation, float time)
    {
        for (int i = 0; i < SlatCount; i++)
        {
            if (slats[i] == null) continue;
            float p = Mathf.Repeat(phase + i / (float)SlatCount, 1f);
            Vector3 lp = slats[i].localPosition;
            lp.z = (p - 0.5f) * 0.92f;
            slats[i].localPosition = lp;
        }
        if (flash != null)
        {
            bool on = IsJammed && Mathf.Repeat(time * 2.5f, 1f) < 0.55f; // back-pressure never flashes
            if (flash.activeSelf != on) flash.SetActive(on);
        }
        for (int i = 0; i < items.Count; i++)
            items[i].Place(ItemPosition(items[i]), cameraRotation, time);
    }

    /// <summary>World position of an item: entry edge -> tile centre -> exit edge (turns are drawn as a corner).</summary>
    private Vector3 ItemPosition(BeltItem item)
    {
        Vector3 c = transform.position + Vector3.up * 0.08f;
        Vector3 inDir = new Vector3(item.EntryDir.x, 0f, item.EntryDir.y);
        Vector3 outDir = new Vector3(Direction.x, 0f, Direction.y);
        float half = BuildingSystem.CellSize * 0.5f;
        float p = item.Progress;
        return p < 0.5f
            ? Vector3.Lerp(c - inDir * half, c, p * 2f)
            : Vector3.Lerp(c, c + outDir * half, (p - 0.5f) * 2f);
    }

    /// <summary>Takes the item at the exit edge off the belt (e.g. a building pulling input). Null when empty.</summary>
    public BeltItem TakeFront()
    {
        if (items.Count == 0 || items[0].Progress < 1f) return null;
        BeltItem it = items[0];
        items.RemoveAt(0);
        it.DestroyView();
        return it;
    }

    /// <summary>Status line for the selection panel.</summary>
    public string StatusText
    {
        get
        {
            string dir = Direction == Vector2Int.right ? "east" : Direction == Vector2Int.left ? "west"
                : Direction == Vector2Int.up ? "north" : "south";
            if (items.Count == 0) return $"Running {dir}. Empty.";
            string front = items[0].Describe();
            if (IsJammed) return "Jammed: " + JamReason + ".";
            if (IsBlocked)
            {
                switch (BlockCause)
                {
                    case BeltBlock.Queued: return $"Backed up: {front} queues behind the next tile.";
                    case BeltBlock.Busy: return $"Waiting: {TargetName} is busy, {front} goes in next.";
                    default: return $"Waiting: {front} is at the end.";
                }
            }
            return $"Running {dir}: {front}" + (items.Count > 1 ? $" (+{items.Count - 1})" : "");
        }
    }

    private string TargetName => cachedTarget != null && !string.IsNullOrEmpty(cachedTarget.Description) ? cachedTarget.Description : "the building";

    /// <summary>One line why this tile is jammed (for the alert and the inspector), without a trailing full stop.</summary>
    public string JamReason
    {
        get
        {
            string n = TargetName;
            BeltItem front = items.Count > 0 ? items[0] : null;
            switch (BlockCause)
            {
                case BeltBlock.DeadEnd: return "the belt ends in nothing - lead it into a building";
                case BeltBlock.NoConsumer: return n + " does not take belts";
                case BeltBlock.Opposed: return "two belt tiles point at each other - reverse one";
                case BeltBlock.WrongCargo:
                    return n + " does not take " + (front == null ? "this cargo" : front.IsUnit ? "units" : Order.ProductName(front.Resource));
                case BeltBlock.Refused:
                    switch (cachedConsumer)
                    {
                        case Butcher _: return n + " cold store is full - collect (" + GameKeys.Name(GameKeys.Action.CollectAll) + ") or belt it out";
                        case ProcessingPlant p: return p.LineOn ? n + " is full - collect (" + GameKeys.Name(GameKeys.Action.CollectAll) + ") or belt it out" : n + " line is off";
                        case ShippingDock _: return n + " loading bay is full of held surplus - turn Sell surplus on";
                        default: return n + " is not taking goods";
                    }
                default: return "nothing takes the item at the end";
            }
        }
    }
}

/// <summary>Why the front item of a belt tile waits (see <see cref="ConveyorBelt.BlockCause"/>).</summary>
public enum BeltBlock
{
    None,
    /// <summary>The next tile is full (a queue; the root cause is further down the run).</summary>
    Queued,
    /// <summary>The destination is working and takes the item soon (normal back-pressure).</summary>
    Busy,
    /// <summary>No belt and no building at the exit.</summary>
    DeadEnd,
    /// <summary>The building at the exit takes no belts (e.g. Feed Store, Pen).</summary>
    NoConsumer,
    /// <summary>The building takes belts but not this cargo (units into a Plant, crates into a Butcher).</summary>
    WrongCargo,
    /// <summary>The building stopped taking goods (line off, cold store / bay full).</summary>
    Refused,
    /// <summary>The next tile points back at this one.</summary>
    Opposed,
}
