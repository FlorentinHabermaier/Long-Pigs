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

    [Tooltip("Legacy hotkey slots. Used as the catalog only until SetCatalog is called (GameBootstrap does that).")]
    [SerializeField] private BuildingData buildingData1;
    [SerializeField] private BuildingData buildingData2;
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

    [Header("Debug (editor / development builds only)")]
    [Tooltip("Off by default: F2/F3 collide with the Feed Store and Processing Plant debug keys.")]
    [SerializeField] private bool debugKeysEnabled = false;
    [Tooltip("If Services.Resources is null, this key installs a local stub wallet so costs can be tested.")]
    [SerializeField] private Key debugInstallStubKey = Key.F2;
    [Tooltip("Adds debug money to the debug wallet only (never to the real economy).")]
    [SerializeField] private Key debugAddMoneyKey = Key.F3;
    [SerializeField, Min(0)] private int debugStubStartMoney = 500;
    [SerializeField, Min(0)] private int debugAddMoneyAmount = 100;

    /// <summary>Raised after a building was placed and paid for (building, money spent).</summary>
    public event Action<Building, int> BuildingPlaced;
    /// <summary>Raised when the player tries to place a building they cannot afford (data, missing money).</summary>
    public event Action<BuildingData, int> PlacementDenied;
    /// <summary>Raised after SetCatalog replaced the list of buildable entries.</summary>
    public event Action CatalogChanged;
    /// <summary>Raised when a placement preview starts (data) or ends (null).</summary>
    public event Action<BuildingData> PlacementChanged;

    /// <summary>Highest hotkey (keys 1..9); catalog entries beyond that are reachable via the build menu only.</summary>
    public const int MaxHotkeys = 9;

    private static readonly Key[] DigitKeys =
    {
        Key.Digit1, Key.Digit2, Key.Digit3, Key.Digit4, Key.Digit5,
        Key.Digit6, Key.Digit7, Key.Digit8, Key.Digit9,
    };

    private readonly List<BuildingData> catalog = new();
    private bool catalogFromCode;

    /// <summary>Everything the player can build, in hotkey order (index 0 = key 1).</summary>
    public IReadOnlyList<BuildingData> Catalog
    {
        get
        {
            if (!catalogFromCode) RebuildLegacyCatalog();
            return catalog;
        }
    }

    /// <summary>Replaces the build catalog (null entries are dropped). Hotkeys 1..N follow the list order.</summary>
    public void SetCatalog(IReadOnlyList<BuildingData> list)
    {
        catalog.Clear();
        if (list != null)
        {
            for (int i = 0; i < list.Count; i++)
                if (list[i] != null && !catalog.Contains(list[i])) catalog.Add(list[i]);
        }
        catalogFromCode = true;
        if (preview != null && !catalog.Contains(preview.Data)) CancelPreview();
        CatalogChanged?.Invoke();
    }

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

    /// <summary>Cancels the running placement preview, if any.</summary>
    public void CancelPlacement() => CancelPreview();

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

    /// <summary>True when the footprint fits on free cells at <paramref name="minCell"/> (money not checked).</summary>
    public bool CanPlaceAt(BuildingData data, Vector2Int minCell) =>
        grid != null && grid.CanBuild(GetFootprintAt(data, minCell, out _));

    /// <summary>
    /// Places a building from code (automation, tutorial scripts) with its lowest footprint cell on
    /// <paramref name="minCell"/>: pays the cost, occupies the cells and raises <see cref="BuildingPlaced"/>
    /// exactly like a player click. Returns null when the site is blocked or the money is short.
    /// </summary>
    public Building TryPlaceAt(BuildingData data, Vector2Int minCell)
    {
        if (data == null || data.Model == null || grid == null || buildingPrefab == null) return null;
        List<Vector3> cells = GetFootprintAt(data, minCell, out Vector3 rootPos);
        if (!grid.CanBuild(cells)) return null;

        int cost = data.CurrentCost;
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
        PlayClip(placedClip);
        BuildingPlaced?.Invoke(building, cost);
        return building;
    }

    // Only a modal blocks building. A player pause (Space) does not: planning while paused is the point of pausing.
    private static bool InputBlocked => InputGate.ModalOpen || InputGate.MenuOpen;

    /// <summary>Screen-space label that follows the cursor with the placement cost (set by GameBootstrap).</summary>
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

    private void RebuildLegacyCatalog()
    {
        catalog.Clear();
        if (buildingData1 != null) catalog.Add(buildingData1);
        if (buildingData2 != null && buildingData2 != buildingData1) catalog.Add(buildingData2);
    }

    private BuildingPreview preview;
    private int lastPlacementEndFrame = -1;
    private float deniedUntil = -1f;
    private DenyReason deniedReason = DenyReason.None;
    private int lastShortfall;
    private bool pointerOverUI;
    private bool rightCancelArmed;
    private Vector2 rightCancelPos;

    private enum DenyReason { None, Money, Site }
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

    /// <summary>Placement cost of a hotkey slot (0 when the slot is empty or free).</summary>
    public int GetCost(int slot)
    {
        BuildingData data = GetBuildingData(slot);
        return data != null ? data.CurrentCost : 0;
    }

    /// <summary>Whether the building in a hotkey slot is affordable right now (true when no economy exists).</summary>
    public bool CanAffordSlot(int slot) => CanAfford(GetCost(slot));

    private void Update()
    {
        Keyboard keyboard = Keyboard.current;
        Mouse mouse = Mouse.current;
        EnsurePortMarkers();

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        if (debugKeysEnabled) HandleDebugKeys(keyboard);
#endif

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
                UIBack.ConsumeThisFrame();
                return;
            }
            if (preview != null || beltModeActive) UIBack.ConsumeThisFrame(); // the UI stack must not also pop a layer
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
        BuildingPlaced?.Invoke(building, cost);
        PlacementUndo.Ensure(gameObject);
        PlacementUndo.Record(building, InspectorNames.Of(building));

        // Keep placing only while the next copy is still affordable.
        if (!keepPlacing || !CanAfford(CurrentCost)) CancelPreview();
    }

    private void DenyPlacement()
    {
        int cost = CurrentCost;
        int money = GetMoney();
        lastShortfall = Mathf.Max(0, cost - money);
        deniedReason = DenyReason.Money;
        deniedUntil = Time.unscaledTime + deniedFlashDuration;
        PlayClip(deniedClip);
        PlacementDenied?.Invoke(preview != null ? preview.Data : null, lastShortfall);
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
        Debug.LogWarning($"BuildingSystem: Services.Resources is null - buildings are placed for free. " +
                         $"Press Ctrl+Alt+{debugInstallStubKey} to install a debug wallet.", this);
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

    // ---------- Debug (compiled into editor and development builds only) ----------

#if UNITY_EDITOR || DEVELOPMENT_BUILD
    private void HandleDebugKeys(Keyboard keyboard)
    {
        if (keyboard == null) return;
        // Debug keys need Ctrl+Alt (ui-spec 9.2): plain F2/F3 are the game-speed keys.
        bool ctrl = keyboard.leftCtrlKey.isPressed || keyboard.rightCtrlKey.isPressed;
        bool alt = keyboard.leftAltKey.isPressed || keyboard.rightAltKey.isPressed;
        if (!ctrl || !alt) return;

        if (debugInstallStubKey != Key.None && keyboard[debugInstallStubKey].wasPressedThisFrame)
        {
            if (Services.Resources == null)
            {
                Services.Resources = new DebugWallet(debugStubStartMoney);
                Debug.Log($"BuildingSystem: debug wallet installed with ${debugStubStartMoney}.", this);
            }
            else
            {
                Debug.Log($"BuildingSystem: Services.Resources already set (Money = {GetMoney()}).", this);
            }
        }

        if (debugAddMoneyKey != Key.None && keyboard[debugAddMoneyKey].wasPressedThisFrame)
        {
            // Free money only for the local test wallet, never for the real economy (keeps the ratchet intact).
            if (Services.Resources is DebugWallet wallet)
            {
                wallet.Add(ResourceType.Money, debugAddMoneyAmount);
                Debug.Log($"BuildingSystem: +${debugAddMoneyAmount} (Money = {GetMoney()}).", this);
            }
            else
            {
                Debug.Log("BuildingSystem: debug money only works with the debug wallet " +
                          "(use the economy's own debug keys for the real ResourceManager).", this);
            }
        }
    }

    /// <summary>Minimal IResources stub used only for isolated testing when no real economy exists.</summary>
    private sealed class DebugWallet : IResources
    {
        private readonly Dictionary<ResourceType, int> amounts = new();
        public event Action Changed;

        public DebugWallet(int startMoney) { amounts[ResourceType.Money] = startMoney; }

        public int Get(ResourceType type) => amounts.TryGetValue(type, out int v) ? v : 0;

        public void Add(ResourceType type, int amount)
        {
            amounts[type] = Mathf.Max(0, Get(type) + amount);
            Changed?.Invoke();
        }

        public bool TrySpend(ResourceType type, int amount)
        {
            if (amount < 0 || Get(type) < amount) return false;
            amounts[type] = Get(type) - amount;
            Changed?.Invoke();
            return true;
        }
    }
#endif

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
        PlacementChanged?.Invoke(data);
    }

    private void CancelPreview()
    {
        if (beltModeActive) EndBeltMode();
        if (preview == null) return;
        lastPlacementEndFrame = Time.frameCount;
        preview.gameObject.SetActive(false);
        Destroy(preview.gameObject);
        preview = null;
        PlacementChanged?.Invoke(null);
    }

    private void OnDestroy() => DestroyBeltGhosts();

    private void OnDisable()
    {
        CancelPreview();
        if (costLabel != null) costLabel.gameObject.SetActive(false);
    }
}
