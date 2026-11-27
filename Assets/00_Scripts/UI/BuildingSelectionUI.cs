using TMPro;
using UnityEngine;

/// <summary>
/// The floating selection panel is RETIRED (ui-spec 13, audit A4-2, D12-1, D14-1, B3-1): it sat on top of the selected
/// building, could overlap every other panel and demolished on the first click. Everything it showed now lives in the
/// one inspector bottom-right (<see cref="InspectorUI"/>): title, live state chip, demolish with confirm + refund.
///
/// The component stays in the scene (GameBootstrap finds the HUD canvas through it), keeps its serialized references
/// and simply keeps its old panel hidden.
/// </summary>
[DefaultExecutionOrder(100)]
public class BuildingSelectionUI : MonoBehaviour
{
    [SerializeField] private BuildingSelection selection;
    [SerializeField] private Camera viewCamera;
    [SerializeField] private RectTransform canvasRect;
    [SerializeField] private RectTransform panel;
    [SerializeField] private TMP_Text infoText;

    private void Awake()
    {
        InspectorUI.Ensure();
        HidePanel();
    }

    private void Start() => HidePanel();

    private void LateUpdate() => HidePanel();

    private void HidePanel()
    {
        if (panel != null && panel.gameObject.activeSelf) panel.gameObject.SetActive(false);
    }

    /// <summary>Player-facing building name, same numbering as every other view ("Pen 2", "Butcher 1").</summary>
    public static string DisplayName(Building building) => InspectorNames.Of(building);
}
