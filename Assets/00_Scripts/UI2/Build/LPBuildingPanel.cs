using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// UI 1.0 building panel (plan 1.6): the content of the one wooden Interaction_Box that <see cref="LPPanelHost"/> shows for
/// the selected building. One component per building kind, each on its own child of the host's frame
/// (prefab "BuildingPanel": Frame/Pen, Frame/Harvestry, ...); the host re-binds it whenever another building of that kind
/// is selected.
///
/// Life cycle (all calls come from the host, on the main thread, unscaled):
///   0. The panel's hierarchy lives in the prefab (edit it in the Unity editor); the subclass's [SerializeField]
///      references point into it.
///   1. <see cref="Wire"/> once, from the host's own Wire (the panel object is still inactive then, so a panel does not
///      rely on its own Awake): button callbacks, live tooltips, tutorial targets.
///   2. <see cref="Bind"/> when a building of this kind is selected (<see cref="Building"/> / <see cref="Ref"/> are already set).
///   3. <see cref="Tick"/> every frame while shown (refresh numbers here; cheap code only).
///   4. <see cref="HandleKeys"/> every frame while shown and hotkeys are allowed (no modal, no placement, no Ctrl/Cmd).
///   5. <see cref="Unbind"/> when the panel closes or switches to another building (the fields are cleared after it).
///
/// Coordinates: the panel's transform is a 1920x1080 design frame (stretched over the host's centred frame); the visible
/// wood is (403, 212, 690, 444) in it. The panel rect itself takes no clicks; only its buttons do.
/// </summary>
public abstract class LPBuildingPanel : MonoBehaviour
{
    /// <summary>The host that shows this panel (set by <see cref="Init"/>).</summary>
    public LPPanelHost Host { get; private set; }

    /// <summary>The bound building (null while not shown).</summary>
    public Building Building { get; private set; }

    /// <summary>Cached component lookup of <see cref="Building"/> (Pen, Sim, Butcher, Plant, Store, Dock, Belt ...).</summary>
    public BuildingRef Ref { get; private set; }

    /// <summary>True while Shift is held (Shift + click = x5 conventions).</summary>
    public static bool Shift => LPButton.ShiftHeld;

    // ------------------------------------------------------------------------------------------------ per kind

    /// <summary>The building kind this panel shows (the host maps selections by it).</summary>
    public abstract BuildingKind Kind { get; }

    /// <summary>Runtime binding, once: callbacks, live tooltips, tutorial targets. No layout values.</summary>
    protected virtual void Wire() { }

    // ------------------------------------------------------------------------------------------------ overridables

    /// <summary>A building of this panel's kind was selected. <see cref="Building"/> and <see cref="Ref"/> are set.</summary>
    public virtual void Bind(Building building) { }

    /// <summary>Every frame while shown (unscaled; also while paused).</summary>
    public virtual void Tick() { }

    /// <summary>The panel closes or switches away from <see cref="Building"/> (still set during this call).</summary>
    public virtual void Unbind() { }

    /// <summary>Panel hotkeys (B, G, M ...), every frame while shown and hotkeys are allowed.</summary>
    public virtual void HandleKeys(Keyboard kb) { }

    /// <summary>Title used by the demolish confirm ("Demolish Pen?"). Default: the building's display name.</summary>
    public virtual string DisplayName => Building != null ? InspectorNames.Of(Building) : "building";

    /// <summary>Roots for the selection outline. Default: the building itself (the Conveyor panel returns the whole run).</summary>
    public virtual IList<GameObject> OutlineRoots()
    {
        var list = new List<GameObject>();
        if (Building != null) list.Add(Building.gameObject);
        return list;
    }

    /// <summary>
    /// Reason the building cannot be demolished now (null = it can). Default: <see cref="BuildingSelection.GetDemolishBlocker"/>.
    /// </summary>
    public virtual string DemolishBlocker(BuildingSelection selection) =>
        selection != null ? selection.GetDemolishBlocker(Building) : "Nothing selected.";

    /// <summary>Money paid back on demolish (shown in the confirm).</summary>
    public virtual int DemolishRefund(BuildingSelection selection) => selection != null ? selection.GetRefund(Building) : 0;

    /// <summary>Removes the building (after the player confirmed). Default: demolish the selected building.</summary>
    public virtual void Demolish(BuildingSelection selection)
    {
        if (selection == null || Building == null) return;
        Building b = Building;
        if (selection.SelectedBuilding != b) selection.Select(b);
        selection.DemolishSelectedBuilding();
    }

    // ------------------------------------------------------------------------------------------------ host side

    /// <summary>Host only, once from the host's Wire: wires the panel.</summary>
    public void Init(LPPanelHost host)
    {
        if (Host != null) return;
        Host = host;
        Wire();
    }

    /// <summary>Host only: binds a building (sets the fields first, then calls <see cref="Bind"/>).</summary>
    public void Attach(Building building)
    {
        Building = building;
        Ref = building != null ? BuildingRef.Of(building) : null;
        if (building != null) Bind(building);
    }

    /// <summary>Host only: unbinds (calls <see cref="Unbind"/>, then clears the fields).</summary>
    public void Detach()
    {
        if (Building != null || Ref != null) Unbind();
        Building = null;
        Ref = null;
    }
}
