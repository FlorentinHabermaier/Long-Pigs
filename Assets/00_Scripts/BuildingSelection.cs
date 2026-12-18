using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

public class BuildingSelection : MonoBehaviour
{
    [SerializeField] private BuildingSystem buildingSystem;
    [SerializeField] private Camera viewCamera;
    [SerializeField] private BuildingGrid grid;

    [Header("Demolish")]
    [Tooltip("How long a refusal / refund message stays visible (seconds, unscaled).")]
    [SerializeField, Min(0.5f)] private float messageDuration = 3f;

    public Building SelectedBuilding { get; private set; }

    /// <summary>Raised whenever the selection changes (new building or null).</summary>
    public event Action<Building> SelectionChanged;
    /// <summary>Raised after a building was demolished (building, money refunded). The building is destroyed right after.</summary>
    public event Action<Building, int> BuildingDemolished;
    /// <summary>Raised when a demolish was refused (building, reason shown to the player).</summary>
    public event Action<Building, string> DemolishRefused;

    /// <summary>Last feedback line for the selection panel ("" when none or expired).</summary>
    public string Message => Time.unscaledTime < messageUntil ? message : string.Empty;
    /// <summary>True while <see cref="Message"/> is a refusal (shown in warning colour).</summary>
    public bool MessageIsWarning { get; private set; }

    /// <summary>Share of the building cost refunded on demolish (EconomyConfig.demolishRefundShare).</summary>
    public float DemolishRefundShare => GameConfig.Instance.Economy.demolishRefundShare;

    private string message = string.Empty;
    private float messageUntil = -1f;
    private int lastDemolishFrame = -1;


    private void Awake()
    {
        ResolveReferences(); // the LP building panel (UI2/Build/LPPanelHost) follows this selection
    }

    private bool Placing => buildingSystem != null && (buildingSystem.isPlacing || buildingSystem.IsPlacingBelts);

    private void ResolveReferences()
    {
        if (buildingSystem == null) buildingSystem = FindAnyObjectByType<BuildingSystem>();
        if (grid == null) grid = FindAnyObjectByType<BuildingGrid>();
        if (viewCamera == null) viewCamera = Camera.main;
    }

    private void LateUpdate()
    {
        if (buildingSystem == null || viewCamera == null || grid == null)
        {
            ResolveReferences();
            if (buildingSystem == null || viewCamera == null) return;
        }

        // A destroyed building (demolished elsewhere, scene cleanup) must not stay "selected".
        if (!ReferenceEquals(SelectedBuilding, null) && SelectedBuilding == null) SelectBuilding(null);

        if (Placing)
        {
            SelectBuilding(null);
            return;
        }

        Mouse mouse = Mouse.current;
        if (!CameraRig.WorldClickReleased(mouse)) return; // click = release without a map drag

        // Crisis memo / end screen: the click belongs to the modal panel, never to the farm.
        if (InputGate.HotkeysBlocked) return;

        if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject()) return;

        Ray ray = viewCamera.ScreenPointToRay(mouse.position.ReadValue());
        Building clickedBuilding = null;
        if (Physics.Raycast(ray, out RaycastHit hit, Mathf.Infinity,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
        {
            clickedBuilding = hit.collider.GetComponentInParent<Building>();
        }

        // Ghosts / previews are never selectable.
        if (clickedBuilding != null && clickedBuilding.GetComponentInParent<BuildingPreview>(true) != null) clickedBuilding = null;

        // (The LP panel focuses the camera on the building itself; no double-click framing.)
        SelectBuilding(clickedBuilding);
    }

    /// <summary>Selects a building from code (tutorial, bootstrap). Null clears the selection.</summary>
    public void Select(Building building) => SelectBuilding(building);

    /// <summary>Clears the selection.</summary>
    public void ClearSelection() => SelectBuilding(null);

    private void SelectBuilding(Building building)
    {
        if (building == null) building = null; // normalise destroyed objects to a real null
        if (ReferenceEquals(SelectedBuilding, building)) return;

        SelectedBuilding = building;
        SelectionChanged?.Invoke(SelectedBuilding);
    }

    /// <summary>Money returned when the given building is demolished.</summary>
    public int GetRefund(Building building) =>
        building == null ? 0 : Mathf.FloorToInt(building.PaidCost * DemolishRefundShare);

    /// <summary>
    /// Reason why the building cannot be demolished right now, or null when it can.
    /// A pen that still holds units (alive or dead) is refused, so nobody disappears from the tally.
    /// </summary>
    public string GetDemolishBlocker(Building building)
    {
        if (building == null) return "Nothing selected.";
        Pen pen = building.GetComponentInChildren<Pen>();
        if (pen != null && pen.Pigs != null && pen.Pigs.Count > 0)
        {
            int n = pen.Pigs.Count;
            return $"Pen still holds {n} {(n == 1 ? "long pig" : "long pigs")}. Send them to the Harvestry first.";
        }
        return null;
    }

    /// <summary>
    /// Demolishes the selected building (the inspector asks for confirmation first): refuses non-empty pens, refunds
    /// <see cref="DemolishRefundShare"/> of the price paid and frees the grid cells.
    /// </summary>
    public void DemolishSelectedBuilding()
    {
        // The button may be wired twice (scene + bootstrap); only the first call of a frame counts.
        if (lastDemolishFrame == Time.frameCount) return;
        lastDemolishFrame = Time.frameCount;

        Building building = SelectedBuilding;
        if (building == null) return;
        TryDemolish(building, out _, false);
    }

    /// <summary>
    /// Demolishes several buildings at once (a whole conveyor run). Refused ones are skipped. Returns the total refund.
    /// </summary>
    public int DemolishBuildings(System.Collections.Generic.IList<Building> buildings)
    {
        if (buildings == null) return 0;
        int total = 0, done = 0;
        var copy = new System.Collections.Generic.List<Building>(buildings);
        foreach (Building b in copy)
        {
            if (b == null) continue;
            if (TryDemolish(b, out int refund, true)) { total += refund; done++; }
        }
        if (done > 0)
            ShowMessage(done + (done == 1 ? " tile" : " tiles") + " removed." + (total > 0 ? $" +${total} recovered." : ""), false,
                "CONVEYOR REMOVED" + (total > 0 ? " " + LPNames.MoneyDelta(total) : ""));
        return total;
    }

    /// <summary>Demolishes one building (no confirmation). False when refused (see <see cref="GetDemolishBlocker"/>).</summary>
    public bool TryDemolish(Building building, out int refund, bool quiet)
    {
        refund = 0;
        if (building == null) return false;
        if (InputGate.HotkeysBlocked) return false;

        if (grid == null) ResolveReferences();
        if (grid == null)
        {
            Debug.LogWarning("BuildingSelection: no BuildingGrid found - cannot free cells, demolish skipped.", this);
            return false;
        }

        string blocker = GetDemolishBlocker(building);
        if (blocker != null)
        {
            ShowMessage(blocker, true, building.GetComponentInChildren<Pen>() != null ? "EMPTY THE PEN FIRST" : "CAN'T DEMOLISH THAT NOW");
            DemolishRefused?.Invoke(building, blocker);
            return false;
        }

        refund = GetRefund(building);
        string name = InspectorNames.Of(building);

        if (ReferenceEquals(SelectedBuilding, building)) SelectBuilding(null);
        grid.RemoveBuilding(building);
        if (refund > 0 && Services.Resources != null) Services.Resources.Add(ResourceType.Money, refund);

        BuildingDemolished?.Invoke(building, refund);
        building.gameObject.SetActive(false);
        Destroy(building.gameObject);

        if (!quiet) ShowMessage(refund > 0 ? $"{name} demolished. +${refund} recovered." : $"{name} demolished.", false,
            (name + " DEMOLISHED" + (refund > 0 ? " " + LPNames.MoneyDelta(refund) : "")).ToUpperInvariant());
        return true;
    }

    /// <summary>Keeps the long text in <see cref="Message"/> and shows the short form as the event banner.</summary>
    private void ShowMessage(string text, bool warning, string banner)
    {
        message = text ?? string.Empty;
        MessageIsWarning = warning;
        messageUntil = Time.unscaledTime + messageDuration;
        if (!string.IsNullOrEmpty(banner)) LPUI.Banner(banner, warning ? LPBannerKind.Bad : LPBannerKind.Neutral);
        if (warning) Debug.Log($"BuildingSelection: {text}", this);
    }
}
