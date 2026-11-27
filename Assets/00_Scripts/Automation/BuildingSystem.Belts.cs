using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

/// <summary>
/// Conveyor placement mode of the BuildingSystem. Active while the previewed catalog entry is a belt
/// (its model carries a ConveyorBelt):
///   - hover shows one ghost tile; R turns its direction (there is no building rotation: a drag sets direction),
///   - left-drag lays a straight or L-shaped run, every tile pointing the way the drag goes
///     (the first axis the mouse moves along is the first leg),
///   - release pays $<see cref="AutomationBalance.BeltCost"/> per NEW tile (as many as the budget covers, in drag
///     order); dragging over existing belts re-routes them for free; other buildings are skipped,
///   - the mode stays on for the next run until Esc / right click / the hotkey again.
/// </summary>
public partial class BuildingSystem
{
    private enum GhostKind { New, Reroute, Same, Blocked, TooPoor }

    private struct BeltStep
    {
        public Vector2Int Cell;
        public Vector2Int Dir;
        public GhostKind Kind;
    }

    private readonly Dictionary<BuildingData, bool> beltDataCache = new Dictionary<BuildingData, bool>();
    private readonly List<BeltStep> beltPath = new List<BeltStep>();
    private readonly List<GameObject> beltGhosts = new List<GameObject>();
    private Transform beltGhostRoot;
    private bool beltDragging;
    private Vector2Int beltDragStart;
    private int beltFirstAxis; // 0 = not decided, 1 = x first, 2 = z first
    private Vector2Int beltDirection = Vector2Int.right;
    private bool beltModeActive;
    private string beltLabel;

    /// <summary>Raised after a belt drag was committed (new tiles, re-routed tiles).</summary>
    public event System.Action<int, int> BeltsPlaced;

    /// <summary>True when the catalog entry is a conveyor tile.</summary>
    public bool IsBeltData(BuildingData data)
    {
        if (data == null || data.Model == null) return false;
        if (!beltDataCache.TryGetValue(data, out bool isBelt))
        {
            isBelt = data.Model.GetComponent<ConveyorBelt>() != null;
            beltDataCache[data] = isBelt;
        }
        return isBelt;
    }

    /// <summary>The conveyor entry of the catalog (null when there is none).</summary>
    public BuildingData BeltData
    {
        get
        {
            foreach (BuildingData d in Catalog) if (IsBeltData(d)) return d;
            return null;
        }
    }

    /// <summary>True while the belt drag mode is showing its ghosts.</summary>
    public bool IsPlacingBelts => beltModeActive;

    /// <summary>
    /// Places one conveyor tile from code. <paramref name="free"/> skips the cost (starter farm, tutorial).
    /// An existing belt on the cell is re-routed instead. Returns the tile, or null when the cell is blocked / unaffordable.
    /// </summary>
    public ConveyorBelt TryPlaceBelt(Vector2Int cell, Vector2Int direction, bool free)
    {
        BuildingData data = BeltData;
        if (data == null || grid == null || buildingPrefab == null) return null;
        if (ConveyorNetwork.TryGetBelt(cell, out ConveyorBelt existing))
        {
            existing.SetDirection(direction);
            return existing;
        }
        List<Vector3> cells = GetFootprintAt(data, cell, out Vector3 rootPos);
        if (!grid.CanBuild(cells)) return null;

        int cost = free ? 0 : data.CurrentCost;
        if (!CanAfford(cost) || !TryPay(cost)) return null;

        Building building = Instantiate(buildingPrefab, rootPos, Quaternion.identity);
        building.Setup(data);
        building.SetPaidCost(cost);
        BuildingModel model = building.GetComponentInChildren<BuildingModel>();
        List<Vector3> placed = model != null ? model.GetAllBuildingPositions() : cells;
        if (!grid.TrySetBuilding(building, placed))
        {
            building.gameObject.SetActive(false);
            Destroy(building.gameObject);
            Refund(cost);
            return null;
        }
        ConveyorBelt belt = building.GetComponentInChildren<ConveyorBelt>();
        if (belt != null) belt.Init(grid, cell, direction);
        return belt;
    }

    // ------------------------------------------------------------------ mode

    private void UpdateBeltMode(Mouse mouse, Keyboard keyboard, Vector3 worldPosition, Vector2 mouseScreen)
    {
        beltModeActive = true;
        if (preview != null && preview.gameObject.activeSelf) preview.gameObject.SetActive(false);

        bool overUI = EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();
        pointerOverUI = overUI && !beltDragging;
        Vector2Int cell = grid.WorldToCell(worldPosition);
        cell.x = Mathf.Clamp(cell.x, 0, Mathf.Max(0, grid.Width - 1));
        cell.y = Mathf.Clamp(cell.y, 0, Mathf.Max(0, grid.Height - 1));

        if (keyboard != null && keyboard[GameKeys.RotateBelt].wasPressedThisFrame && !beltDragging)
            beltDirection = new Vector2Int(beltDirection.y, -beltDirection.x); // clockwise seen from above

        if (!beltDragging && mouse.leftButton.wasPressedThisFrame && !overUI)
        {
            beltDragging = true;
            beltDragStart = cell;
            beltFirstAxis = 0;
        }

        if (beltDragging)
        {
            Vector2Int d = cell - beltDragStart;
            if (d == Vector2Int.zero) beltFirstAxis = 0;
            else if (beltFirstAxis == 0) beltFirstAxis = Mathf.Abs(d.x) >= Mathf.Abs(d.y) ? 1 : 2;
            BuildBeltPath(beltDragStart, cell);
        }
        else
        {
            BuildBeltPath(cell, cell);
        }
        int cost = EvaluateBeltPath();
        ShowBeltGhosts(!overUI || beltDragging);

        if (beltDragging && !mouse.leftButton.isPressed)
        {
            beltDragging = false;
            CommitBeltPath();
            BuildBeltPath(cell, cell);
            cost = EvaluateBeltPath();
            ShowBeltGhosts(!overUI);
        }

        beltLabel = BeltLabelText(cost);
        bool allAffordable = true;
        foreach (BeltStep s in beltPath) if (s.Kind == GhostKind.TooPoor) { allAffordable = false; break; }
        UpdateCostLabel(!overUI || beltDragging, allAffordable && CanAfford(cost), mouseScreen);
    }

    private void BuildBeltPath(Vector2Int start, Vector2Int end)
    {
        beltPath.Clear();
        if (start == end)
        {
            beltPath.Add(new BeltStep { Cell = start, Dir = beltDirection });
            return;
        }
        Vector2Int corner = beltFirstAxis == 2 ? new Vector2Int(start.x, end.y) : new Vector2Int(end.x, start.y);
        Vector2Int dir1 = Sign(corner - start);
        Vector2Int dir2 = Sign(end - corner);
        if (dir1 == Vector2Int.zero) dir1 = dir2;
        if (dir2 == Vector2Int.zero) dir2 = dir1;

        for (Vector2Int c = start; c != corner; c += dir1)
            beltPath.Add(new BeltStep { Cell = c, Dir = dir1 });
        // The corner already points along the second leg (that is the turn).
        beltPath.Add(new BeltStep { Cell = corner, Dir = corner == end ? dir1 : dir2 });
        if (corner != end)
            for (Vector2Int c = corner + dir2; ; c += dir2)
            {
                beltPath.Add(new BeltStep { Cell = c, Dir = dir2 });
                if (c == end || beltPath.Count > 512) break;
            }
        beltDirection = beltPath[beltPath.Count - 1].Dir;
    }

    private static Vector2Int Sign(Vector2Int v) => new Vector2Int(System.Math.Sign(v.x), System.Math.Sign(v.y));

    /// <summary>Classifies every step and returns the cost of the affordable new tiles.</summary>
    private int EvaluateBeltPath()
    {
        BuildingData data = BeltData;
        int price = data != null ? data.CurrentCost : AutomationBalance.BeltCost;
        int money = HasResources ? Services.Resources.Get(ResourceType.Money) : int.MaxValue;
        int cost = 0;
        for (int i = 0; i < beltPath.Count; i++)
        {
            BeltStep s = beltPath[i];
            if (ConveyorNetwork.TryGetBelt(s.Cell, out ConveyorBelt b))
                s.Kind = b.Direction == s.Dir ? GhostKind.Same : GhostKind.Reroute;
            else if (!grid.IsCellFree(s.Cell.x, s.Cell.y))
                s.Kind = GhostKind.Blocked;
            else if (cost + price > money)
                s.Kind = GhostKind.TooPoor;
            else
            {
                s.Kind = GhostKind.New;
                cost += price;
            }
            beltPath[i] = s;
        }
        return cost;
    }

    private void CommitBeltPath()
    {
        int placed = 0, rerouted = 0, poor = 0, blocked = 0;
        var newTiles = new List<Building>();
        var turned = new List<KeyValuePair<ConveyorBelt, Vector2Int>>();
        foreach (BeltStep s in beltPath)
        {
            switch (s.Kind)
            {
                case GhostKind.New:
                    ConveyorBelt nb = TryPlaceBelt(s.Cell, s.Dir, false);
                    if (nb != null)
                    {
                        placed++;
                        Building tile = nb.GetComponentInParent<Building>();
                        if (tile != null) newTiles.Add(tile);
                    }
                    else poor++;
                    break;
                case GhostKind.Reroute:
                    if (ConveyorNetwork.TryGetBelt(s.Cell, out ConveyorBelt b) && b.Direction != s.Dir)
                    {
                        turned.Add(new KeyValuePair<ConveyorBelt, Vector2Int>(b, b.Direction)); // for Ctrl/Cmd+Z
                        b.SetDirection(s.Dir);
                        rerouted++;
                    }
                    break;
                case GhostKind.TooPoor: poor++; break;
                case GhostKind.Blocked: blocked++; break;
            }
        }
        if (newTiles.Count > 0 || turned.Count > 0)
        {
            PlacementUndo.Ensure(gameObject);
            PlacementUndo.RecordRun(newTiles, turned); // Ctrl/Cmd+Z within 10 s: full refund, re-routes turned back
        }
        if (placed > 0 || rerouted > 0)
        {
            PlayClip(placedClip);
            try { BeltsPlaced?.Invoke(placed, rerouted); }
            catch (System.Exception e) { Debug.LogException(e, this); }
            AutomationEvents.RaiseBeltPlaced(placed, rerouted);
        }
        if (poor > 0)
        {
            BuildingData data = BeltData;
            lastShortfall = Mathf.Max(0, (data != null ? data.CurrentCost : AutomationBalance.BeltCost) * poor);
            deniedReason = DenyReason.Money;
            deniedUntil = Time.unscaledTime + deniedFlashDuration;
            PlayClip(deniedClip);
            PlacementDenied?.Invoke(data, lastShortfall);
        }
        else if (placed == 0 && rerouted == 0 && blocked > 0)
        {
            DenySite();
        }
    }

    private string BeltLabelText(int cost)
    {
        int count = 0, reroute = 0, poor = 0, blocked = 0;
        foreach (BeltStep s in beltPath)
        {
            if (s.Kind == GhostKind.New) count++;
            else if (s.Kind == GhostKind.Reroute) reroute++;
            else if (s.Kind == GhostKind.TooPoor) poor++;
            else if (s.Kind == GhostKind.Blocked) blocked++;
        }
        string text;
        if (!beltDragging)
            text = $"Conveyor ${(BeltData != null ? BeltData.CurrentCost : AutomationBalance.BeltCost)}/tile\nDrag to lay a run, R turns";
        else
        {
            text = count > 0 ? $"Conveyor x{count}  ${cost}" : "Conveyor";
            if (reroute > 0) text += $"\n{reroute} re-routed (free)";
        }
        string ports = BeltPortChips();
        if (!string.IsNullOrEmpty(ports)) text += "\n" + ports;
        if (poor > 0) text += $"\nBudget covers {count} of {count + poor} tiles";
        if (blocked > 0 && beltDragging) text += $"\n{blocked} cell(s) occupied";
        if (Time.unscaledTime < deniedUntil)
            text += deniedReason == DenyReason.Site ? "\nSite unavailable" : $"\nBudget insufficient: ${lastShortfall} short";
        return text;
    }

    private void ShowBeltGhosts(bool visible)
    {
        if (beltGhostRoot == null)
        {
            beltGhostRoot = new GameObject("[BeltGhosts]").transform;
        }
        int needed = visible ? beltPath.Count : 0;
        while (beltGhosts.Count < needed) beltGhosts.Add(ConveyorBelt.BuildGhost(beltGhostRoot));
        for (int i = 0; i < beltGhosts.Count; i++)
        {
            GameObject g = beltGhosts[i];
            bool on = i < needed;
            if (g.activeSelf != on) g.SetActive(on);
            if (!on) continue;
            BeltStep s = beltPath[i];
            g.transform.position = grid.CellToWorldCenter(s.Cell) + Vector3.up * (s.Kind == GhostKind.Same || s.Kind == GhostKind.Reroute ? 0.06f : 0f);
            g.transform.rotation = ConveyorBelt.RotationFor(s.Dir);
            Transform plate = g.transform.Find("Plate");
            Renderer r = plate != null ? plate.GetComponent<Renderer>() : null;
            if (r != null)
            {
                Color c = s.Kind == GhostKind.New ? PlaceholderArt.GhostOk
                        : s.Kind == GhostKind.Reroute || s.Kind == GhostKind.Same ? PlaceholderArt.GhostReuse
                        : PlaceholderArt.GhostBad;
                r.sharedMaterial = PlaceholderArt.Lit(c);
            }
        }
    }

    // ------------------------------------------------------------------ snap chips (ui-spec 11.2)

    private enum Cargo { Unknown, Units, Meat, Goods }

    private static string Tint(Color c, string text) => "<color=#" + ColorUtility.ToHtmlStringRGB(c) + ">" + text + "</color>";

    /// <summary>"OUT: Pen 2  ->  IN: Butcher 1" for the run under the cursor, with a warning when the end refuses the cargo.</summary>
    private string BeltPortChips()
    {
        if (beltPath.Count == 0) return null;
        BeltStep first = beltPath[0], last = beltPath[beltPath.Count - 1];
        Building src = BeltPorts.BuildingAt(first.Cell - first.Dir);
        Building dst = BeltPorts.BuildingAt(last.Cell + last.Dir);
        // a path cell itself may be the source building (drag started inside it): not a port
        if (src != null && src == BeltPorts.BuildingAt(first.Cell)) src = null;

        Cargo cargo = Cargo.Unknown;
        string head;
        BuildingRef sr = src != null ? BuildingRef.Of(src) : null;
        if (sr != null && sr.Kind == BuildingKind.Belt && sr.Belt != null && sr.Belt.NextCell == first.Cell)
        {
            Building origin = BeltRun.From(sr.Belt).Source;
            cargo = CargoOf(origin != null ? BuildingRef.Of(origin) : null);
            head = Tint(UITheme.Info, "Continues belt" + (origin != null ? " from " + InspectorNames.Short(origin) : ""));
        }
        else if (sr != null && sr.Kind != BuildingKind.Belt)
        {
            cargo = CargoOf(sr);
            head = cargo != Cargo.Unknown
                ? Tint(UITheme.Brand, "OUT: " + InspectorNames.Short(src))
                : Tint(UITheme.Warn, InspectorNames.Short(src) + " sends nothing out");
        }
        else head = Tint(UITheme.TextDim, "Start: no building");

        string tail;
        BuildingRef dr = dst != null ? BuildingRef.Of(dst) : null;
        if (dr == null) tail = Tint(UITheme.TextDim, "End: no building yet");
        else if (dr.Kind == BuildingKind.Belt)
        {
            Building end = dr.Belt != null ? BeltRun.From(dr.Belt).Destination : null;
            BuildingRef er = end != null ? BuildingRef.Of(end) : null;
            string why = er != null ? Refusal(er, cargo) : null;
            tail = why != null ? Tint(UITheme.Bad, "Joins belt into " + InspectorNames.Short(end) + ": " + why)
                 : Tint(UITheme.Info, "Joins belt" + (end != null ? " into " + InspectorNames.Short(end) : ""));
        }
        else
        {
            string why = Refusal(dr, cargo);
            tail = why == null ? Tint(UITheme.Info, "IN: " + InspectorNames.Short(dst))
                 : Tint(dr.Kind == BuildingKind.Pen || dr.Kind == BuildingKind.FeedStore ? UITheme.Bad : UITheme.Warn,
                        InspectorNames.Short(dst) + ": " + why);
        }
        return head + "  >  " + tail;
    }

    private static Cargo CargoOf(BuildingRef r)
    {
        if (r == null) return Cargo.Unknown;
        switch (r.Kind)
        {
            case BuildingKind.Pen: return Cargo.Units;
            case BuildingKind.Butcher: return Cargo.Meat;
            case BuildingKind.Plant: return Cargo.Goods;
            default: return Cargo.Unknown;
        }
    }

    /// <summary>Why <paramref name="r"/> would refuse this cargo (null = it takes it).</summary>
    private static string Refusal(BuildingRef r, Cargo cargo)
    {
        string unit = InspectorNames.Unit(true);
        switch (r.Kind)
        {
            case BuildingKind.Pen: return "takes no belts";
            case BuildingKind.FeedStore: return "takes no belts";
            case BuildingKind.Butcher: return cargo == Cargo.Meat || cargo == Cargo.Goods ? "takes " + unit + " only" : null;
            case BuildingKind.Plant: return cargo == Cargo.Units ? "takes Fresh Cuts only, not " + unit
                                          : cargo == Cargo.Goods ? "takes Fresh Cuts only" : null;
            case BuildingKind.Dock: return cargo == Cargo.Units ? "ships goods, not " + unit : null;
            default: return null;
        }
    }

    /// <summary>Esc / right-tap during a drag: drop the path only, the conveyor tool stays on (ui-spec 8.3).</summary>
    private void CancelBeltDrag()
    {
        beltDragging = false;
        beltFirstAxis = 0;
        beltPath.Clear();
        ShowBeltGhosts(false);
    }

    private BeltPortMarkers portMarkers;

    /// <summary>Port arrows for the belt tool and the selected building (created once).</summary>
    private void EnsurePortMarkers()
    {
        if (portMarkers != null) return;
        portMarkers = GetComponent<BeltPortMarkers>();
        if (portMarkers == null) portMarkers = gameObject.AddComponent<BeltPortMarkers>();
        portMarkers.Init(this);
    }

    private void EndBeltMode()
    {
        beltDragging = false;
        beltModeActive = false;
        beltLabel = null;
        beltPath.Clear();
        for (int i = 0; i < beltGhosts.Count; i++)
            if (beltGhosts[i] != null && beltGhosts[i].activeSelf) beltGhosts[i].SetActive(false);
    }

    private void DestroyBeltGhosts()
    {
        EndBeltMode();
        if (beltGhostRoot != null) Destroy(beltGhostRoot.gameObject);
        beltGhostRoot = null;
        beltGhosts.Clear();
    }
}
