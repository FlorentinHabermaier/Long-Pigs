using System.Collections.Generic;
using TMPro;
using UnityEngine;

/// <summary>
/// Conveyor view (ui-spec 7.8 "Conveyor view", 11.1-11.2). Selecting any tile selects its connected run: from -> to
/// (click = jump), cargo by type, travel time, blocked state with the reason, and run actions: Reverse run and
/// Remove run (confirm, refund shown). The header trash removes only the selected tile.
/// </summary>
public class BeltInspector : InspectorView
{
    public override BuildingKind Kind => BuildingKind.Belt;

    public BeltRun Run { get; private set; }

    private int runVersion = -1;
    private TextMeshProUGUI stateLine, cargo, travel;
    private UIChip fromChip, toChip;
    private UIButton reverse, removeRun;

    protected override void Build()
    {
        var route = Section("Route", out _);
        var row = HRow(route, UITheme.ChipHeight, 6f);
        fromChip = RouteChip(row, () => Run != null ? Run.Source : null);
        Text(row, "->", UITheme.SizeBody, UITheme.TextDim, true, false, 24f, -1f, TextAlignmentOptions.Center);
        toChip = RouteChip(row, () => Run != null ? Run.Destination : null);
        UITheme.Tooltip(row.gameObject, "Ports", "A tile next to a building that points away from it is its OUTPUT; a tile that points into it is its INPUT. " +
            "Pens send units, Butchers take units and send Fresh Cuts crates, plants take Fresh Cuts and send products, docks take crates.");
        stateLine = Text(route, "", UITheme.SizeSmall, UITheme.TextDim, false, true);

        var load = Section("On the belt", out _);
        cargo = Text(load, "", UITheme.SizeBody, UITheme.Text, true, true);
        travel = Text(load, "", UITheme.SizeSmall, UITheme.TextDim, false, true);

        reverse = UITheme.Button(Footer, "Reverse run", Reverse, UIIcon.ArrowRight, null, UIButtonStyle.Secondary, null,
            "Turns every tile of this run around. Items keep their place.");
        removeRun = UITheme.Button(Footer, "Remove run", AskRemove, UIIcon.Trash, null, UIButtonStyle.Danger);
        Flex(removeRun);
    }

    public override void Bind(BuildingRef r)
    {
        base.Bind(r);
        Rebuild();
    }

    public override void Unbind() { Run = null; base.Unbind(); }

    private void Rebuild()
    {
        Run = Ref != null && Ref.Belt != null ? BeltRun.From(Ref.Belt) : null;
        runVersion = ConveyorNetwork.Version;
    }

    public override string Title => Run != null ? "Conveyor - " + Plural(Run.Count, "tile", "tiles") : "Conveyor";

    public override void Refresh()
    {
        if (Ref == null || Ref.Belt == null) return;
        if (runVersion != ConveyorNetwork.Version || Run == null) Rebuild();
        if (Run == null || Run.Count == 0) return;

        if (Run.Source != null) fromChip.Set(InspectorNames.Icon(BuildingRef.Of(Run.Source).Kind), "OUT: " + InspectorNames.Short(Run.Source), UITheme.Brand);
        else fromChip.Set(UIIcon.Idle, "No source", UITheme.TextDim);
        if (Run.Destination != null)
        {
            var dk = BuildingRef.Of(Run.Destination);
            bool consumer = dk.Butcher != null || dk.Plant != null || dk.Dock != null;
            toChip.Set(consumer ? InspectorNames.Icon(dk.Kind) : UIIcon.Blocked, "IN: " + InspectorNames.Short(Run.Destination),
                consumer ? UITheme.Info : UITheme.Bad);
        }
        else toChip.Set(UIIcon.Blocked, "Ends nowhere", UITheme.Warn);

        ConveyorBelt jam = Run.FirstJammed;
        bool blocked = jam != null;
        bool waiting = !blocked && Run.AnyWaiting;
        Set(stateLine, blocked ? "Jammed: " + jam.JamReason + "."
            : Run.Destination == null ? "Items will wait at the end until it leads into a building."
            : waiting ? "Backed up: " + WaitingReason() + " Normal while the line runs at capacity."
            : "Moving.");
        SetColor(stateLine, blocked || Run.Destination == null ? UITheme.Warn : UITheme.TextDim);

        Set(cargo, Run.Cargo(out int units, out int crates));
        float secs = Run.Count / Mathf.Max(0.1f, AutomationBalance.BeltSpeed);
        Set(travel, "Speed " + AutomationBalance.BeltSpeed.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + " tiles/s, "
            + Mathf.CeilToInt(secs) + " s end to end. Up to " + Mathf.FloorToInt(1f / AutomationBalance.ItemSpacing) + " items per tile.");

        int refund = Run.Refund(Shell.Selection);
        removeRun.SetText("Remove run (+" + UITheme.Money(refund) + ")");
        removeRun.Tip.Title = "Remove all " + Run.Count + " tiles";
        removeRun.Tip.Body = "Refund " + UITheme.Money(refund) + ". Units on it go to the Butcher queue, crates to farm stock.";
        removeRun.Tip.enabled = true;
    }

    private string WaitingReason()
    {
        Building d = Run.Destination;
        if (d == null) return "items queue at the end.";
        var r = BuildingRef.Of(d);
        string n = InspectorNames.Short(d);
        if (r.Butcher != null) return n + " takes the next unit when its queue shortens.";
        if (r.Plant != null) return n + " takes the next crate when its hopper has room.";
        return n + " takes the next item soon.";
    }

    private void Reverse()
    {
        if (Run == null || Run.Count == 0) return;
        var tiles = new List<ConveyorBelt>(Run.Tiles);
        var dirs = new Vector2Int[tiles.Count];
        for (int i = 0; i < tiles.Count; i++)
        {
            Vector2Int d = -tiles[i].Direction;
            if (i > 0)
            {
                Vector2Int toPrev = tiles[i - 1].Cell - tiles[i].Cell;
                if (Mathf.Abs(toPrev.x) + Mathf.Abs(toPrev.y) == 1) d = toPrev;
            }
            dirs[i] = d;
        }
        for (int i = 0; i < tiles.Count; i++) if (tiles[i] != null) tiles[i].Reverse(dirs[i]);
        Ok("Conveyor reversed (" + Plural(tiles.Count, "tile", "tiles") + ").");
        Rebuild();
        Shell.MarkDirty();
    }

    private void AskRemove()
    {
        if (Run == null || Shell.Selection == null) return;
        int refund = Run.Refund(Shell.Selection);
        var buildings = new List<Building>();
        foreach (var t in Run.Tiles) if (t != null && t.Building != null) buildings.Add(t.Building);
        Shell.ShowConfirm(removeRun.Rect, "Remove " + Plural(buildings.Count, "tile", "tiles") + "?\n+" + UITheme.Money(refund) +
            " refund. Units on it go to the Butcher queue, crates to farm stock.", "Remove", () =>
        {
            Shell.Selection.DemolishBuildings(buildings); // logs "N tiles removed. +$X recovered."
        });
    }
}
