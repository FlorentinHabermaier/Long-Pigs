using UnityEngine;

/// <summary>
/// One buildable building (asset in 04_Data/Buildings): name, price and the prefab that is placed. The build menu
/// order comes from <see cref="BuildingCatalog"/>.
/// </summary>
[CreateAssetMenu(menuName = "Long Pigs/Buildings/Building", fileName = "Building")]
public class BuildingData : ScriptableObject
{
    [field: SerializeField]
    public string Description { get; private set; }

    [field: SerializeField, Tooltip("Flat price. Ignored when a cost curve is set.")]
    public int Cost { get; private set; }

    [field: SerializeField]
    public BuildingModel Model { get; private set; }

    [field: SerializeField, Tooltip("Optional: price rises with the number owned and the act (Pen, Butchery).")]
    public BuildingCostCurve CostCurve { get; private set; }

    /// <summary>The price as listed in the catalog (the curve's base price, else the flat cost).</summary>
    public int ListedCost => CostCurve != null ? CostCurve.baseCost : Cost;

    /// <summary>What placing one more of this building costs right now.</summary>
    public int CurrentCost =>
        Mathf.Max(0, CostCurve != null ? CostCurve.Evaluate(Building.CountOf(this), GameState.Act) : Cost);
}
