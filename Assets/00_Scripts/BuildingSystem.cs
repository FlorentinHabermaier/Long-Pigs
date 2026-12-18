using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

/// <summary>
/// Placement of buildings on the grid (preview ghost, cost, hotkeys). Conveyor belts use a drag mode that lives in
/// Automation/BuildingSystem.Belts.cs (partial class).
/// </summary>
public partial class BuildingSystem : MonoBehaviour
{
    public const float CellSize = 1f;

    [Tooltip("Everything the player can build, in hotkey order (04_Data/Buildings/BuildingCatalog).")]
    [SerializeField] private BuildingCatalog catalog;
    [Tooltip("Name plaque put on every placed building (03_Prefabs/World/NameLabel).")]
    [SerializeField] private NameLabel nameLabelPrefab;
    [SerializeField] private BuildingPreview previewPrefab;
    [SerializeField] private Building buildingPrefab;
    [SerializeField] private BuildingGrid grid;

    [Header("Placement cost")]
    [Tooltip("Optional label (screen-space TMP text) that follows the cursor and shows the cost of the previewed building.")]
    [SerializeField] private TMP_Text costLabel;
    [Tooltip("Screen-space offset of the cost label from the mouse cursor (pixels).")]
    [SerializeField] private Vector2 costLabelOffset = new Vector2(24f, -24f);
    [Tooltip("Draw a minimal IMGUI cost label when no costLabel is assigned. Editor and development builds only; " +
             "release builds rely on the styled TMP costLabel.")]
    [SerializeField] private bool fallbackCostLabel = true;
    [SerializeField] private Color affordableColor = new Color(0.86f, 0.90f, 0.95f);
    [SerializeField] private Color unaffordableColor = new Color(0.90f, 0.36f, 0.33f);
    [Tooltip("How long the 'not enough money' / 'site unavailable' message stays after a denied click (seconds).")]
    [SerializeField, Min(0f)] private float deniedFlashDuration = 1.2f;
    [Tooltip("Holding Shift while placing keeps the preview active for placing several copies.")]
    [SerializeField] private bool shiftKeepsPlacing = true;

    [Header("Optional audio feedback")]
    [SerializeField] private AudioSource audioSource;
    [SerializeField] private AudioClip placedClip;
    [SerializeField] private AudioClip deniedClip;

    /// <summary>Raised after a building was placed and paid for (building, money spent).</summary>
    public event Action<Building, int> BuildingPlaced;

    /// <summary>Highest hotkey (keys 1..9); catalog entries beyond that are reachable via the build menu only.</summary>
    public const int MaxHotkeys = 9;

    private static readonly Key[] DigitKeys =
    {
        Key.Digit1, Key.Digit2, Key.Digit3, Key.Digit4, Key.Digit5,
        Key.Digit6, Key.Digit7, Key.Digit8, Key.Digit9,
    };

    private static readonly BuildingData[] NoBuildings = new BuildingData[0];

    /// <summary>Everything the player can build, in hotkey order (index 0 = key 1).</summary>
    public IReadOnlyList<BuildingData> Catalog => catalog != null ? catalog.Buildings : NoBuildings;

    /// <summary>Building data currently being previewed for placement (null when not placing).</summary>
    public BuildingData ActivePlacement => preview != null ? preview.Data : null;

    /// <summary>Hotkey number (1..9) of a catalog entry, or 0 when it has none.</summary>
    public int GetHotkey(BuildingData data)
    {
        int index = IndexOf(data);
        return index >= 0 && index < MaxHotkeys ? index + 1 : 0;
    }

    /// <summary>Whether a catalog entry is affordable right now (true when no economy exists).</summary>
    public bool CanAffordData(BuildingData data) => data != null && CanAfford(data.CurrentCost);

    /// <summary>
    /// Starts the placement preview for a building (build menu buttons, tutorial). Calling it with the
    /// entry that is already being placed cancels the preview (toggle). Ignored while a modal panel is open.
    /// </summary>
    public void BeginPlacement(BuildingData data)
    {
        if (data == null || InputBlocked) return;
        if (preview != null && preview.Data == data)
        {
            CancelPreview();
            return;
        }
        Vector3 position = grid != null ? grid.transform.position : transform.position;
        Mouse mouse = Mouse.current;
        if (mouse != null && grid != null && TryGetMouseWorldPosition(mouse.position.ReadValue(), out Vector3 p))
            position = p;
        SelectBuilding(data, position);
    }

    /// <summary>The grid this system places on.</summary>
    public BuildingGrid Grid => grid;

    /// <summary>
    /// World positions of the footprint cells of <paramref name="data"/> when its lowest cell sits on
    /// <paramref name="minCell"/>. Read from the model template (works for inactive templates too).
    /// </summary>
    public List<Vector3> GetFootprintAt(BuildingData data, Vector2Int minCell, out Vector3 rootPosition)
    {
        rootPosition = Vector3.zero;
        var result = new List<Vector3>();
        if (data == null || data.Model == null || grid == null) return result;

        Transform modelRoot = data.Model.transform;
        BuildingShapeUnit[] units = data.Model.GetComponentsInChildren<BuildingShapeUnit>(true);
        if (units.Length == 0) return result;

        float minX = float.MaxValue, minZ = float.MaxValue;
        var offsets = new List<Vector3>(units.Length);
        foreach (BuildingShapeUnit u in units)
        {
            Vector3 o = u.transform.position - modelRoot.position;
            offsets.Add(o);
            minX = Mathf.Min(minX, o.x);
            minZ = Mathf.Min(minZ, o.z);
        }
        Vector3 target = grid.CellToWorldCenter(minCell.x, minCell.y);
        rootPosition = new Vector3(target.x - minX, grid.transform.position.y, target.z - minZ);
        foreach (Vector3 o in offsets) result.Add(rootPosition + new Vector3(o.x, 0f, o.z));
        return result;
    }

    // Only a modal blocks building. A player pause (Space) does not: planning while paused is the point of pausing.
    private static bool InputBlocked => InputGate.ModalOpen || InputGate.MenuOpen;

    /// <summary>Screen-space label that follows the cursor with the placement cost (LPCursorLabel in the scene).</summary>
    public TMP_Text CostLabel
    {
        get => costLabel;
        set
        {
            costLabel = value;
            if (costLabel != null) { fallbackCostLabel = false; costLabel.gameObject.SetActive(false); }
        }
    }

    private int IndexOf(BuildingData data)
    {
        if (data == null) return -1;
        IReadOnlyList<BuildingData> list = Catalog;
        for (int i = 0; i < list.Count; i++)
            if (list[i] == data) return i;
        return -1;
    }

    private BuildingPreview preview;
    private int lastPlacementEndFrame = -1;
    private float deniedUntil = -1f;
    private DenyReason deniedReason = DenyReason.None;
    private bool pointerOverUI;
    private bool rightCancelArmed;
    private Vector2 rightCancelPos;

    private enum DenyReason { None, Money, Site }
    private int lastShortfall;
    private bool warnedNoResources;

    public bool isPlacing =>
        preview != null || lastPlacementEndFrame == Time.frameCount;

    /// <summary>Cost of the building currently being previewed (0 when none).</summary>
    public int CurrentCost => preview != null && preview.Data != null ? preview.Data.CurrentCost : 0;

    /// <summary>
    /// Building data behind a hotkey slot (1 = key "1" = Catalog[0], ...); null for unknown slots.
    /// </summary>
    public BuildingData GetBuildingData(int slot)
    {
        IReadOnlyList<BuildingData> list = Catalog;
        return slot >= 1 && slot <= list.Count ? list[slot - 1] : null;
    }

    private void Update()
    {
        Keyboard keyboard = Keyboard.current;
        Mouse mouse = Mouse.current;
        EnsurePortMarkers();

        // A crisis memo, the end screen, the feed store or a pause owns the input: no ghost, no hotkeys.
        if (InputBlocked)
        {
            CancelPreview();
            UpdateCostLabel(false, false, default);
            return;
        }

        if (grid == null || mouse == null)
        {
            UpdateCostLabel(false, false, default);
            return;
        }

        // Right-click cancels on a short TAP only (released within 6 px): a right-DRAG pans the camera (CameraRig)
        // and must not throw away the placement.
        if (mouse.rightButton.wasPressedThisFrame) { rightCancelArmed = true; rightCancelPos = mouse.position.ReadValue(); }
        if (rightCancelArmed && mouse.rightButton.isPressed && (mouse.position.ReadValue() - rightCancelPos).sqrMagnitude > 36f)
            rightCancelArmed = false;
        bool rightTap = rightCancelArmed && mouse.rightButton.wasReleasedThisFrame;
        if (mouse.rightButton.wasReleasedThisFrame) rightCancelArmed = false;

        if ((keyboard != null && keyboard.escapeKey.wasPressedThisFrame) || rightTap)
        {
            // One press = one step (ui-spec 8.3): a belt drag in progress is dropped first, the tool stays on.
            if (beltDragging)
            {
                CancelBeltDrag();
                LPUIRoot.ConsumeBackThisFrame();
                return;
            }
            if (preview != null || beltModeActive) LPUIRoot.ConsumeBackThisFrame(); // the UI stack must not also pop a layer
            CancelPreview();
            UpdateCostLabel(false, false, default);
            return;
        }

        Vector2 mouseScreen = mouse.position.ReadValue();
        if (!TryGetMouseWorldPosition(mouseScreen, out Vector3 position))
        {
            if (preview != null) preview.gameObject.SetActive(false);
            UpdateCostLabel(false, false, default);
            return;
        }

        if (keyboard != null && !AnyModifierHeld(keyboard))
        {
            IReadOnlyList<BuildingData> list = Catalog;
            int count = Mathf.Min(list.Count, MaxHotkeys);
            for (int i = 0; i < count; i++)
            {
                if (!keyboard[DigitKeys[i]].wasPressedThisFrame) continue;
                if (preview != null && preview.Data == list[i]) CancelPreview();   // same key again = cancel
                else SelectBuilding(list[i], position);
                break;
            }
        }

        if (preview == null)
        {
            if (beltModeActive) EndBeltMode();
            UpdateCostLabel(false, false, default);
            return;
        }

        // Conveyor tiles are laid by dragging (direction = drag direction), not by single clicks.
        if (IsBeltData(preview.Data))
        {
            UpdateBeltMode(mouse, keyboard, position, mouseScreen);
            return;
        }
        if (beltModeActive) EndBeltMode();
        preview.gameObject.SetActive(true);

        // Snap the first footprint cell to the grid; the other cells keep their offsets.
        preview.transform.position = position;
        List<Vector3> positions = preview.BuildingModel.GetAllBuildingPositions();
        if (positions.Count > 0)
        {
            Vector3 offset = grid.GetCellCenter(positions[0]) - positions[0];
            offset.y = 0;
            preview.transform.position += offset;
            positions = preview.BuildingModel.GetAllBuildingPositions();
        }

        bool overUI = EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();
        pointerOverUI = overUI;
        bool fits = !overUI && grid.CanBuild(positions);
        bool affordable = CanAfford(CurrentCost);
        bool canBuild = fits && affordable;

        preview.ChangeState(canBuild
            ? BuildingPreview.BuildingPreviewState.POSITIVE
            : BuildingPreview.BuildingPreviewState.NEGATIVE);

        if (mouse.leftButton.wasPressedThisFrame && !overUI)
        {
            if (canBuild)
            {
                bool keepPlacing = shiftKeepsPlacing && keyboard != null && keyboard.shiftKey.isPressed;
                PlaceBuilding(positions, keepPlacing);
            }
            else if (!fits)
            {
                DenySite();
            }
            else
            {
                DenyPlacement();
            }
        }

        // Over UI the click is meant for the UI, so the label hides instead of showing a stale price.
        UpdateCostLabel(preview != null && !overUI, preview == null || CanAfford(CurrentCost), mouseScreen);
    }

    private static bool AnyModifierHeld(Keyboard keyboard) =>
        keyboard.shiftKey.isPressed || keyboard.ctrlKey.isPressed || keyboard.altKey.isPressed
        || keyboard.leftMetaKey.isPressed || keyboard.rightMetaKey.isPressed;

    private void PlaceBuilding(List<Vector3> positions, bool keepPlacing)
    {
        if (preview == null || !grid.CanBuild(positions)) return;

        BuildingData data = preview.Data;
        int cost = CurrentCost;

        // Pay first so a failed spend never leaves a free building behind.
        if (!TryPay(cost))
        {
            DenyPlacement();
            return;
        }

        Building building = Instantiate(buildingPrefab, preview.transform.position, Quaternion.identity);
        building.Setup(data);
        building.SetPaidCost(cost);
        if (!grid.TrySetBuilding(building, positions))
        {
            Destroy(building.gameObject);
            Refund(cost);
            return;
        }

        PlayClip(placedClip);
        NameLabel.Attach(nameLabelPrefab, building);
        BuildingPlaced?.Invoke(building, cost);
        PlacementUndo.Ensure(gameObject);
        PlacementUndo.Record(building, InspectorNames.Of(building));

        // Keep placing only while the next copy is still affordable.
        if (!keepPlacing || !CanAfford(CurrentCost)) CancelPreview();
    }

    private void DenyPlacement()
    {
        lastShortfall = Mathf.Max(0, CurrentCost - GetMoney());
        deniedReason = DenyReason.Money;
        deniedUntil = Time.unscaledTime + deniedFlashDuration;
        PlayClip(deniedClip);
    }

    /// <summary>Click on an occupied or out-of-grid cell: no money involved, only feedback.</summary>
    private void DenySite()
    {
        deniedReason = DenyReason.Site;
        deniedUntil = Time.unscaledTime + deniedFlashDuration;
        PlayClip(deniedClip);
    }

    // ---------- Money access (through the shared contract) ----------

    private bool HasResources => Services.Resources != null;

    private int GetMoney() => HasResources ? Services.Resources.Get(ResourceType.Money) : int.MaxValue;

    private bool CanAfford(int cost)
    {
        if (cost <= 0) return true;
        if (!HasResources)
        {
            WarnNoResourcesOnce();
            return true; // No economy present: placement stays free so the scene remains usable.
        }
        return Services.Resources.Get(ResourceType.Money) >= cost;
    }

    private bool TryPay(int cost)
    {
        if (cost <= 0) return true;
        if (!HasResources)
        {
            WarnNoResourcesOnce();
            return true;
        }
        return Services.Resources.TrySpend(ResourceType.Money, cost);
    }

    private void Refund(int cost)
    {
        if (cost > 0 && HasResources) Services.Resources.Add(ResourceType.Money, cost);
    }

    private void WarnNoResourcesOnce()
    {
        if (warnedNoResources) return;
        warnedNoResources = true;
        Debug.LogWarning("BuildingSystem: Services.Resources is null - buildings are placed for free.", this);
    }

    // ---------- Feedback ----------

    private void UpdateCostLabel(bool visible, bool affordable, Vector2 mouseScreen)
    {
        if (costLabel == null) return;

        string text = visible ? BuildLabelText(affordable) : string.Empty;
        visible &= !string.IsNullOrEmpty(text);

        costLabel.gameObject.SetActive(visible);
        if (!visible) return;

        costLabel.text = text;
        costLabel.color = LabelLooksAffordable(affordable) ? affordableColor : unaffordableColor;
        costLabel.rectTransform.position = mouseScreen + costLabelOffset;
    }

    private string BuildLabelText(bool affordable)
    {
        if (beltModeActive && !string.IsNullOrEmpty(beltLabel)) return beltLabel;
        int cost = CurrentCost;
        bool flashing = Time.unscaledTime < deniedUntil;
        string name = preview != null && preview.Data != null ? preview.Data.Description : null;
        // Free buildings show no price at all (no "No charge" noise).
        string text = cost > 0 ? $"${cost}" : string.Empty;
        if (!string.IsNullOrEmpty(name)) text = string.IsNullOrEmpty(text) ? name : $"{name}  {text}";

        if (flashing && deniedReason == DenyReason.Site)
        {
            text = AppendLine(text, "Site unavailable");
        }
        else if (!affordable)
        {
            int shortBy = Mathf.Max(0, cost - GetMoney());
            text = AppendLine(text, flashing && deniedReason == DenyReason.Money
                ? $"Budget insufficient: ${shortBy} short"
                : $"Need ${shortBy} more");
        }
        return text;
    }

    private static string AppendLine(string text, string line) =>
        string.IsNullOrEmpty(text) ? line : text + "\n" + line;

    /// <summary>Label colour: red when money is short or a site refusal is flashing.</summary>
    private bool LabelLooksAffordable(bool affordable) =>
        affordable && !(Time.unscaledTime < deniedUntil && deniedReason == DenyReason.Site);

    private GUIStyle fallbackStyle;

    private void OnGUI()
    {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        if (!fallbackCostLabel || costLabel != null || preview == null || (!preview.gameObject.activeSelf && !beltModeActive)) return;
        if (pointerOverUI) return;
        Mouse mouse = Mouse.current;
        if (mouse == null) return;

        bool affordable = CanAfford(CurrentCost);
        string text = BuildLabelText(affordable);
        if (string.IsNullOrEmpty(text)) return;

        fallbackStyle ??= new GUIStyle(GUI.skin.label) { fontSize = 16, fontStyle = FontStyle.Bold };
        fallbackStyle.normal.textColor = LabelLooksAffordable(affordable) ? affordableColor : unaffordableColor;

        Vector2 p = mouse.position.ReadValue();
        // IMGUI uses a top-left origin; Input System uses bottom-left.
        Rect rect = new Rect(p.x + costLabelOffset.x, Screen.height - p.y - costLabelOffset.y, 260f, 48f);
        GUI.Label(rect, text, fallbackStyle);
#endif
    }

    private void PlayClip(AudioClip clip)
    {
        if (audioSource != null && clip != null) audioSource.PlayOneShot(clip);
    }

    // ---------- Existing placement helpers ----------

    private bool TryGetMouseWorldPosition(Vector2 screenPosition, out Vector3 position)
    {
        position = default;
        Camera camera = Camera.main;
        if (camera == null) return false;
        Ray ray = camera.ScreenPointToRay(screenPosition);
        Plane ground = new Plane(Vector3.up, grid.transform.position);
        if (!ground.Raycast(ray, out float distance)) return false;
        position = ray.GetPoint(distance);
        return true;
    }

    private void SelectBuilding(BuildingData data, Vector3 position)
    {
        if (data == null || data.Model == null || previewPrefab == null || buildingPrefab == null)
        {
            Debug.LogWarning("BuildingSystem: Building data, model and prefabs must be assigned.", this);
            return;
        }
        CancelPreview();
        deniedUntil = -1f;
        deniedReason = DenyReason.None;
        preview = Instantiate(previewPrefab, position, Quaternion.identity);
        preview.Setup(data);
    }

    private void CancelPreview()
    {
        if (beltModeActive) EndBeltMode();
        if (preview == null) return;
        lastPlacementEndFrame = Time.frameCount;
        preview.gameObject.SetActive(false);
        Destroy(preview.gameObject);
        preview = null;
    }

    private void OnDestroy() => DestroyBeltGhosts();

    private void OnDisable()
    {
        CancelPreview();
        if (costLabel != null) costLabel.gameObject.SetActive(false);
    }
}
