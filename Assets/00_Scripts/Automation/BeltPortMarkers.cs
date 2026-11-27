using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Port arrows on building edges (ui-spec 11.1), drawn on the WorldMarkers layer of <see cref="UIRoot"/>.
///
///  * While the conveyor tool is active: every Pen / Butcher / Plant / Dock shows its ports.
///    Solid arrow = a belt is connected there (brand = OUT, points away; info = IN, points into the building).
///    Faint arrow = a free port the building could use (OUT for producers, IN for consumers).
///  * Otherwise only the selected building shows its connected ports, so the player sees where a belt attaches.
///
/// Created on demand by the BuildingSystem; read-only on game state; never takes clicks.
/// </summary>
[DefaultExecutionOrder(150)]
public class BeltPortMarkers : MonoBehaviour
{
    private const float SolidSize = 26f, HollowSize = 20f, HollowAlpha = 0.45f;

    private BuildingSystem system;
    private BuildingGrid grid;
    private RectTransform layer;
    private readonly List<Image> pool = new List<Image>();
    private readonly List<ConveyorBelt> scratch = new List<ConveyorBelt>();
    private readonly List<Vector2Int> sideCells = new List<Vector2Int>();
    private int used;
    private Camera cam;

    private static readonly Vector2Int[] Dirs = { Vector2Int.right, Vector2Int.up, Vector2Int.left, Vector2Int.down };

    public void Init(BuildingSystem owner) => system = owner;

    private void LateUpdate()
    {
        used = 0;
        try { Draw(); }
        catch (System.Exception e) { Debug.LogException(e, this); }
        for (int i = used; i < pool.Count; i++)
            if (pool[i] != null && pool[i].enabled) pool[i].enabled = false;
    }

    private void Draw()
    {
        if (grid == null) grid = FindAnyObjectByType<BuildingGrid>();
        cam = Camera.main;
        if (grid == null || cam == null || InputGate.BlockingModalOpen) return;

        bool tool = system != null && system.IsPlacingBelts;
        if (tool)
        {
            foreach (Pen p in Pen.All) if (p != null && !p.IsPreview) DrawBuilding(p.OwnerBuilding, true);
            var butchers = Butcher.ActiveButchers;
            for (int i = 0; i < butchers.Count; i++) if (butchers[i] != null) DrawBuilding(butchers[i].GetComponentInParent<Building>(), true);
            foreach (ProcessingPlant pl in ProcessingPlant.All) if (pl != null) DrawBuilding(pl.GetComponentInParent<Building>(), true);
            foreach (ShippingDock d in ShippingDock.All) if (d != null) DrawBuilding(d.GetComponentInParent<Building>(), true);
            return;
        }

        InspectorUI ui = InspectorUI.Instance;
        if (ui != null && ui.IsOpen && ui.Current != null) DrawBuilding(ui.Current, false);
    }

    private void DrawBuilding(Building b, bool showFree)
    {
        if (b == null) return;
        BuildingRef r = BuildingRef.Of(b);
        if (r == null) return;
        bool canOut = r.Kind == BuildingKind.Pen || r.Kind == BuildingKind.Butcher || r.Kind == BuildingKind.Plant;
        bool canIn = r.Kind == BuildingKind.Butcher || r.Kind == BuildingKind.Plant || r.Kind == BuildingKind.Dock;
        if (!canOut && !canIn) return;
        BeltPorts ports = BeltPorts.Of(b);
        if (ports == null) return;

        int outs = 0, ins = 0;
        if (canOut)
        {
            ConveyorNetwork.GetOutputs(b, scratch);
            outs = scratch.Count;
            foreach (ConveyorBelt belt in scratch)
                if (belt != null) Arrow(belt.Cell - belt.Direction, belt.Direction, UITheme.Brand, true);
        }
        if (canIn)
        {
            ConveyorNetwork.GetInputs(b, scratch);
            ins = scratch.Count;
            foreach (ConveyorBelt belt in scratch)
                if (belt != null) Arrow(belt.Cell, belt.Direction, UITheme.Info, true);
        }
        if (!showFree) return;

        // Free ports: one faint arrow per side (OUT at the side's middle cell, IN next to it).
        for (int d = 0; d < 4; d++)
        {
            Vector2Int dir = Dirs[d];
            sideCells.Clear();
            foreach (Vector2Int c in ports.Cells)
                if (!ports.Contains(c + dir) && grid.IsInside(c + dir)) sideCells.Add(c);
            if (sideCells.Count == 0) continue;
            sideCells.Sort((a, c) => a.x != c.x ? a.x.CompareTo(c.x) : a.y.CompareTo(c.y));
            int m = sideCells.Count / 2;
            if (canOut && outs == 0) Arrow(sideCells[m], dir, UITheme.Brand, false);
            if (canIn && ins == 0)
            {
                if (canOut && outs == 0)
                {
                    if (sideCells.Count < 2) continue; // a one-cell side shows only its OUT port
                    Vector2Int ic = sideCells[(m + sideCells.Count - 1) % sideCells.Count];
                    Arrow(ic + dir, -dir, UITheme.Info, false);
                }
                else Arrow(sideCells[m] + dir, -dir, UITheme.Info, false);
            }
        }
    }

    /// <summary>Arrow on the edge between <paramref name="from"/> and from+dir, pointing along dir.</summary>
    private void Arrow(Vector2Int from, Vector2Int dir, Color color, bool solid)
    {
        Vector3 a = grid.CellToWorldCenter(from);
        Vector3 b = grid.CellToWorldCenter(from + dir);
        Vector3 edge = (a + b) * 0.5f + Vector3.up * 0.15f;
        Vector3 s0 = cam.WorldToScreenPoint(edge);
        if (s0.z < 0f) return;
        Vector3 s1 = cam.WorldToScreenPoint(edge + (b - a).normalized * 0.5f);
        Vector2 sd = (Vector2)(s1 - s0);
        if (sd.sqrMagnitude < 0.01f) return;

        if (layer == null) layer = UIRoot.Layer(UILayer.WorldMarkers);
        if (layer == null) return;
        Image img;
        if (used < pool.Count && pool[used] != null) img = pool[used];
        else
        {
            img = UITheme.Icon(layer, UIIcon.ArrowRight, SolidSize, color, "PortArrow");
            var le = img.GetComponent<LayoutElement>();
            if (le != null) le.ignoreLayout = true;
            if (used < pool.Count) pool[used] = img; else pool.Add(img);
        }
        used++;
        float size = solid ? SolidSize : HollowSize;
        RectTransform rt = img.rectTransform;
        rt.sizeDelta = new Vector2(size, size);
        rt.localPosition = UIRoot.ScreenToLayer(UILayer.WorldMarkers, s0);
        rt.localEulerAngles = new Vector3(0f, 0f, Mathf.Atan2(sd.y, sd.x) * Mathf.Rad2Deg);
        Color c = color;
        if (!solid) c.a *= HollowAlpha;
        img.color = c;
        if (!img.enabled) img.enabled = true;
    }

    private void OnDestroy()
    {
        foreach (Image i in pool) if (i != null) Destroy(i.gameObject);
        pool.Clear();
    }
}
