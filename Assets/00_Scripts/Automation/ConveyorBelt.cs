using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// One conveyor tile (1x1 building). Lives on the belt MODEL next to BuildingModel. Its direction comes from the
/// placement drag (BuildingSystem belt mode), never from a building rotation.
///
/// Items move at <see cref="AutomationConfig.beltSpeed"/> tiles/s, keep <see cref="AutomationConfig.itemSpacing"/>
/// between each other (they queue, never overlap) and wait at the exit edge when nothing takes them.
///
/// Conveyors carry long pigs only, from a Pen (OUT) to a Harvestry (IN); the Butchery, Feed Store and Dispatchery take
/// no conveyors (UI 1.0, plan 2.3 / 2.5 / 2.6). Player-facing names: Harvestry = Butcher, Butchery = ProcessingPlant,
/// Dispatchery = ShippingDock.
///
/// Waiting is not a fault: a Harvestry that already has a short queue or the next tile being full is
/// normal back-pressure (<see cref="IsBlocked"/>, cause <see cref="BeltBlock.Busy"/> / <see cref="BeltBlock.Queued"/>).
/// A tile is <see cref="IsJammed"/> (flashes red, raises the alert) only when its front item has been refused for a
/// while for a reason that will not clear by itself: the belt ends in nothing, the building takes no belts or not this
/// cargo, or two tiles face each other.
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
    /// <summary>Which model the tile shows (visual only; items and routing do not depend on it).</summary>
    public BeltShape Shape { get; private set; } = BeltShape.Straight;
    internal BuildingGrid Grid => grid;

    // ------------------------------------------------------------------ internals

    /// <summary>Balance values of the belts (cached; GameConfig.Automation).</summary>
    internal static AutomationConfig Config => config != null ? config : (config = GameConfig.Instance.Automation);
    private static AutomationConfig config;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetConfig() => config = null;

    private static float BlockedFlashAfter => Config.blockedFlashAfterSeconds;
    /// <summary>Seconds a fault must last before the tile counts as jammed (short hiccups are back-pressure).</summary>
    public static float JamAfterSeconds => Config.jamAfterSeconds;
    private const int SlatCount = 3;
    /// <summary>Height of the item pivots above the tile (belt top of the conveyor models is 0.092).</summary>
    private const float ItemHeight = 0.09f;

    // index 0 = front (highest progress), last = back.
    private readonly List<BeltItem> items = new List<BeltItem>();
    private BuildingGrid grid;
    private float blockedFor;
    private float stuckFor;
    private Transform visual;
    private readonly Transform[] slats = new Transform[SlatCount];
    private GameObject flash;
    // Shape variants under Visual (null with the placeholder boxes or when a curve model is missing).
    private GameObject straightModel, curveFromRight, curveFromLeft;
    private GameObject straightFlash, curveFromRightFlash, curveFromLeftFlash;
    private Building cachedTarget;
    private IBeltConsumer cachedConsumer;
    private bool registered;

    // ------------------------------------------------------------------ visuals (prefab 03_Prefabs/Buildings/Conveyor)

    /// <summary>Child names of the curve variants under Visual (feeder on the tile's right / left side).</summary>
    private const string CurveFromRightName = "CurveFromRight", CurveFromLeftName = "CurveFromLeft";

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
            flash = straightFlash = f != null ? f.gameObject : null;
            Transform m = visual.Find("Model");
            straightModel = m != null ? m.gameObject : null;
            curveFromRight = FindChild(visual, CurveFromRightName);
            curveFromLeft = FindChild(visual, CurveFromLeftName);
            curveFromRightFlash = FindFlash(curveFromRight);
            curveFromLeftFlash = FindFlash(curveFromLeft);
        }
    }

    private static GameObject FindChild(Transform parent, string name)
    {
        Transform t = parent.Find(name);
        return t != null ? t.gameObject : null;
    }

    private static GameObject FindFlash(GameObject variant)
    {
        if (variant == null) return null;
        Transform t = ModelLibrary.FindDeep(variant.transform, "Flash");
        return t != null ? t.gameObject : null;
    }

    // ------------------------------------------------------------------ shape (straight / curve), visual only

    /// <summary>Grid-right of a direction (x = world x, y = world z): right of +z is +x.</summary>
    private static Vector2Int RightOf(Vector2Int d) => new Vector2Int(d.y, -d.x);

    /// <summary>True when the belt on <paramref name="cell"/> exists, is live and hands its items into this tile.</summary>
    private bool FeedsMe(Vector2Int cell) =>
        ConveyorNetwork.TryGetBelt(cell, out ConveyorBelt b) && b != this && b.IsLive && b.NextCell == Cell;

    /// <summary>
    /// The shape this tile should show: a curve when exactly one belt feeds it from its left or right side and nothing
    /// feeds it from behind (no belt pointing into it, no building it is the output port of); straight otherwise.
    /// </summary>
    public BeltShape ComputeShape()
    {
        if (!IsLive) return BeltShape.Straight;
        Vector2Int back = Cell - Direction;
        if (FeedsMe(back)) return BeltShape.Straight;
        if (!ConveyorNetwork.TryGetBelt(back, out _) && grid != null)
        {
            Building behind = grid.GetBuildingAt(back);
            if (behind != null && behind != Building) return BeltShape.Straight; // output port of a producer
        }
        Vector2Int right = RightOf(Direction);
        bool fromRight = FeedsMe(Cell + right);
        bool fromLeft = FeedsMe(Cell - right);
        if (fromRight == fromLeft) return BeltShape.Straight; // none, or a T-merge from both sides
        return fromRight ? BeltShape.CurveFromRight : BeltShape.CurveFromLeft;
    }

    /// <summary>Recomputes the shape and swaps the visible model (called by ConveyorNetwork after any change).</summary>
    internal void RefreshShape()
    {
        BeltShape want = ComputeShape();
        if (want == BeltShape.CurveFromRight && curveFromRight == null) want = BeltShape.Straight;
        if (want == BeltShape.CurveFromLeft && curveFromLeft == null) want = BeltShape.Straight;
        if (want == Shape) return;
        Shape = want;
        bool straight = want == BeltShape.Straight;
        if (straightModel != null) straightModel.SetActive(straight);
        for (int i = 0; i < SlatCount; i++)
            if (slats[i] != null) slats[i].gameObject.SetActive(straight);
        if (curveFromRight != null) curveFromRight.SetActive(want == BeltShape.CurveFromRight);
        if (curveFromLeft != null) curveFromLeft.SetActive(want == BeltShape.CurveFromLeft);
        if (flash != null) flash.SetActive(false);
        flash = want == BeltShape.CurveFromRight ? curveFromRightFlash
              : want == BeltShape.CurveFromLeft ? curveFromLeftFlash
              : straightFlash;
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
            float limit = items[i - 1].Progress - Config.itemSpacing;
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
        // Demolished: hand everything on so nothing silently vanishes (long pigs to the Harvestry queue, crates to stock).
        foreach (BeltItem item in items)
        {
            if (teardown) item.DestroyView();
            else item.Spill();
        }
        items.Clear();
    }

    // ------------------------------------------------------------------ items

    /// <summary>Lowest progress on this tile (1 when empty).</summary>
    private float BackProgress => items.Count == 0 ? 1f + Config.itemSpacing : items[items.Count - 1].Progress;

    /// <summary>True when an item could enter at the entry edge right now.</summary>
    public bool CanInsert => IsLive && BackProgress >= Config.itemSpacing;

    /// <summary>Puts an item onto the entry edge (or slightly further, by the overflow of the tile before).</summary>
    public bool TryInsert(BeltItem item, Vector2Int entryDirection, float progress = 0f)
    {
        if (item == null || !CanInsert) return false;
        progress = Mathf.Clamp(progress, 0f, BackProgress - Config.itemSpacing);
        item.Progress = Mathf.Max(0f, progress);
        item.EntryDir = entryDirection == Vector2Int.zero ? Direction : entryDirection;
        items.Add(item);
        item.EnsureView(ConveyorNetwork.ItemRoot);
        return true;
    }

    /// <summary>Moves the items (called by ConveyorNetwork every frame).</summary>
    internal void Tick(float dt)
    {
        float step = Config.beltSpeed * dt;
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
                float limit = items[i - 1].Progress - Config.itemSpacing;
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

    /// <summary>
    /// Why a consumer refused the item: busy (it will take it soon) or a real fault. Only the Harvestry takes belts, and
    /// only long pigs; it refuses while its queue is full, which clears by itself (back-pressure). Every other building
    /// (Butchery, Dispatchery) takes no conveyors.
    /// </summary>
    private static BeltBlock ClassifyRefusal(IBeltConsumer consumer, BeltItem item)
    {
        MonoBehaviour mb = consumer as MonoBehaviour;
        if (mb is Butcher) return item.IsUnit ? BeltBlock.Busy : BeltBlock.WrongCargo;
        return BeltBlock.NoConsumer;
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

    /// <summary>
    /// World position of an item: entry edge -> tile centre -> exit edge (turns are drawn as a corner). On a curve tile
    /// an item that turns follows the quarter circle of the belt's centre line instead (radius half a cell around the
    /// inner corner), so it stays on the curved belt.
    /// </summary>
    private Vector3 ItemPosition(BeltItem item)
    {
        Vector3 c = transform.position + Vector3.up * ItemHeight;
        Vector3 inDir = new Vector3(item.EntryDir.x, 0f, item.EntryDir.y);
        Vector3 outDir = new Vector3(Direction.x, 0f, Direction.y);
        float half = BuildingSystem.CellSize * 0.5f;
        float p = item.Progress;
        if (Shape != BeltShape.Straight && item.EntryDir.x * Direction.x + item.EntryDir.y * Direction.y == 0)
        {
            // Inner corner K = c - in*h + out*h; P(a) = K - out*h*cos(a) + in*h*sin(a), a = 0..90 degrees.
            Vector3 k = c + (outDir - inDir) * half;
            float a = p * Mathf.PI * 0.5f;
            return k + (inDir * Mathf.Sin(a) - outDir * Mathf.Cos(a)) * half;
        }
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
            if (items.Count == 0) return "Idle.";
            string front = items[0].Describe();
            if (IsJammed) return "Jammed: " + JamReason + ".";
            if (IsBlocked)
            {
                switch (BlockCause)
                {
                    case BeltBlock.Queued: return $"Backed up: {front} queues behind the next tile.";
                    case BeltBlock.Busy: return $"Waiting: {TargetName} line is full, {front} goes in next.";
                    default: return $"Waiting: {front} is at the end.";
                }
            }
            return $"Moving {front}" + (items.Count > 1 ? $" (+{items.Count - 1})" : "") + ".";
        }
    }

    /// <summary>Display name of the building at the exit ("Harvestry", "Butchery" ...).</summary>
    private string TargetName
    {
        get
        {
            if (cachedTarget == null) return "the building";
            BuildingRef r = BuildingRef.Of(cachedTarget);
            return r != null && r.Kind != BuildingKind.Unknown ? LPNames.BuildingName(r.Kind) : "the building";
        }
    }

    /// <summary>One line why this tile is jammed (for the panel), without a trailing full stop. No hotkeys, new names.</summary>
    public string JamReason
    {
        get
        {
            string n = TargetName;
            BeltItem front = items.Count > 0 ? items[0] : null;
            switch (BlockCause)
            {
                case BeltBlock.DeadEnd: return "the conveyor ends in nothing - lead it into a Harvestry";
                case BeltBlock.NoConsumer: return n + " takes no conveyors - lead it into a Harvestry";
                case BeltBlock.Opposed: return "two conveyor tiles point at each other - turn one";
                case BeltBlock.WrongCargo:
                    return n + " does not take " + (front == null ? "this cargo" : front.IsUnit ? "long pigs" : LPNames.ProductName(front.Resource));
                case BeltBlock.Refused: return n + " line is full";
                default: return "nothing takes the long pig at the end";
            }
        }
    }
}

/// <summary>Which conveyor model a tile shows (see <see cref="ConveyorBelt.RefreshShape"/>). Visual only.</summary>
public enum BeltShape
{
    Straight,
    /// <summary>Exactly one belt feeds in from the tile's right side: ConveyorCurveLeft model (child "CurveFromRight").</summary>
    CurveFromRight,
    /// <summary>Exactly one belt feeds in from the tile's left side: ConveyorCurveRight model (child "CurveFromLeft").</summary>
    CurveFromLeft,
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
    /// <summary>The building at the exit takes no belts (Pen, Feed Store, Butchery, Dispatchery).</summary>
    NoConsumer,
    /// <summary>The building takes belts but not this cargo (a crate into a Harvestry).</summary>
    WrongCargo,
    /// <summary>The building stopped taking items for a reason that does not clear by itself (kept for compatibility).</summary>
    Refused,
    /// <summary>The next tile points back at this one.</summary>
    Opposed,
}
