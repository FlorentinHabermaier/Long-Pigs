using System.Collections.Generic;
using TMPro;
using UnityEngine;

/// <summary>
/// Conveyor panel (plan 1.6, no design screen; same box and styles). Shows the whole RUN the clicked tile belongs to:
/// title, status ("Moving 2 long pigs" / "Jammed: ..." / "Waiting: Harvestry line is full" / "Idle"), route
/// ("From Pen 1 to Harvestry 1, 7 tiles") and a description. Outline = the whole run; Demolish removes the whole run
/// (refund of every tile, as before). Baked child "Conveyor" of the BuildingPanel prefab (absolute 1920x1080 design px).
/// </summary>
public class LPConveyorPanel : LPBuildingPanel
{
    [SerializeField] private TextMeshProUGUI status, route;

    private Color statusRest;   // baked colour (normal states); a jam shows LPStyle.Bad
    private BeltRun run;
    private int runVersion = -1;
    private float nextRefresh;

    public override BuildingKind Kind => BuildingKind.Belt;

    protected override void Wire() => statusRest = status.color;

    public override void Bind(Building building)
    {
        run = null;
        runVersion = -1;
        nextRefresh = 0f;
        Refresh();
    }

    public override void Unbind()
    {
        run = null;
        runVersion = -1;
    }

    public override string DisplayName => "this conveyor" + (Run != null && Run.Count > 1 ? " (" + Run.Count + " tiles)" : "");

    /// <summary>The run of the bound tile (rebuilt when the belt network changes).</summary>
    public BeltRun Run
    {
        get
        {
            if (Ref == null || Ref.Belt == null) return null;
            if (run == null || runVersion != ConveyorNetwork.Version)
            {
                run = BeltRun.From(Ref.Belt);
                runVersion = ConveyorNetwork.Version;
            }
            return run;
        }
    }

    public override IList<GameObject> OutlineRoots()
    {
        var roots = new List<GameObject>();
        BeltRun r = Run;
        if (r != null)
            foreach (ConveyorBelt t in r.Tiles)
                if (t != null && t.Building != null && roots.Count < 120) roots.Add(t.Building.gameObject);
        if (roots.Count == 0 && Building != null) roots.Add(Building.gameObject);
        return roots;
    }

    public override string DemolishBlocker(BuildingSelection selection) => selection == null ? "Nothing selected." : null;

    public override int DemolishRefund(BuildingSelection selection)
    {
        BeltRun r = Run;
        return r != null ? r.Refund(selection) : base.DemolishRefund(selection);
    }

    public override void Demolish(BuildingSelection selection)
    {
        if (selection == null) return;
        BeltRun r = Run;
        if (r == null || r.Count == 0) { base.Demolish(selection); return; }
        var tiles = new List<Building>();
        foreach (ConveyorBelt t in r.Tiles) if (t != null && t.Building != null) tiles.Add(t.Building);
        selection.DemolishBuildings(tiles);
    }

    public override void Tick()
    {
        if (Time.unscaledTime < nextRefresh) return;
        Refresh();
    }

    private void Refresh()
    {
        nextRefresh = Time.unscaledTime + 0.25f;
        BeltRun r = Run;
        if (r == null) return;

        r.Cargo(out int units, out int crates);
        ConveyorBelt jam = r.FirstJammed;
        if (jam != null)
        {
            status.text = "Jammed: " + Capital(jam.JamReason);
            status.color = LPStyle.Bad;
        }
        else if (r.AnyWaiting)
        {
            status.text = "Waiting: " + DestinationName(r) + " line is full";
            status.color = statusRest;
        }
        else if (units + crates > 0)
        {
            status.text = "Moving " + units + " " + LPNames.LongPigs(units);
            status.color = statusRest;
        }
        else
        {
            status.text = "Idle";
            status.color = statusRest;
        }

        string from = r.Source != null ? InspectorNames.Of(r.Source) : "nowhere";
        string to = r.Destination != null ? InspectorNames.Of(r.Destination) : "nowhere";
        route.text = "From " + from + " to " + to + ", " + r.Count + (r.Count == 1 ? " tile" : " tiles");
    }

    private static string DestinationName(BeltRun r)
    {
        if (r.Destination == null) return "the";
        BuildingRef d = BuildingRef.Of(r.Destination);
        return d != null ? LPNames.BuildingName(d.Kind) : "the";
    }

    private static string Capital(string s) =>
        string.IsNullOrEmpty(s) ? s : char.ToUpperInvariant(s[0]) + s.Substring(1);
}
