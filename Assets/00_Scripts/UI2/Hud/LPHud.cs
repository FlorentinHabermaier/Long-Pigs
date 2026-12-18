using UnityEngine;

/// <summary>
/// UI 1.0 HUD (plan 3.5, module M1), prefab "HUD" on layer Hud. The root carries no visuals of its own:
///  * <see cref="LPSpeedControl"/> - player pause / speed + Space, F1-F3, Tab, H (non-visual, on the root),
///  * child module "TopBoard" (<see cref="LPTopBoard"/>) - Main_Board: Money / Feed / GrowMax, Pause, Play, Settings, Info,
///  * child module "InventoryBoard" (<see cref="LPInventoryBoard"/>) - Products_Board: Fresh Cut, Mince, Sausage, Steak.
/// The inventory is created after the top board, so it draws (and takes clicks) above it where they overlap.
/// Banner and menus are modules of their own (see <see cref="LPUIModules"/>).
/// </summary>
[DisallowMultipleComponent]
public class LPHud : MonoBehaviour
{
    public static LPHud Instance { get; private set; }

    [SerializeField] private LPTopBoard topBoard;
    [SerializeField] private LPInventoryBoard inventory;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => Instance = null;

    // ------------------------------------------------------------------------------------------------ runtime

    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }
}
