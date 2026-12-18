using TMPro;
using UnityEngine;

/// <summary>
/// Text that follows the cursor (module "CursorLabel", layer Top): the placement cost of <see cref="BuildingSystem"/>.
/// Prefab layout: one "Label" (Cream, top-left aligned, no wrap, centre anchor, pivot top-left). BuildingSystem moves,
/// colours and shows / hides it (assigned to <see cref="BuildingSystem.CostLabel"/> in Game.unity).
/// </summary>
[DisallowMultipleComponent]
public class LPCursorLabel : MonoBehaviour
{
    [SerializeField] private TextMeshProUGUI label;

    public TMP_Text Label => label;
}
